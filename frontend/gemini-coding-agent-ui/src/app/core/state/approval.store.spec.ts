import { TestBed } from '@angular/core/testing';
import { AgentApiService } from '../api/agent-api.service';
import { ApprovalStore } from './approval.store';

describe('ApprovalStore', () => {
  it('keeps the last list when a refresh fails', async () => {
    const api = { pending: vi.fn() };
    TestBed.configureTestingModule({ providers: [{ provide: AgentApiService, useValue: api }] });
    const store = TestBed.inject(ApprovalStore);

    api.pending.mockResolvedValueOnce([{ approval: { id: 'a' }, workspaceId: 'w', task: 't' }]);
    await store.refresh();
    api.pending.mockRejectedValueOnce(new Error('offline'));
    await store.refresh();

    expect(store.pending().map((p) => p.approval.id)).toEqual(['a']);
  });
});
