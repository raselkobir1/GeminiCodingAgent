import { ChatStreamHandlers, dispatch } from './chat-stream.service';

describe('dispatch', () => {
  it('routes each event type to its handler', () => {
    const calls: string[] = [];
    const handlers: ChatStreamHandlers = {
      onStart: (s) => calls.push(`start:${s.assistantMessageId}`),
      onDelta: (t) => calls.push(`delta:${t}`),
      onUsage: (u) => calls.push(`usage:${u.totalTokens}`),
      onError: (m) => calls.push(`error:${m}`),
      onEnd: (e) => calls.push(`end:${e.status}`),
    };

    dispatch('message-start', '{"assistantMessageId":"a1"}', handlers);
    dispatch('text-delta', '{"text":"Hi"}', handlers);
    dispatch('usage', '{"totalTokens":12}', handlers);
    dispatch('error', '{"message":"boom"}', handlers);
    dispatch('message-end', '{"status":"failed"}', handlers);
    dispatch('unknown', '{}', handlers);

    expect(calls).toEqual(['start:a1', 'delta:Hi', 'usage:12', 'error:boom', 'end:failed']);
  });
});

describe('ChatStreamService.send', () => {
  afterEach(() => vi.unstubAllGlobals());

  async function sentBody(attachmentIds?: string[], contextIds?: string[]): Promise<unknown> {
    const fetchMock = vi
      .fn()
      .mockResolvedValue(
        new Response('', { status: 200, headers: { 'Content-Type': 'text/event-stream' } }),
      );
    vi.stubGlobal('fetch', fetchMock);
    const { TestBed } = await import('@angular/core/testing');
    const { provideRouter } = await import('@angular/router');
    const { ChatStreamService } = await import('./chat-stream.service');
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'login', children: [] }])],
    });
    const handlers = {
      onStart: vi.fn(),
      onDelta: vi.fn(),
      onUsage: vi.fn(),
      onError: vi.fn(),
      onEnd: vi.fn(),
    };
    await TestBed.inject(ChatStreamService).send(
      'c1',
      'hi',
      handlers,
      new AbortController().signal,
      attachmentIds,
      contextIds,
    );
    return JSON.parse(fetchMock.mock.calls[0][1].body as string);
  }

  it('sends only the content when nothing is attached', async () => {
    expect(await sentBody()).toEqual({ content: 'hi' });
  });

  it('sends attachment ids with the message', async () => {
    expect(await sentBody(['a1', 'a2'])).toEqual({ content: 'hi', attachmentIds: ['a1', 'a2'] });
  });

  it('sends earlier conversations used as context', async () => {
    expect(await sentBody([], ['c9'])).toEqual({ content: 'hi', contextConversationIds: ['c9'] });
  });
});
