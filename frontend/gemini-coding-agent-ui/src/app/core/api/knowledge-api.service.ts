import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { IndexStatusDto, KnowledgeSearchResultDto } from './models';

export type KnowledgeScope = 'code' | 'conversations' | 'all';

/** Project memory: workspace indexing and semantic search (Phase 6). */
@Injectable({ providedIn: 'root' })
export class KnowledgeApiService {
  private readonly http = inject(HttpClient);

  index(workspaceId: string): Promise<IndexStatusDto> {
    return firstValueFrom(
      this.http.post<IndexStatusDto>(`/api/workspaces/${workspaceId}/index`, null),
    );
  }

  status(workspaceId: string): Promise<IndexStatusDto> {
    return firstValueFrom(
      this.http.get<IndexStatusDto>(`/api/workspaces/${workspaceId}/index-status`),
    );
  }

  search(
    query: string,
    scope: KnowledgeScope,
    workspaceId?: string,
    limit?: number,
  ): Promise<KnowledgeSearchResultDto> {
    return firstValueFrom(
      this.http.post<KnowledgeSearchResultDto>('/api/knowledge/search', {
        query,
        scope,
        workspaceId: workspaceId ?? null,
        limit: limit ?? null,
      }),
    );
  }
}
