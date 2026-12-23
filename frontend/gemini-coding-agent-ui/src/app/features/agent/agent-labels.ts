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
  const command = step.data?.['command'];
  if (typeof command === 'string') {
    return command;
  }
  const detail = args['path'] ?? args['project'] ?? args['query'] ?? '';
  return `${step.toolName ?? 'tool'}${detail ? ' ' + String(detail) : ''}`;
}

export const OUTCOME_ICONS: Record<string, string> = {
  succeeded: '✓',
  failed: '✗',
  blocked: '⛔',
  rejected: '↩',
  interrupted: '⚠',
};

/** "2 errors · 3 warnings" or "1 failed · 40 passed" for a build or test command result; empty for other tools. */
export function commandSummary(data: Record<string, unknown> | null | undefined): string {
  if (!data || !('command' in data)) {
    return '';
  }
  if (data['timedOut']) {
    return 'timed out';
  }
  const parts: string[] = [];
  const errors = Number(data['errors'] ?? 0);
  const warnings = Number(data['warnings'] ?? 0);
  if (errors || warnings) {
    parts.push(
      `${errors} error${errors === 1 ? '' : 's'}`,
      `${warnings} warning${warnings === 1 ? '' : 's'}`,
    );
  }
  if (data['testsPassed'] !== null && data['testsPassed'] !== undefined) {
    parts.push(`${data['testsFailed']} failed`, `${data['testsPassed']} passed`);
    if (Number(data['testsSkipped'])) {
      parts.push(`${data['testsSkipped']} skipped`);
    }
  }
  if (!parts.length) {
    parts.push(`exit code ${data['exitCode']}`);
  }
  const seconds = Number(data['durationMs'] ?? 0) / 1000;
  return `${parts.join(' · ')} · ${seconds.toFixed(1)} s`;
}
