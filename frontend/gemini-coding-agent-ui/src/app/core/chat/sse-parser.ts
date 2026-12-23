export interface SseMessage {
  event: string;
  data: string;
  id?: string;
}

/**
 * Incremental Server-Sent Events parser (WHATWG event-stream format).
 * Feed it decoded text in any chunk sizes; it returns complete events.
 */
export class SseParser {
  private buffer = '';
  private event = '';
  private data: string[] = [];
  private id: string | undefined;

  push(text: string): SseMessage[] {
    this.buffer += text;
    const messages: SseMessage[] = [];

    let newline: number;
    while ((newline = this.findLineEnd()) >= 0) {
      let line = this.buffer.slice(0, newline);
      const skip = this.buffer[newline] === '\r' && this.buffer[newline + 1] === '\n' ? 2 : 1;
      this.buffer = this.buffer.slice(newline + skip);
      if (line.endsWith('\r')) {
        line = line.slice(0, -1);
      }

      if (line === '') {
        if (this.data.length > 0) {
          messages.push({
            event: this.event || 'message',
            data: this.data.join('\n'),
            id: this.id,
          });
        }
        this.event = '';
        this.data = [];
        continue;
      }

      if (line.startsWith(':')) {
        continue; // comment / heartbeat
      }

      const colon = line.indexOf(':');
      const field = colon >= 0 ? line.slice(0, colon) : line;
      let value = colon >= 0 ? line.slice(colon + 1) : '';
      if (value.startsWith(' ')) {
        value = value.slice(1);
      }

      switch (field) {
        case 'event':
          this.event = value;
          break;
        case 'data':
          this.data.push(value);
          break;
        case 'id':
          this.id = value;
          break;
      }
    }

    return messages;
  }

  private findLineEnd(): number {
    const cr = this.buffer.indexOf('\r');
    const lf = this.buffer.indexOf('\n');
    if (cr < 0) {
      return lf;
    }
    if (lf < 0) {
      // A lone '\r' at the very end may be the first half of '\r\n'; wait for more input.
      return cr === this.buffer.length - 1 ? -1 : cr;
    }
    return Math.min(cr, lf);
  }
}
