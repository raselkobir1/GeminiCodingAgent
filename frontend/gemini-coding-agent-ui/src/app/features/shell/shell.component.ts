import { ChangeDetectionStrategy, Component, OnDestroy, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { KnowledgeApiService } from '../../core/api/knowledge-api.service';
import { ConversationHitDto, errorMessage } from '../../core/api/models';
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
  private readonly knowledge = inject(KnowledgeApiService);

  /** Search conversations by meaning (summaries, Phase 6) instead of by words. */
  protected readonly byMeaning = signal(false);
  protected readonly meaningHits = signal<ConversationHitDto[] | null>(null);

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
    if (this.byMeaning()) {
      this.searchTimer = setTimeout(() => void this.searchByMeaning(value), 400);
      return;
    }
    this.searchTimer = setTimeout(() => void this.conversations.load(), 300);
  }

  protected toggleByMeaning(): void {
    this.byMeaning.update((v) => !v);
    this.meaningHits.set(null);
    const query = this.conversations.search();
    if (this.byMeaning()) {
      void this.searchByMeaning(query);
    } else {
      void this.conversations.load();
    }
  }

  private async searchByMeaning(query: string): Promise<void> {
    if (!query.trim()) {
      this.meaningHits.set(null);
      return;
    }
    try {
      const result = await this.knowledge.search(query, 'conversations');
      if (this.byMeaning() && query === this.conversations.search()) {
        this.meaningHits.set(result.conversations);
      }
    } catch {
      this.meaningHits.set([]);
    }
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
      const created = await this.workspaces.register(
        this.newWorkspacePath.trim(),
        this.newWorkspaceName.trim() || null,
      );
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
