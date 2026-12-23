import { Injectable, inject } from '@angular/core';
import { AuthService } from '../auth/auth.service';
import { ProblemDetails, problemMessage } from '../api/models';
import { SseParser } from './sse-parser';

export interface MessageStart {
  conversationId: string;
  userMessageId: string;
  assistantMessageId: string;
  model: string;
  conversationTitle: string;
}

export interface Usage {
  inputTokens: number;
  outputTokens: number;
  thinkingTokens: number;
  totalTokens: number;
  estimatedCostUsd: number | null;
}

export interface MessageEnd {
  assistantMessageId: string;
  status: 'completed' | 'interrupted' | 'failed';
  finishReason: string | null;
}

export interface ChatStreamHandlers {
  onStart?(start: MessageStart): void;
  onDelta(text: string): void;
  onUsage?(usage: Usage): void;
  onError?(message: string): void;
  onEnd?(end: MessageEnd): void;
}

export class ChatRequestError extends Error {
  constructor(
    message: string,
    readonly status: number,
  ) {
    super(message);
  }
}

/**
 * Sends a chat message and reads the Server-Sent Events answer.
 * Uses fetch() because the browser EventSource cannot POST or send an Authorization header.
 */
@Injectable({ providedIn: 'root' })
export class ChatStreamService {
  private readonly auth = inject(AuthService);

  async send(
    conversationId: string,
    content: string,
    handlers: ChatStreamHandlers,
    signal: AbortSignal,
    attachmentIds: string[] = [],
    contextConversationIds: string[] = [],
    mode: 'default' | 'deep' = 'default',
  ): Promise<void> {
    const token = this.auth.token;
    const response = await fetch(`/api/conversations/${conversationId}/messages`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Accept: 'text/event-stream',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: JSON.stringify({
        content,
        ...(attachmentIds.length ? { attachmentIds } : {}),
        ...(contextConversationIds.length ? { contextConversationIds } : {}),
        ...(mode === 'deep' ? { mode } : {}),
      }),
      signal,
    });

    if (!response.ok || !response.body) {
      if (response.status === 401) {
        this.auth.logout();
      }
      const problem = (await response.json().catch(() => null)) as ProblemDetails | null;
      throw new ChatRequestError(
        problemMessage(problem, `Request failed (HTTP ${response.status}).`),
        response.status,
      );
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new SseParser();
    try {
      for (;;) {
        const { value, done } = await reader.read();
        if (done) {
          break;
        }
        for (const message of parser.push(value)) {
          dispatch(message.event, message.data, handlers);
        }
      }
      for (const message of parser.push('\n\n')) {
        dispatch(message.event, message.data, handlers);
      }
    } finally {
      reader.releaseLock();
    }
  }
}

export function dispatch(event: string, data: string, handlers: ChatStreamHandlers): void {
  const payload = JSON.parse(data) as Record<string, unknown>;
  switch (event) {
    case 'message-start':
      handlers.onStart?.(payload as unknown as MessageStart);
      break;
    case 'text-delta':
      handlers.onDelta(String(payload['text'] ?? ''));
      break;
    case 'usage':
      handlers.onUsage?.(payload as unknown as Usage);
      break;
    case 'error':
      handlers.onError?.(String(payload['message'] ?? 'Unknown error.'));
      break;
    case 'message-end':
      handlers.onEnd?.(payload as unknown as MessageEnd);
      break;
  }
}
