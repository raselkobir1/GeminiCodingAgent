import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { KnowledgeApiService } from '../../core/api/knowledge-api.service';
import { WorkspaceApiService } from '../../core/api/workspace-api.service';
import {
  CodeHitDto,
  FileContentDto,
  IndexStatusDto,
  TreeNodeDto,
  WorkspaceDto,
  WorkspaceSearchResultDto,
  errorMessage,
} from '../../core/api/models';
import { WorkspaceStore } from '../../core/state/workspace.store';
import { highlightFile } from '../../shared/markdown/render-markdown';
import { AgentPanelComponent } from '../agent/agent-panel.component';
import { FileTreeComponent, TreeItem } from './file-tree.component';

function toItems(nodes: TreeNodeDto[]): TreeItem[] {
  return nodes.map((n) => ({
    name: n.name,
    path: n.path,
    type: n.type,
    readable: n.readable,
    expanded: false,
    loading: false,
    children: null,
  }));
}

/** Browse, view and search one workspace (read-only). */
@Component({
  selector: 'app-workspace-page',
  imports: [FormsModule, FileTreeComponent, AgentPanelComponent],
  templateUrl: './workspace-page.component.html',
  styleUrl: './workspace-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WorkspacePageComponent {
  private readonly api = inject(WorkspaceApiService);
  private readonly store = inject(WorkspaceStore);
  private readonly router = inject(Router);
  private readonly knowledge = inject(KnowledgeApiService);
  private pollTimer: ReturnType<typeof setTimeout> | undefined;

  readonly id = input.required<string>();
  /** Query parameter ?tab=agent opens the agent tab. */
  readonly tab = input<string | undefined>();

  protected readonly activeTab = signal<'files' | 'agent'>('files');

  protected readonly workspace = signal<WorkspaceDto | null>(null);
  protected readonly tree = signal<TreeItem[]>([]);
  protected readonly file = signal<FileContentDto | null>(null);
  protected readonly fileError = signal<string | null>(null);
  protected readonly pageError = signal<string | null>(null);
  protected readonly loadingFile = signal(false);

  protected readonly results = signal<WorkspaceSearchResultDto | null>(null);
  protected readonly searching = signal(false);
  protected readonly searchError = signal<string | null>(null);
  protected query = '';
  protected regex = false;
  protected caseSensitive = false;
  protected glob = '';

  /** Text search (exact, regex) or search by meaning over the index (Phase 6). */
  protected readonly searchMode = signal<'text' | 'meaning'>('text');
  protected readonly meaningResults = signal<CodeHitDto[] | null>(null);
  protected readonly indexStatus = signal<IndexStatusDto | null>(null);
  protected readonly indexBusy = computed(() => {
    const s = this.indexStatus()?.state;
    return s === 'queued' || s === 'running';
  });

  protected readonly editing = signal(false);
  protected editName = '';
  protected editExclusions = '';

  protected readonly highlighted = computed(() => {
    const f = this.file();
    return f ? highlightFile(f.path.split('/').pop() ?? f.path, f.content) : '';
  });
  protected readonly lineNumbers = computed(() => {
    const f = this.file();
    return f ? Array.from({ length: f.endLine - f.startLine + 1 }, (_, i) => f.startLine + i) : [];
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.pollTimer));
    effect(() => this.activeTab.set(this.tab() === 'agent' ? 'agent' : 'files'));
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  private async load(id: string): Promise<void> {
    this.workspace.set(null);
    this.tree.set([]);
    this.file.set(null);
    this.results.set(null);
    this.meaningResults.set(null);
    this.indexStatus.set(null);
    this.pageError.set(null);
    void this.refreshIndex(id);
    try {
      const [workspace, children] = await Promise.all([this.api.get(id), this.api.files(id, '')]);
      if (id !== this.id()) {
        return;
      }
      this.workspace.set(workspace);
      this.tree.set(toItems(children));
    } catch (e) {
      this.pageError.set(
        errorMessage(e, 'Could not open this workspace. Does the folder still exist?'),
      );
    }
  }

  protected async toggle(item: TreeItem): Promise<void> {
    if (item.expanded) {
      this.updateItem(item.path, { expanded: false });
      return;
    }
    if (item.children) {
      this.updateItem(item.path, { expanded: true });
      return;
    }
    this.updateItem(item.path, { loading: true });
    try {
      const children = await this.api.files(this.id(), item.path);
      this.updateItem(item.path, { expanded: true, loading: false, children: toItems(children) });
    } catch (e) {
      this.updateItem(item.path, { loading: false });
      this.fileError.set(errorMessage(e, 'Could not open the folder.'));
    }
  }

  protected async openFile(path: string, line?: number): Promise<void> {
    this.loadingFile.set(true);
    this.fileError.set(null);
    try {
      this.file.set(await this.api.file(this.id(), path));
      if (line) {
        setTimeout(() =>
          document.getElementById(`line-${line}`)?.scrollIntoView({ block: 'center' }),
        );
      }
    } catch (e) {
      this.file.set(null);
      this.fileError.set(errorMessage(e, 'Could not read the file.'));
    } finally {
      this.loadingFile.set(false);
    }
  }

  protected async search(): Promise<void> {
    if (!this.query.trim()) {
      this.results.set(null);
      this.meaningResults.set(null);
      return;
    }
    if (this.searchMode() === 'meaning') {
      await this.searchByMeaning();
      return;
    }
    this.searching.set(true);
    this.searchError.set(null);
    try {
      this.results.set(
        await this.api.search(this.id(), {
          query: this.query,
          regex: this.regex,
          caseSensitive: this.caseSensitive,
          glob: this.glob,
        }),
      );
    } catch (e) {
      this.results.set(null);
      this.searchError.set(errorMessage(e, 'Search failed.'));
    } finally {
      this.searching.set(false);
    }
  }

  private async searchByMeaning(): Promise<void> {
    this.searching.set(true);
    this.searchError.set(null);
    this.results.set(null);
    try {
      const result = await this.knowledge.search(this.query, 'code', this.id());
      if (!result.workspaceIndexed) {
        this.searchError.set('Index the workspace first to search by meaning.');
      }
      this.meaningResults.set(result.code);
    } catch (e) {
      this.meaningResults.set(null);
      this.searchError.set(errorMessage(e, 'Search failed.'));
    } finally {
      this.searching.set(false);
    }
  }

  protected setSearchMode(mode: 'text' | 'meaning'): void {
    this.searchMode.set(mode);
    this.results.set(null);
    this.meaningResults.set(null);
    this.searchError.set(null);
  }

  protected clearResults(): void {
    this.results.set(null);
    this.meaningResults.set(null);
  }

  protected async startIndex(): Promise<void> {
    try {
      this.indexStatus.set(await this.knowledge.index(this.id()));
      this.schedulePoll();
    } catch (e) {
      this.searchError.set(errorMessage(e, 'Could not start indexing.'));
    }
  }

  private async refreshIndex(id: string): Promise<void> {
    try {
      const status = await this.knowledge.status(id);
      if (id === this.id()) {
        this.indexStatus.set(status);
        this.schedulePoll();
      }
    } catch {
      // The index is optional; the page works without it.
    }
  }

  private schedulePoll(): void {
    clearTimeout(this.pollTimer);
    if (this.indexBusy()) {
      this.pollTimer = setTimeout(() => void this.refreshIndex(this.id()), 1000);
    }
  }

  protected selectTab(tab: 'files' | 'agent'): void {
    this.activeTab.set(tab);
    void this.router.navigate([], {
      queryParams: { tab: tab === 'agent' ? 'agent' : null },
      replaceUrl: true,
    });
  }

  protected startEdit(): void {
    const w = this.workspace();
    if (!w) {
      return;
    }
    this.editName = w.name;
    this.editExclusions = w.excludedDirectories.join(', ');
    this.editing.set(true);
  }

  protected async saveEdit(): Promise<void> {
    const exclusions = this.editExclusions
      .split(',')
      .map((s) => s.trim())
      .filter(Boolean);
    try {
      const updated = await this.api.update(this.id(), this.editName.trim(), exclusions);
      this.workspace.set(updated);
      this.store.replace(updated);
      this.editing.set(false);
      await this.load(this.id());
    } catch (e) {
      this.pageError.set(errorMessage(e, 'Could not save the workspace.'));
    }
  }

  protected async remove(): Promise<void> {
    const w = this.workspace();
    if (
      !w ||
      !window.confirm(`Remove "${w.name}" from the app? The folder and its files are not touched.`)
    ) {
      return;
    }
    await this.store.remove(w.id);
    void this.router.navigate(['/chat']);
  }

  private updateItem(path: string, changes: Partial<TreeItem>): void {
    const apply = (items: TreeItem[]): TreeItem[] =>
      items.map((i) =>
        i.path === path
          ? { ...i, ...changes }
          : i.children
            ? { ...i, children: apply(i.children) }
            : i,
      );
    this.tree.update(apply);
  }
}
