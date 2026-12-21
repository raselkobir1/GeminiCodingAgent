import { SseParser } from './sse-parser';

describe('SseParser', () => {
  it('parses complete events with event name, id and data', () => {
    const parser = new SseParser();
    const events = parser.push('id: 1\nevent: text-delta\ndata: {"text":"Hi"}\n\n');
    expect(events).toEqual([{ id: '1', event: 'text-delta', data: '{"text":"Hi"}' }]);
  });

  it('handles events split across chunks', () => {
    const parser = new SseParser();
    expect(parser.push('event: text-de')).toEqual([]);
    expect(parser.push('lta\ndata: {"te')).toEqual([]);
    const events = parser.push('xt":"A"}\n\nevent: usage\ndata: {}\n\n');
    expect(events.map((e) => e.event)).toEqual(['text-delta', 'usage']);
    expect(events[0].data).toBe('{"text":"A"}');
  });

  it('supports CRLF line endings, including a CR at a chunk boundary', () => {
    const parser = new SseParser();
    expect(parser.push('event: a\r\ndata: 1\r')).toEqual([]);
    expect(parser.push('\n\r\n')).toEqual([{ event: 'a', data: '1', id: undefined }]);
  });

  it('ignores heartbeat comments and joins multi-line data', () => {
    const parser = new SseParser();
    const events = parser.push(': ping\n\ndata: line1\ndata: line2\n\n');
    expect(events).toEqual([{ event: 'message', data: 'line1\nline2', id: undefined }]);
  });
});
