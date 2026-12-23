import { Injectable, inject } from '@angular/core';
import { AuthService } from '../auth/auth.service';
import { AgentStepDto } from '../api/models';
import { SseParser } from '../chat/sse-parser';

export interface AgentStreamHandlers {
  onStep(step: AgentStepDto): void;
  onDelta(text: string): void;
  /** The run paused (awaiting approval) or finished: nothing more until the user acts. */
  onDone(status: string): void;
}

/**
 * Follows an agent run's events. Reconnects after network errors and asks only for steps it has
 * not seen (Last-Event-ID), so nothing is lost or shown twice.
 */
@Injectable({ providedIn: 'root' })
export class AgentStreamService {
  private readonly auth = inject(AuthService);

  async follow(
    runId: string,
    lastSequence: number,
    handlers: AgentStreamHandlers,
    signal: AbortSignal,
  ): Promise<void> {
    let last = lastSequence;
    let failures = 0;
    while (!signal.aborted) {
      try {
        const done = await this.readOnce(runId, last, handlers, signal, (seq) => (last = seq));
        if (done) {
          return;
        }
        failures = 0;
      } catch (e) {
        if (signal.aborted || (e instanceof DOMException && e.name === 'AbortError')) {
          return;
        }
        if (e instanceof StreamHttpError && e.status !== 0 && e.status < 500) {
          throw e;
        }
        failures++;
      }
      await delay(Math.min(1000 * 2 ** failures, 10_000), signal);
    }
  }

  /** Reads one connection. Returns true when the server said "done". */
  private async readOnce(
    runId: string,
    last: number,
    handlers: AgentStreamHandlers,
    signal: AbortSignal,
    setLast: (sequence: number) => void,
  ): Promise<boolean> {
    const token = this.auth.token;
    const response = await fetch(`/api/agent/tasks/${runId}/events`, {
      headers: {
        Accept: 'text/event-stream',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...(last >= 0 ? { 'Last-Event-ID': String(last) } : {}),
      },
      signal,
    });
    if (!response.ok || !response.body) {
      if (response.status === 401) {
        this.auth.logout();
      }
      throw new StreamHttpError(response.status);
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new SseParser();
    try {
      for (;;) {
        const { value, done } = await reader.read();
        if (done) {
          return false;
        }
        for (const message of parser.push(value)) {
          const data = JSON.parse(message.data) as Record<string, unknown>;
          if (message.event === 'step') {
            const step = data as unknown as AgentStepDto;
            setLast(step.sequence);
            handlers.onStep(step);
          } else if (message.event === 'text-delta') {
            handlers.onDelta(String(data['text'] ?? ''));
          } else if (message.event === 'done') {
            handlers.onDone(String(data['status'] ?? ''));
            return true;
          }
        }
      }
    } finally {
      reader.releaseLock();
    }
  }
}

export class StreamHttpError extends Error {
  constructor(readonly status: number) {
    super(`Agent events request failed (HTTP ${status}).`);
  }
}

function delay(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve) => {
    const timer = setTimeout(resolve, ms);
    signal.addEventListener('abort', () => {
      clearTimeout(timer);
      resolve();
    });
  });
}
