import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AttachmentDto } from './models';

export const ATTACHMENT_ACCEPT =
  '.png,.jpg,.jpeg,.webp,.pdf,.cs,.csproj,.sln,.slnx,.props,.targets,.json,.xml,.config,.razor,.cshtml,' +
  '.ts,.tsx,.js,.mjs,.cjs,.html,.css,.scss,.less,.md,.txt,.yml,.yaml,.toml,.sql,.sh,.ps1,.py';

@Injectable({ providedIn: 'root' })
export class AttachmentApiService {
  private readonly http = inject(HttpClient);

  upload(file: File): Promise<AttachmentDto> {
    const form = new FormData();
    form.append('file', file, file.name);
    return firstValueFrom(this.http.post<AttachmentDto>('/api/attachments', form));
  }

  remove(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`/api/attachments/${id}`));
  }
}
