import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { FileContentDto, TreeNodeDto, WorkspaceDto, WorkspaceSearchResultDto } from './models';

export interface SearchOptions {
  query: string;
  regex?: boolean;
  caseSensitive?: boolean;
  glob?: string;
}

@Injectable({ providedIn: 'root' })
export class WorkspaceApiService {
  private readonly http = inject(HttpClient);

  list(): Promise<WorkspaceDto[]> {
    return firstValueFrom(this.http.get<WorkspaceDto[]>('/api/workspaces'));
  }

  get(id: string): Promise<WorkspaceDto> {
    return firstValueFrom(this.http.get<WorkspaceDto>(`/api/workspaces/${id}`));
  }

  register(rootPath: string, name: string | null): Promise<WorkspaceDto> {
    return firstValueFrom(this.http.post<WorkspaceDto>('/api/workspaces', { rootPath, name }));
  }

  update(id: string, name: string, excludedDirectories: string[]): Promise<WorkspaceDto> {
    return firstValueFrom(
      this.http.patch<WorkspaceDto>(`/api/workspaces/${id}`, { name, excludedDirectories }),
    );
  }

  remove(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`/api/workspaces/${id}`));
  }

  files(id: string, path: string): Promise<TreeNodeDto[]> {
    const params = new HttpParams().set('path', path);
    return firstValueFrom(this.http.get<TreeNodeDto[]>(`/api/workspaces/${id}/files`, { params }));
  }

  file(id: string, path: string): Promise<FileContentDto> {
    const params = new HttpParams().set('path', path);
    return firstValueFrom(this.http.get<FileContentDto>(`/api/workspaces/${id}/file`, { params }));
  }

  search(id: string, options: SearchOptions): Promise<WorkspaceSearchResultDto> {
    let params = new HttpParams()
      .set('query', options.query)
      .set('regex', !!options.regex)
      .set('caseSensitive', !!options.caseSensitive);
    if (options.glob?.trim()) {
      params = params.set('glob', options.glob.trim());
    }
    return firstValueFrom(
      this.http.get<WorkspaceSearchResultDto>(`/api/workspaces/${id}/search`, { params }),
    );
  }
}
