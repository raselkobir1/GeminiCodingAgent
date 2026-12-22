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
