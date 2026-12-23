import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AgentApiService } from '../../core/api/agent-api.service';
import {
  AgentProfileDto,
  AgentRunDto,
  ToolPolicyDto,
  ToolPolicyValue,
  errorMessage,
} from '../../core/api/models';
import { statusLabel } from './agent-labels';

/** The agent tab of a workspace: start a task, see earlier runs, and set tool permissions. */
@Component({
  selector: 'app-agent-panel',
  imports: [FormsModule, RouterLink],
  templateUrl: './agent-panel.component.html',
  styleUrl: './agent-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AgentPanelComponent {
  private readonly api = inject(AgentApiService);
  private readonly router = inject(Router);

  readonly workspaceId = input.required<string>();

  protected readonly runs = signal<AgentRunDto[]>([]);
  protected readonly policies = signal<ToolPolicyDto[]>([]);
  protected readonly showPolicies = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly starting = signal(false);
  protected task = '';
  protected mode: 'default' | 'deep' = 'default';
  protected profile = 'general';
  protected readonly profiles = signal<AgentProfileDto[]>([]);
  protected readonly statusLabel = statusLabel;

  constructor() {
    this.api.profiles().then(
      (p) => this.profiles.set(p),
      () => undefined,
    );
    effect(() => {
      const id = this.workspaceId();
      untracked(() => void this.load(id));
    });
  }

  protected async start(): Promise<void> {
    const task = this.task.trim();
    if (!task) {
      return;
    }
    this.starting.set(true);
    this.error.set(null);
    try {
      const run = await this.api.start(this.workspaceId(), task, this.mode, this.profile);
      this.task = '';
      void this.router.navigate(['/workspaces', this.workspaceId(), 'runs', run.id]);
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not start the task.'));
    } finally {
      this.starting.set(false);
    }
  }

  protected profileDescription(): string {
    return this.profiles().find((p) => p.name === this.profile)?.description ?? '';
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      void this.start();
    }
  }

  protected async togglePolicies(): Promise<void> {
    this.showPolicies.update((v) => !v);
    if (this.showPolicies() && this.policies().length === 0) {
      this.policies.set(await this.api.policies(this.workspaceId()));
    }
  }

  protected policyValue(p: ToolPolicyDto): string {
    return p.workspacePolicy ?? 'inherit';
  }

  protected async setPolicy(p: ToolPolicyDto, value: string): Promise<void> {
    try {
      const policy = value === 'inherit' ? null : (value as ToolPolicyValue);
      this.policies.set(await this.api.setPolicy(p.toolName, this.workspaceId(), policy));
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not change the permission.'));
      this.policies.set(await this.api.policies(this.workspaceId()));
    }
  }

  private async load(workspaceId: string): Promise<void> {
    this.policies.set([]);
    try {
      this.runs.set(await this.api.list(workspaceId));
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not load agent runs.'));
    }
  }
}
