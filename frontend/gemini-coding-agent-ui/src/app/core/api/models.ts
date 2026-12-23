export interface UserDto {
  id: string;
  username: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresAt: string;
  user: UserDto;
}

export interface SetupStatus {
  setupRequired: boolean;
}

export interface ConversationDto {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export type MessageRole = 'user' | 'assistant';
export type MessageStatus = 'completed' | 'interrupted' | 'failed';

export interface AttachmentDto {
  id: string;
  fileName: string;
  kind: 'text' | 'image' | 'pdf';
  contentType: string;
  sizeBytes: number;
}

export interface MessageDto {
  id: string;
  role: MessageRole;
  content: string;
  status: MessageStatus;
  model: string | null;
  createdAt: string;
  attachments: AttachmentDto[];
}

export interface WorkspaceDto {
  id: string;
  name: string;
  rootPath: string;
  excludedDirectories: string[];
  defaultExcludedDirectories: string[];
  createdAt: string;
  updatedAt: string;
}

export interface TreeNodeDto {
  name: string;
  path: string;
  type: 'file' | 'directory';
  size: number | null;
  readable: boolean;
  children: TreeNodeDto[] | null;
}

export interface FileContentDto {
  path: string;
  content: string;
  sha256: string;
  sizeBytes: number;
  totalLines: number;
  startLine: number;
  endLine: number;
}

export interface SearchMatchDto {
  path: string;
  line: number;
  column: number;
  text: string;
}

export interface WorkspaceSearchResultDto {
  matches: SearchMatchDto[];
  filesSearched: number;
  truncated: boolean;
  timedOut: boolean;
}

/** RFC 7807 problem response from the API. */
export interface ProblemDetails {
  title?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

/** Reads the problem body from an HttpClient error, if there is one. */
export function errorMessage(error: unknown, fallback: string): string {
  const body = (error as { error?: unknown } | null)?.error;
  return problemMessage(
    body && typeof body === 'object' ? (body as ProblemDetails) : null,
    fallback,
  );
}

/** Turns an API problem into one readable sentence. */
export function problemMessage(
  problem: ProblemDetails | null | undefined,
  fallback: string,
): string {
  if (!problem) {
    return fallback;
  }
  const fieldErrors = problem.errors ? Object.values(problem.errors).flat() : [];
  return fieldErrors.length > 0 ? fieldErrors.join(' ') : (problem.title ?? fallback);
}

export type AgentRunStatus =
  'queued' | 'running' | 'awaiting-approval' | 'completed' | 'failed' | 'cancelled' | 'timed-out';

export const FINISHED_STATUSES: readonly AgentRunStatus[] = [
  'completed',
  'failed',
  'cancelled',
  'timed-out',
];

export interface AgentRunDto {
  id: string;
  workspaceId: string;
  task: string;
  model: string;
  profile: string;
  status: AgentRunStatus;
  iterations: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number | null;
  error: string | null;
  changeSetId: string | null;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
  plan: PlanItemDto[];
}

export type PlanStatus = 'pending' | 'in-progress' | 'done';

export interface PlanItemDto {
  text: string;
  status: PlanStatus;
}

export interface AgentProfileDto {
  name: string;
  title: string;
  description: string;
  readOnly: boolean;
}

export type AgentStepKind =
  'task' | 'model-turn' | 'tool-result' | 'approval-requested' | 'approval-decided' | 'status';

export interface AgentStepDto {
  sequence: number;
  kind: AgentStepKind;
  text: string | null;
  toolCallId: string | null;
  toolName: string | null;
  outcome: 'succeeded' | 'failed' | 'blocked' | 'rejected' | 'interrupted' | null;
  // Kind-specific details (calls, arguments, diff, approval id, status).
  data: Record<string, unknown> | null;
  createdAt: string;
}

export interface ApprovalDto {
  id: string;
  runId: string;
  toolName: string;
  summary: string;
  preview: string | null;
  arguments: Record<string, unknown>;
  status: 'pending' | 'approved' | 'rejected' | 'expired';
  reason: string | null;
  createdAt: string;
  expiresAt: string;
  decidedAt: string | null;
}

export interface PendingApprovalDto {
  approval: ApprovalDto;
  workspaceId: string;
  task: string;
}

export interface FileChangeDto {
  path: string;
  operation: 'create' | 'edit' | 'overwrite';
  reverted: boolean;
  state: 'applied' | 'modified-since' | 'missing' | 'reverted' | 'unavailable';
  diff: string | null;
  added: number;
  removed: number;
}

export interface ChangeSetDto {
  id: string;
  runId: string;
  workspaceId: string;
  status: 'applied' | 'reverted' | 'partially-reverted';
  createdAt: string;
  revertedAt: string | null;
  files: FileChangeDto[];
}

export interface RevertResultDto {
  changeSet: ChangeSetDto;
  reverted: string[];
  conflicts: { path: string; reason: string }[];
}

export interface ToolPolicyDto {
  toolName: string;
  description: string;
  risk: 'read' | 'write' | 'overwrite' | 'execute';
  defaultPolicy: ToolPolicyValue;
  userPolicy: ToolPolicyValue | null;
  workspacePolicy: ToolPolicyValue | null;
  effectivePolicy: ToolPolicyValue;
}

export type ToolPolicyValue = 'allow' | 'require-approval' | 'deny';

// ---- Project memory (Phase 6) ----

export type IndexState = 'not-indexed' | 'queued' | 'running' | 'completed' | 'failed';

export interface IndexRunDto {
  state: IndexState;
  startedAt: string | null;
  finishedAt: string | null;
  filesScanned: number;
  filesIndexed: number;
  filesRemoved: number;
  filesSkipped: number;
  chunksEmbedded: number;
  truncated: boolean;
  error: string | null;
}

export interface IndexStatusDto {
  workspaceId: string;
  state: IndexState;
  indexedFiles: number;
  chunks: number;
  lastIndexedAt: string | null;
  embeddingModel: string | null;
  activeEmbeddingModel: string;
  currentRun: IndexRunDto | null;
}

export interface CodeHitDto {
  path: string;
  startLine: number;
  endLine: number;
  symbol: string | null;
  content: string;
  score: number;
}

export interface ConversationHitDto {
  conversationId: string;
  title: string;
  summary: string;
  updatedAt: string;
  score: number;
}

export interface KnowledgeSearchResultDto {
  code: CodeHitDto[];
  conversations: ConversationHitDto[];
  workspaceIndexed: boolean;
}

// ---- Usage dashboard (Phase 7) ----

export interface UsageTotalsDto {
  calls: number;
  inputTokens: number;
  outputTokens: number;
  thinkingTokens: number;
  costUsd: number | null;
}

export interface UsageDayDto extends UsageTotalsDto {
  day: string;
}

export interface UsageGroupDto extends UsageTotalsDto {
  name: string;
}

export interface UsageSummaryDto {
  from: string;
  to: string;
  totals: UsageTotalsDto;
  days: UsageDayDto[];
  models: UsageGroupDto[];
  operations: UsageGroupDto[];
}
