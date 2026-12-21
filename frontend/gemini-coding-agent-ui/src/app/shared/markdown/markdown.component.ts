import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { renderMarkdown } from './render-markdown';

@Component({
  selector: 'app-markdown',
  template: `<div class="markdown" [innerHTML]="html()" (click)="onClick($event)"></div>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MarkdownComponent {
  readonly content = input.required<string>();
  protected readonly html = computed(() => renderMarkdown(this.content()));

  protected async onClick(event: MouseEvent): Promise<void> {
    const button = (event.target as HTMLElement).closest('.copy-code');
    const code = button?.closest('.code-block')?.querySelector('code')?.textContent;
    if (!button || code == null) {
      return;
    }
    try {
      await navigator.clipboard.writeText(code);
      button.textContent = 'Copied';
    } catch {
      button.textContent = 'Copy failed';
    }
    setTimeout(() => (button.textContent = 'Copy'), 1500);
  }
}
