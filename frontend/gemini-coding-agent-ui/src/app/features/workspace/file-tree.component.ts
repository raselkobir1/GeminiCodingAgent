import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

export interface TreeItem {
  name: string;
  path: string;
  type: 'file' | 'directory';
  readable: boolean;
  expanded: boolean;
  loading: boolean;
  children: TreeItem[] | null;
}

/** A recursive folder tree. Folders load their children when first opened. */
@Component({
  selector: 'app-file-tree',
  template: `
    <ul class="tree">
      @for (item of items(); track item.path) {
        <li>
          @if (item.type === 'directory') {
            <button class="row dir" (click)="toggle.emit(item)">
              <span class="caret">{{ item.expanded ? '▾' : '▸' }}</span> {{ item.name }}
              @if (item.loading) {
                <span class="muted">…</span>
              }
            </button>
            @if (item.expanded && item.children) {
              <app-file-tree
                [items]="item.children"
                [selected]="selected()"
                (toggle)="toggle.emit($event)"
                (open)="open.emit($event)"
              />
            }
          } @else {
            <button
              class="row file"
              [class.selected]="item.path === selected()"
              [class.disabled]="!item.readable"
              [title]="item.readable ? item.path : 'This file type cannot be opened'"
              (click)="item.readable && open.emit(item)"
            >
              {{ item.name }}
            </button>
          }
        </li>
      }
    </ul>
  `,
  styles: `
    .tree {
      list-style: none;
      margin: 0;
      padding-left: 14px;
    }
    :host > .tree {
      padding-left: 4px;
    }
    .row {
      display: block;
      width: 100%;
      text-align: left;
      background: none;
      border: none;
      color: inherit;
      padding: 3px 6px;
      border-radius: 6px;
      font-size: 13px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .row:hover {
      background: var(--hover, #eef0f4);
    }
    .selected {
      background: var(--accent-soft, #e3e8ff);
    }
    .disabled {
      opacity: 0.45;
      cursor: default;
    }
    .caret {
      display: inline-block;
      width: 12px;
    }
    .muted {
      opacity: 0.6;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FileTreeComponent {
  readonly items = input.required<TreeItem[]>();
  readonly selected = input<string | null>(null);
  readonly toggle = output<TreeItem>();
  readonly open = output<TreeItem>();
}
