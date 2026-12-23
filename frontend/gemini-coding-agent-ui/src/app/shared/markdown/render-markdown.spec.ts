import { escapeHtml, highlightFile, renderMarkdown } from './render-markdown';

describe('renderMarkdown', () => {
  it('renders fenced code with highlighting, a language label and a copy button', () => {
    const html = renderMarkdown('```csharp\nvar x = 1;\n```');
    expect(html).toContain('class="code-block"');
    expect(html).toContain('class="code-lang">csharp<');
    expect(html).toContain('class="copy-code"');
    expect(html).toContain('hljs-keyword');
  });

  it('escapes code in unknown languages', () => {
    const html = renderMarkdown('```nosuchlang\n<script>alert(1)</script>\n```');
    expect(html).not.toContain('<script>');
    expect(html).toContain('&lt;script&gt;');
  });

  it('shows raw HTML from the model as text', () => {
    const html = renderMarkdown('Hello <img src=x onerror=alert(1)> world');
    expect(html).not.toContain('<img');
    expect(html).toContain('&lt;img');
  });

  it('escapes all special characters', () => {
    expect(escapeHtml(`<a href="x">'&'</a>`)).toBe(
      '&lt;a href=&quot;x&quot;&gt;&#39;&amp;&#39;&lt;/a&gt;',
    );
  });
});

describe('highlightFile', () => {
  it('highlights by file extension', () => {
    expect(highlightFile('Program.cs', 'public class A {}')).toContain('hljs-keyword');
  });

  it('escapes unknown file types instead of rendering them', () => {
    expect(highlightFile('notes.unknownext', '<script>alert(1)</script>')).toBe(
      '&lt;script&gt;alert(1)&lt;/script&gt;',
    );
  });
});
