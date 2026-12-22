import { ChangeDetectionStrategy, Component, OnDestroy, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { errorMessage } from '../../core/api/models';
import { ApprovalStore } from '../../core/state/approval.store';
import { ConversationStore } from '../../core/state/conversation.store';
import { WorkspaceStore } from '../../core/state/workspace.store';

/** Sidebar (conversations, workspaces, account) around the routed page. */
@Component({
  selector: 'app-shell',
  imports: [FormsModule, RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellComponent implements OnDestroy {
  protected readonly auth = inject(AuthService);
  protected readonly conversations = inject(ConversationStore);
  protected readonly workspaces = inject(WorkspaceStore);
  protected readonly approvals = inject(ApprovalStore);
  private readonly router = inject(Router);

  protected readonly addingWorkspace = signal(false);
  protected readonly workspaceError = signal<string | null>(null);
  protected readonly savingWorkspace = signal(false);
  protected newWorkspacePath = '';
  protected newWorkspaceName = '';

  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.conversations.load();
    void this.workspaces.load().catch(() => this.workspaceError.set('Could not load workspaces.'));
    this.approvals.start();
  }

  ngOnDestroy(): void {
    clearTimeout(this.searchTimer);
    this.approvals.stop();
  }

  protected onSearch(value: string): void {
    this.conversations.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => void this.conversations.load(), 300);
  }

  protected async renameConversation(id: string, current: string, event: Event): Promise<void> {
    event.preventDefault();
    event.stopPropagation();
    const title = window.prompt('Rename conversation', current)?.trim();
    if (title && title !== current) {
      await this.conversations.rename(id, title);
    }
  }

  protected async deleteConversation(id: string, title: string, event: Event): Promise<void> {
    event.preventDefault();
    event.stopPropagation();
    if (!window.confirm(`Delete "${title}"? This cannot be undone.`)) {
      return;
    }
    await this.conversations.remove(id);
    if (this.router.url.includes(id)) {
      void this.router.navigate(['/chat']);
    }
  }

  protected toggleAddWorkspace(): void {
    this.addingWorkspace.update((v) => !v);
    this.workspaceError.set(null);
  }

  protected async addWorkspace(): Promise<void> {
    if (!this.newWorkspacePath.trim()) {
      return;
    }
    this.savingWorkspace.set(true);
    this.workspaceError.set(null);
    try {
      const created = await this.workspaces.register(this.newWorkspacePath.trim(), this.newWorkspaceName.trim() || null);
      this.newWorkspacePath = '';
      this.newWorkspaceName = '';
      this.addingWorkspace.set(false);
      void this.router.navigate(['/workspaces', created.id]);
    } catch (e) {
      this.workspaceError.set(errorMessage(e, 'Could not add the workspace.'));
    } finally {
      this.savingWorkspace.set(false);
    }
  }
}
