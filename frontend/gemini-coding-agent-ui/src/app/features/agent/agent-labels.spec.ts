import { AgentStepDto } from '../../core/api/models';
import { commandSummary, describeCall } from './agent-labels';

describe('agent labels', () => {
  it('summarises build and test results', () => {
    expect(
      commandSummary({
        command: 'dotnet build',
        exitCode: 1,
        errors: 2,
        warnings: 1,
        durationMs: 4200,
        testsPassed: null,
      }),
    ).toBe('2 errors · 1 warning · 4.2 s');
    expect(
      commandSummary({
        command: 'dotnet test',
        exitCode: 1,
        errors: 0,
        warnings: 0,
        durationMs: 900,
        testsPassed: 40,
        testsFailed: 1,
        testsSkipped: 2,
      }),
    ).toBe('1 failed · 40 passed · 2 skipped · 0.9 s');
    expect(
      commandSummary({
        command: 'npm run build',
        exitCode: 0,
        errors: 0,
        warnings: 0,
        durationMs: 1000,
      }),
    ).toBe('exit code 0 · 1.0 s');
    expect(commandSummary({ command: 'x', timedOut: true })).toBe('timed out');
    expect(commandSummary({ path: 'a.cs' })).toBe('');
  });

  it('describes a command by its command line', () => {
    const step = {
      toolName: 'dotnet_build',
      data: { command: 'dotnet build -c Debug', arguments: {} },
    } as unknown as AgentStepDto;
    expect(describeCall(step)).toBe('dotnet build -c Debug');
  });
});
