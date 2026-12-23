import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AgentStepDto } from '../api/models';
import { AgentStreamService } from './agent-stream.service';

function sse(...events: string[]): Response {
  return new Response(events.join(''), {
    status: 200,
    headers: { 'Content-Type': 'text/event-stream' },
  });
}

const step = (sequence: number, kind: string) =>
  `id: ${sequence}\nevent: step\ndata: ${JSON.stringify({ sequence, kind, data: null })}\n\n`;

describe('AgentStreamService', () => {
  afterEach(() => vi.unstubAllGlobals());

  function setup(fetchMock: ReturnType<typeof vi.fn>): AgentStreamService {
    vi.stubGlobal('fetch', fetchMock);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'login', children: [] }])],
    });
    return TestBed.inject(AgentStreamService);
  }

  it('delivers steps and deltas until done', async () => {
    const service = setup(
      vi
        .fn()
        .mockResolvedValue(
          sse(
            step(3, 'model-turn'),
            'event: text-delta\ndata: {"text":"Hi"}\n\n',
            'event: done\ndata: {"status":"completed"}\n\n',
          ),
        ),
    );
    const seen: string[] = [];

    await service.follow(
      'r1',
      2,
      {
        onStep: (s: AgentStepDto) => seen.push(`step:${s.sequence}`),
        onDelta: (t) => seen.push(`delta:${t}`),
        onDone: (status) => seen.push(`done:${status}`),
      },
      new AbortController().signal,
    );

    expect(seen).toEqual(['step:3', 'delta:Hi', 'done:completed']);
  });

  it('reconnects with Last-Event-ID after the connection drops', async () => {
    vi.useFakeTimers();
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(sse(step(5, 'tool-result')))
      .mockResolvedValueOnce(
        sse(step(6, 'status'), 'event: done\ndata: {"status":"awaiting-approval"}\n\n'),
      );
    const service = setup(fetchMock);
    const steps: number[] = [];

    const done = service.follow(
      'r1',
      4,
      { onStep: (s) => steps.push(s.sequence), onDelta: () => {}, onDone: () => {} },
      new AbortController().signal,
    );
    await vi.runAllTimersAsync();
    await done;
    vi.useRealTimers();

    expect(steps).toEqual([5, 6]);
    expect(fetchMock.mock.calls[0][1].headers['Last-Event-ID']).toBe('4');
    expect(fetchMock.mock.calls[1][1].headers['Last-Event-ID']).toBe('5');
  });
});
