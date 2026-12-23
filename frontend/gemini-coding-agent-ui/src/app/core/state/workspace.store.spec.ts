import { TestBed } from '@angular/core/testing';
import { WorkspaceApiService } from '../api/workspace-api.service';
import { WorkspaceDto } from '../api/models';
import { WorkspaceStore } from './workspace.store';

function workspace(id: string, name: string): WorkspaceDto {
  return {
    id,
    name,
    rootPath: `/code/${name}`,
    excludedDirectories: [],
  } as unknown as WorkspaceDto;
}

describe('WorkspaceStore', () => {
  let store: WorkspaceStore;
  const api = { list: vi.fn(), register: vi.fn(), remove: vi.fn() };

  beforeEach(() => {
    vi.resetAllMocks();
    TestBed.configureTestingModule({
      providers: [{ provide: WorkspaceApiService, useValue: api }],
    });
    store = TestBed.inject(WorkspaceStore);
  });

  it('keeps workspaces sorted by name after registering', async () => {
    store.workspaces.set([workspace('1', 'beta')]);
    api.register.mockResolvedValue(workspace('2', 'alpha'));

    await store.register('/code/alpha', null);

    expect(api.register).toHaveBeenCalledWith('/code/alpha', null);
    expect(store.workspaces().map((w) => w.name)).toEqual(['alpha', 'beta']);
  });

  it('replaces and removes', async () => {
    store.workspaces.set([workspace('1', 'one')]);
    store.replace(workspace('1', 'renamed'));
    expect(store.workspaces()[0].name).toBe('renamed');

    api.remove.mockResolvedValue(undefined);
    await store.remove('1');
    expect(store.workspaces()).toEqual([]);
  });
});
