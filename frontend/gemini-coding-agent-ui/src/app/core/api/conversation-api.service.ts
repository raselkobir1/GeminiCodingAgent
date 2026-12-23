import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConversationDto, MessageDto, PagedResult } from './models';

@Injectable({ providedIn: 'root' })
export class ConversationApiService {
  private readonly http = inject(HttpClient);

  list(search: string, page = 1, pageSize = 50): Promise<PagedResult<ConversationDto>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search.trim()) {
      params = params.set('search', search.trim());
    }
    return firstValueFrom(
      this.http.get<PagedResult<ConversationDto>>('/api/conversations', { params }),
    );
  }

  create(title: string | null = null): Promise<ConversationDto> {
    return firstValueFrom(this.http.post<ConversationDto>('/api/conversations', { title }));
  }

  get(id: string): Promise<ConversationDto> {
    return firstValueFrom(this.http.get<ConversationDto>(`/api/conversations/${id}`));
  }

  rename(id: string, title: string): Promise<ConversationDto> {
    return firstValueFrom(this.http.patch<ConversationDto>(`/api/conversations/${id}`, { title }));
  }

  delete(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`/api/conversations/${id}`));
  }

  messages(id: string): Promise<MessageDto[]> {
    return firstValueFrom(this.http.get<MessageDto[]>(`/api/conversations/${id}/messages`));
  }
}
