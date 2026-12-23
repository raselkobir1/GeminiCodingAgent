import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { KnowledgeApiService } from './knowledge-api.service';

describe('KnowledgeApiService', () => {
  let api: KnowledgeApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(KnowledgeApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('starts indexing and reads the status of a workspace', async () => {
    const started = api.index('w1');
    const post = http.expectOne('/api/workspaces/w1/index');
    expect(post.request.method).toBe('POST');
    post.flush({ state: 'queued' });
    expect((await started).state).toBe('queued');

    const status = api.status('w1');
    http.expectOne('/api/workspaces/w1/index-status').flush({ state: 'completed' });
    expect((await status).state).toBe('completed');
  });

  it('searches by meaning with scope and workspace', async () => {
    const result = api.search('where are orders saved', 'code', 'w1', 5);
    const req = http.expectOne('/api/knowledge/search');
    expect(req.request.body).toEqual({
      query: 'where are orders saved',
      scope: 'code',
      workspaceId: 'w1',
      limit: 5,
    });
    req.flush({ code: [], conversations: [], workspaceIndexed: true });
    expect((await result).workspaceIndexed).toBe(true);
  });
});
