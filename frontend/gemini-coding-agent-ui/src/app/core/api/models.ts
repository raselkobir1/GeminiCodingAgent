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
  return problemMessage(body && typeof body === 'object' ? (body as ProblemDetails) : null, fallback);
}

/** Turns an API problem into one readable sentence. */
export function problemMessage(problem: ProblemDetails | null | undefined, fallback: string): string {
  if (!problem) {
    return fallback;
  }
  const fieldErrors = problem.errors ? Object.values(problem.errors).flat() : [];
  return fieldErrors.length > 0 ? fieldErrors.join(' ') : (problem.title ?? fallback);
}
