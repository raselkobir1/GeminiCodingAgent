import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { AgentApiService } from '../../core/api/agent-api.service';
import { AgentRunDto, FINISHED_STATUSES, errorMessage } from '../../core/api/models';
import { WorkspaceStore } from '../../core/state/workspace.store';
import { statusLabel } from '../agent/agent-labels';

type Filter = 'all' | 'active' | 'finished';

/** Agent runs across all workspaces (Phase 7). Refreshes every 5 seconds while a run is active. */
@Component({
  selector: 'app-tasks-page',
  imports: [RouterLink],
  templateUrl: './tasks-page.component.html',
  styleUrl: './tasks-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TasksPageComponent {
  private readonly api = inject(AgentApiService);
  private readonly workspaces = inject(WorkspaceStore);
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly runs = signal<AgentRunDto[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly filter = signal<Filter>('all');
  protected readonly statusLabel = statusLabel;

  protected readonly visible = computed(() => {
    const f = this.filter();
    return this.runs().filter((r) => {
      const finished = FINISHED_STATUSES.includes(r.status);
      return f === 'all' || (f === 'active' ? !finished : finished);
    });
  });
  protected readonly activeCount = computed(
    () => this.runs().filter((r) => !FINISHED_STATUSES.includes(r.status)).length,
  );

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
    void this.refresh();
  }

  protected workspaceName(id: string): string {
    return this.workspaces.workspaces().find((w) => w.id === id)?.name ?? 'Removed workspace';
  }

  protected planProgress(run: AgentRunDto): string | null {
    if (!run.plan?.length) {
      return null;
    }
    return `${run.plan.filter((p) => p.status === 'done').length}/${run.plan.length}`;
  }

  protected async refresh(): Promise<void> {
    clearTimeout(this.timer);
    try {
      this.runs.set(await this.api.list());
      this.error.set(null);
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not load the tasks.'));
    } finally {
      this.loaded.set(true);
    }
    if (this.activeCount() > 0) {
      this.timer = setTimeout(() => void this.refresh(), 5000);
    }
  }
}
