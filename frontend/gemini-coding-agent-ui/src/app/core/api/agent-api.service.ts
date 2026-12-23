import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AgentProfileDto,
  AgentRunDto,
  AgentStepDto,
  ApprovalDto,
  ChangeSetDto,
  PendingApprovalDto,
  RevertResultDto,
  ToolPolicyDto,
  ToolPolicyValue,
} from './models';

@Injectable({ providedIn: 'root' })
export class AgentApiService {
  private readonly http = inject(HttpClient);

  start(
    workspaceId: string,
    task: string,
    mode: 'default' | 'deep',
    profile = 'general',
  ): Promise<AgentRunDto> {
    return firstValueFrom(
      this.http.post<AgentRunDto>('/api/agent/tasks', { workspaceId, task, mode, profile }),
    );
  }

  /** Runs of one workspace, or of all workspaces when no ID is given (newest first). */
  list(workspaceId?: string): Promise<AgentRunDto[]> {
    const params = workspaceId
      ? new HttpParams().set('workspaceId', workspaceId)
      : new HttpParams();
    return firstValueFrom(this.http.get<AgentRunDto[]>('/api/agent/tasks', { params }));
  }

  profiles(): Promise<AgentProfileDto[]> {
    return firstValueFrom(this.http.get<AgentProfileDto[]>('/api/agent/profiles'));
  }

  get(id: string): Promise<AgentRunDto> {
    return firstValueFrom(this.http.get<AgentRunDto>(`/api/agent/tasks/${id}`));
  }

  steps(id: string): Promise<AgentStepDto[]> {
    return firstValueFrom(this.http.get<AgentStepDto[]>(`/api/agent/tasks/${id}/steps`));
  }

  cancel(id: string): Promise<AgentRunDto> {
    return firstValueFrom(this.http.post<AgentRunDto>(`/api/agent/tasks/${id}/cancel`, null));
  }

  pending(): Promise<PendingApprovalDto[]> {
    return firstValueFrom(this.http.get<PendingApprovalDto[]>('/api/approvals/pending'));
  }

  approve(id: string): Promise<ApprovalDto> {
    return firstValueFrom(this.http.post<ApprovalDto>(`/api/approvals/${id}/approve`, null));
  }

  reject(id: string, reason: string | null): Promise<ApprovalDto> {
    return firstValueFrom(this.http.post<ApprovalDto>(`/api/approvals/${id}/reject`, { reason }));
  }

  changeSet(id: string): Promise<ChangeSetDto> {
    return firstValueFrom(this.http.get<ChangeSetDto>(`/api/change-sets/${id}`));
  }

  revert(id: string): Promise<RevertResultDto> {
    return firstValueFrom(this.http.post<RevertResultDto>(`/api/change-sets/${id}/revert`, null));
  }

  policies(workspaceId: string | null): Promise<ToolPolicyDto[]> {
    const params = workspaceId ? new HttpParams().set('workspaceId', workspaceId) : undefined;
    return firstValueFrom(this.http.get<ToolPolicyDto[]>('/api/tool-policies', { params }));
  }

  setPolicy(
    toolName: string,
    workspaceId: string | null,
    policy: ToolPolicyValue | null,
  ): Promise<ToolPolicyDto[]> {
    return firstValueFrom(
      this.http.put<ToolPolicyDto[]>('/api/tool-policies', { toolName, workspaceId, policy }),
    );
  }
}
