import {
  ChangeDetectionStrategy,
  Component,
  OnDestroy,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AgentStreamService } from '../../core/agent/agent-stream.service';
import { AgentApiService } from '../../core/api/agent-api.service';
import {
  AgentRunDto,
  AgentStepDto,
  ChangeSetDto,
  FINISHED_STATUSES,
  PlanItemDto,
  RevertResultDto,
  errorMessage,
} from '../../core/api/models';
import { ApprovalStore } from '../../core/state/approval.store';
import { DiffViewComponent } from '../../shared/diff/diff-view.component';
import { MarkdownComponent } from '../../shared/markdown/markdown.component';
import { OUTCOME_ICONS, commandSummary, describeCall, statusLabel } from './agent-labels';

/** One agent run: live timeline, approvals with diffs, and the changes with undo. */
@Component({
  selector: 'app-agent-run-page',
  imports: [FormsModule, RouterLink, DiffViewComponent, MarkdownComponent],
  templateUrl: './agent-run-page.component.html',
  styleUrl: './agent-run-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AgentRunPageComponent implements OnDestroy {
  private readonly api = inject(AgentApiService);
  private readonly stream = inject(AgentStreamService);
  private readonly approvals = inject(ApprovalStore);

  readonly id = input.required<string>();
  readonly runId = input.required<string>();

  protected readonly run = signal<AgentRunDto | null>(null);
  protected readonly steps = signal<AgentStepDto[]>([]);
  protected readonly liveText = signal('');
  protected readonly changeSet = signal<ChangeSetDto | null>(null);
  protected readonly revertResult = signal<RevertResultDto | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly rejecting = signal<string | null>(null);
  protected rejectReason = '';

  protected readonly statusLabel = statusLabel;
  protected readonly describeCall = describeCall;
  protected readonly commandSummary = commandSummary;
  protected readonly icons = OUTCOME_ICONS;

  /** The agent's checklist: the latest update_plan result (live), else the plan saved on the run. */
  protected readonly plan = computed<PlanItemDto[]>(() => {
    const latest = [...this.steps()]
      .reverse()
      .find(
        (s) =>
          s.kind === 'tool-result' && s.toolName === 'update_plan' && s.outcome === 'succeeded',
      );
    const items = (latest?.data as { items?: PlanItemDto[] } | null | undefined)?.items;
    return items ?? this.run()?.plan ?? [];
  });
  protected readonly planDone = computed(
    () => this.plan().filter((p) => p.status === 'done').length,
  );

  protected readonly finished = computed(() =>
    FINISHED_STATUSES.includes(this.run()?.status ?? 'queued'),
  );
  protected readonly cost = computed(() => {
    const c = this.run()?.costUsd;
    return c === null || c === undefined ? null : c.toFixed(4);
  });

  /** Approval IDs that already have a decision. */
  private readonly decided = computed(
    () =>
      new Set(
        this.steps()
          .filter((s) => s.kind === 'approval-decided')
          .map((s) => String(s.data?.['approvalId'])),
      ),
  );

  private abort: AbortController | null = null;

  constructor() {
    effect(() => {
      const runId = this.runId();
      untracked(() => void this.load(runId));
    });
  }

  ngOnDestroy(): void {
    this.abort?.abort();
  }

  protected isPending(step: AgentStepDto): boolean {
    return (
      step.kind === 'approval-requested' &&
      this.run()?.status === 'awaiting-approval' &&
      !this.decided().has(String(step.data?.['approvalId']))
    );
  }

  protected decision(step: AgentStepDto): string {
    const decision = String(step.data?.['decision'] ?? '');
    const reason = step.data?.['reason'];
    const label =
      decision === 'approved'
        ? 'You approved this.'
        : decision === 'expired'
          ? 'The request expired.'
          : 'You rejected this';
    return decision === 'rejected' ? `${label}${reason ? ': ' + String(reason) : '.'}` : label;
  }

  protected stepData(step: AgentStepDto, key: string): string | null {
    const value = step.data?.[key];
    return value === null || value === undefined ? null : String(value);
  }

  protected async approve(step: AgentStepDto): Promise<void> {
    await this.decide(() => this.api.approve(String(step.data?.['approvalId'])));
  }

  protected async reject(step: AgentStepDto): Promise<void> {
    const reason = this.rejectReason.trim() || null;
    await this.decide(() => this.api.reject(String(step.data?.['approvalId']), reason));
    this.rejecting.set(null);
    this.rejectReason = '';
  }

  protected async cancel(): Promise<void> {
    if (
      !window.confirm('Stop this run? Changes already applied stay; you can undo them afterwards.')
    ) {
      return;
    }
    this.busy.set(true);
    try {
      this.run.set(await this.api.cancel(this.runId()));
      await this.refresh();
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not cancel the run.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async undo(): Promise<void> {
    const id = this.run()?.changeSetId;
    if (
      !id ||
      !window.confirm(
        'Restore the original files? Files you changed since the agent wrote them are left alone.',
      )
    ) {
      return;
    }
    this.busy.set(true);
    try {
      const result = await this.api.revert(id);
      this.revertResult.set(result);
      this.changeSet.set(result.changeSet);
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not undo the changes.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async decide(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      void this.approvals.refresh();
      await this.refresh();
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not send your decision.'));
      await this.refresh();
    } finally {
      this.busy.set(false);
    }
  }

  private async load(runId: string): Promise<void> {
    this.abort?.abort();
    this.run.set(null);
    this.steps.set([]);
    this.changeSet.set(null);
    this.revertResult.set(null);
    this.error.set(null);
    await this.refresh();
  }

  /** Reloads the run and its steps, then follows live events until it pauses or finishes. */
  private async refresh(): Promise<void> {
    const runId = this.runId();
    try {
      const [run, steps] = await Promise.all([this.api.get(runId), this.api.steps(runId)]);
      if (runId !== this.runId()) {
        return;
      }
      this.run.set(run);
      this.steps.set(steps);
      await this.loadChangeSet();
      this.follow(steps.at(-1)?.sequence ?? -1);
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not load this run.'));
    }
  }

  private follow(lastSequence: number): void {
    this.abort?.abort();
    const status = this.run()?.status;
    if (!status || status === 'awaiting-approval' || FINISHED_STATUSES.includes(status)) {
      return;
    }

    const abort = new AbortController();
    this.abort = abort;
    void this.stream
      .follow(
        this.runId(),
        lastSequence,
        {
          onStep: (step) => {
            this.steps.update((list) =>
              list.some((s) => s.sequence === step.sequence) ? list : [...list, step],
            );
            if (step.kind === 'model-turn') {
              this.liveText.set('');
            }
            const newStatus =
              step.kind === 'status' ? (step.data?.['status'] as AgentRunDto['status']) : null;
            if (newStatus) {
              this.run.update((r) =>
                r ? { ...r, status: newStatus, error: step.text ?? r.error } : r,
              );
            }
          },
          onDelta: (text) => this.liveText.update((t) => t + text),
          onDone: () => {
            this.liveText.set('');
            void this.approvals.refresh();
            void this.api.get(this.runId()).then((run) => {
              this.run.set(run);
              void this.loadChangeSet();
            });
          },
        },
        abort.signal,
      )
      .catch((e: unknown) => this.error.set(errorMessage(e, 'Lost the connection to the run.')));
  }

  private async loadChangeSet(): Promise<void> {
    const id = this.run()?.changeSetId;
    if (id) {
      this.changeSet.set(await this.api.changeSet(id));
    }
  }
}
