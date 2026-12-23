import hljs from 'highlight.js/lib/common';
import { Marked, Tokens } from 'marked';

export function escapeHtml(text: string): string {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function highlight(code: string, lang: string | undefined): { html: string; language: string } {
  const language = (lang ?? '').trim().split(/\s+/)[0].toLowerCase();
  if (language && hljs.getLanguage(language)) {
    return { html: hljs.highlight(code, { language, ignoreIllegals: true }).value, language };
  }
  return { html: escapeHtml(code), language: language || 'text' };
}

const markdown = new Marked({
  gfm: true,
  breaks: false,
  renderer: {
    code({ text, lang }: Tokens.Code): string {
      const { html, language } = highlight(text, lang);
      return (
        `<div class="code-block">` +
        `<div class="code-header"><span class="code-lang">${escapeHtml(language)}</span>` +
        `<span class="copy-code" role="button" title="Copy code">Copy</span></div>` +
        `<pre><code class="hljs language-${escapeHtml(language)}">${html}</code></pre>` +
        `</div>`
      );
    },
    // The model's raw HTML is shown as text, never rendered.
    html({ text }: Tokens.HTML | Tokens.Tag): string {
      return escapeHtml(text);
    },
  },
});

/** Converts model Markdown to HTML. Angular's sanitizer still runs on the result when it is bound. */
export function renderMarkdown(source: string): string {
  return markdown.parse(source, { async: false });
}

const extensionLanguages: Record<string, string> = {
  cs: 'csharp',
  csproj: 'xml',
  props: 'xml',
  targets: 'xml',
  config: 'xml',
  slnx: 'xml',
  razor: 'xml',
  cshtml: 'xml',
  ts: 'typescript',
  tsx: 'typescript',
  js: 'javascript',
  mjs: 'javascript',
  cjs: 'javascript',
  html: 'xml',
  htm: 'xml',
  yml: 'yaml',
  md: 'markdown',
  ps1: 'powershell',
  sh: 'bash',
  py: 'python',
  dockerfile: 'dockerfile',
};

/** Highlights a whole file by its name. Unknown types are escaped plain text. */
export function highlightFile(fileName: string, code: string): string {
  const lower = fileName.toLowerCase();
  const ext =
    lower === 'dockerfile' ? 'dockerfile' : lower.includes('.') ? lower.split('.').pop()! : '';
  return highlight(code, extensionLanguages[ext] ?? ext).html;
}
