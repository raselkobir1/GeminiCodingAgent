import { Injectable, inject, signal } from '@angular/core';
import { AgentApiService } from '../api/agent-api.service';
import { PendingApprovalDto } from '../api/models';

/** Approvals waiting for the user, shown in the sidebar. Refreshed on demand and every 15 seconds. */
@Injectable({ providedIn: 'root' })
export class ApprovalStore {
  private readonly api = inject(AgentApiService);
  private timer: ReturnType<typeof setInterval> | undefined;

  readonly pending = signal<PendingApprovalDto[]>([]);

  async refresh(): Promise<void> {
    try {
      this.pending.set(await this.api.pending());
    } catch {
      // Keep the last known list; the next refresh tries again.
    }
  }

  start(): void {
    void this.refresh();
    this.timer ??= setInterval(() => void this.refresh(), 15_000);
  }

  stop(): void {
    clearInterval(this.timer);
    this.timer = undefined;
  }
}
