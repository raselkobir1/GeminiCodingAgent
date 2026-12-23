import { Injectable, inject, signal } from '@angular/core';
import { WorkspaceApiService } from '../api/workspace-api.service';
import { WorkspaceDto } from '../api/models';

@Injectable({ providedIn: 'root' })
export class WorkspaceStore {
  private readonly api = inject(WorkspaceApiService);

  readonly workspaces = signal<WorkspaceDto[]>([]);

  async load(): Promise<void> {
    this.workspaces.set(await this.api.list());
  }

  async register(rootPath: string, name: string | null): Promise<WorkspaceDto> {
    const created = await this.api.register(rootPath, name);
    this.workspaces.update((list) =>
      [...list, created].sort((a, b) => a.name.localeCompare(b.name)),
    );
    return created;
  }

  replace(updated: WorkspaceDto): void {
    this.workspaces.update((list) => list.map((w) => (w.id === updated.id ? updated : w)));
  }

  async remove(id: string): Promise<void> {
    await this.api.remove(id);
    this.workspaces.update((list) => list.filter((w) => w.id !== id));
  }
}
