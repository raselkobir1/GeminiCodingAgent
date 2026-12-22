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

export interface MessageDto {
  id: string;
  role: MessageRole;
  content: string;
  status: MessageStatus;
  model: string | null;
  createdAt: string;
}

/** RFC 7807 problem response from the API. */
export interface ProblemDetails {
  title?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

/** Turns an API problem into one readable sentence. */
export function problemMessage(problem: ProblemDetails | null | undefined, fallback: string): string {
  if (!problem) {
    return fallback;
  }
  const fieldErrors = problem.errors ? Object.values(problem.errors).flat() : [];
  return fieldErrors.length > 0 ? fieldErrors.join(' ') : (problem.title ?? fallback);
}
