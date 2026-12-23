import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

interface DiffLine {
  kind: 'add' | 'del' | 'hunk' | 'meta' | 'context';
  text: string;
}

export function parseDiff(diff: string | null | undefined): DiffLine[] {
  if (!diff) {
    return [];
  }
  return diff
    .replace(/\n$/, '')
    .split('\n')
    .map((text) => {
      if (text.startsWith('+++') || text.startsWith('---')) {
        return { kind: 'meta', text };
      }
      if (text.startsWith('@@')) {
        return { kind: 'hunk', text };
      }
      if (text.startsWith('+')) {
        return { kind: 'add', text };
      }
      if (text.startsWith('-')) {
        return { kind: 'del', text };
      }
      return { kind: 'context', text };
    });
}

/** Shows a unified diff with added and removed lines colored. Text is bound as text, never as HTML. */
@Component({
  selector: 'app-diff-view',
  template: `
    @if (lines().length) {
      <pre
        class="diff"
      ><code>@for (line of lines(); track $index) {<span [class]="line.kind">{{ line.text }}</span>
}</code></pre>
    } @else {
      <p class="empty">No changes.</p>
    }
  `,
  styles: `
    .diff {
      margin: 0;
      padding: 8px 0;
      background: #0d1117;
      color: #c9d1d9;
      border-radius: 8px;
      font-family: var(--mono, monospace);
      font-size: 12px;
      line-height: 1.45;
      overflow: auto;
      max-height: 480px;
    }
    span {
      display: inline-block;
      min-width: 100%;
      padding: 0 10px;
      box-sizing: border-box;
    }
    .add {
      background: rgba(46, 160, 67, 0.25);
      color: #aff5b4;
    }
    .del {
      background: rgba(248, 81, 73, 0.25);
      color: #ffdcd7;
    }
    .hunk {
      color: #79c0ff;
    }
    .meta {
      color: #8b949e;
      font-weight: 600;
    }
    .empty {
      font-size: 12px;
      opacity: 0.6;
      margin: 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiffViewComponent {
  readonly diff = input<string | null | undefined>(null);
  protected readonly lines = computed(() => parseDiff(this.diff()));
}
