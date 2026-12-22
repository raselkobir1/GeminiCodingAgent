import { AgentRunStatus, AgentStepDto } from '../../core/api/models';

export const STATUS_LABELS: Record<AgentRunStatus, string> = {
  queued: 'Queued',
  running: 'Working',
  'awaiting-approval': 'Waiting for your approval',
  completed: 'Completed',
  failed: 'Failed',
  cancelled: 'Cancelled',
  'timed-out': 'Timed out',
};

export function statusLabel(status: string | null | undefined): string {
  return STATUS_LABELS[status as AgentRunStatus] ?? status ?? '';
}

/** A short description of a tool call, from its arguments: "read_file src/Program.cs". */
export function describeCall(step: AgentStepDto): string {
  const args = (step.data?.['arguments'] ?? {}) as Record<string, unknown>;
  const detail = args['path'] ?? args['query'] ?? '';
  return `${step.toolName ?? 'tool'}${detail ? ' ' + String(detail) : ''}`;
}

export const OUTCOME_ICONS: Record<string, string> = {
  succeeded: '✓',
  failed: '✗',
  blocked: '⛔',
  rejected: '↩',
  interrupted: '⚠',
};
