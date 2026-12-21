import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnDestroy,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ConversationApiService } from '../../core/api/conversation-api.service';
import { ConversationDto, MessageRole, MessageStatus } from '../../core/api/models';
import { ChatRequestError, ChatStreamService, Usage } from '../../core/chat/chat-stream.service';
import { MarkdownComponent } from '../../shared/markdown/markdown.component';

interface ChatMessage {
  id: string;
  role: MessageRole;
  content: string;
  status: MessageStatus | 'streaming';
  error?: string;
  usage?: Usage;
}

@Component({
  selector: 'app-chat-page',
  imports: [FormsModule, MarkdownComponent, RouterLink],
  templateUrl: './chat-page.component.html',
  styleUrl: './chat-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChatPageComponent implements OnDestroy {
  private readonly api = inject(ConversationApiService);
  private readonly stream = inject(ChatStreamService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);

  /** Conversation ID from the route (/chat/:id), bound by withComponentInputBinding. */
  readonly id = input<string | undefined>();

  protected readonly conversations = signal<ConversationDto[]>([]);
  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly loadingMessages = signal(false);
  protected readonly sending = signal(false);
  protected readonly pageError = signal<string | null>(null);
  protected readonly search = signal('');
  protected draft = '';

  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private abort: AbortController | null = null;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  /** Set while a new conversation is created by sending, so the route change does not reload it. */
  private skipLoadFor: string | null = null;

  constructor() {
    void this.loadConversations();

    effect(() => {
      const id = this.id();
      untracked(() => void this.openConversation(id));
    });
  }

  ngOnDestroy(): void {
    this.abort?.abort();
    clearTimeout(this.searchTimer);
  }

  protected onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => void this.loadConversations(), 300);
  }

  protected newChat(): void {
    if (this.sending()) {
      return;
    }
    void this.router.navigate(['/chat']);
  }

  protected async rename(conversation: ConversationDto, event: Event): Promise<void> {
    event.stopPropagation();
    const title = window.prompt('Rename conversation', conversation.title)?.trim();
    if (!title || title === conversation.title) {
      return;
    }
    const updated = await this.api.rename(conversation.id, title);
    this.conversations.update((list) => list.map((c) => (c.id === updated.id ? updated : c)));
  }

  protected async remove(conversation: ConversationDto, event: Event): Promise<void> {
    event.stopPropagation();
    if (!window.confirm(`Delete "${conversation.title}"? This cannot be undone.`)) {
      return;
    }
    await this.api.delete(conversation.id);
    this.conversations.update((list) => list.filter((c) => c.id !== conversation.id));
    if (this.id() === conversation.id) {
      void this.router.navigate(['/chat']);
    }
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      void this.send();
    }
  }

  protected stop(): void {
    this.abort?.abort();
  }

  protected async send(): Promise<void> {
    const content = this.draft.trim();
    if (!content || this.sending()) {
      return;
    }

    this.sending.set(true);
    this.pageError.set(null);
    let conversationId = this.id();

    try {
      if (!conversationId) {
        const created = await this.api.create();
        conversationId = created.id;
        this.conversations.update((list) => [created, ...list]);
        this.skipLoadFor = created.id;
        this.messages.set([]);
        await this.router.navigate(['/chat', created.id]);
      }

      this.draft = '';
      const assistantTempId = crypto.randomUUID();
      this.messages.update((list) => [
        ...list,
        { id: crypto.randomUUID(), role: 'user', content, status: 'completed' },
        { id: assistantTempId, role: 'assistant', content: '', status: 'streaming' },
      ]);
      this.scrollToBottom();

      let assistantId: string = assistantTempId;
      const patch = (change: (m: ChatMessage) => ChatMessage) =>
        this.messages.update((list) => list.map((m) => (m.id === assistantId ? change(m) : m)));

      this.abort = new AbortController();
      try {
        await this.stream.send(
          conversationId,
          content,
          {
            onStart: (start) => {
              patch((m) => ({ ...m, id: start.assistantMessageId }));
              assistantId = start.assistantMessageId;
              this.touchConversation(start.conversationId, start.conversationTitle);
            },
            onDelta: (text) => {
              patch((m) => ({ ...m, content: m.content + text }));
              this.scrollToBottom();
            },
            onUsage: (usage) => patch((m) => ({ ...m, usage })),
            onError: (message) => patch((m) => ({ ...m, error: message })),
            onEnd: (end) => patch((m) => ({ ...m, status: end.status })),
          },
          this.abort.signal,
        );
        patch((m) => (m.status === 'streaming' ? { ...m, status: 'interrupted' } : m));
      } catch (e) {
        if (e instanceof DOMException && e.name === 'AbortError') {
          patch((m) => ({ ...m, status: 'interrupted' }));
        } else {
          const message = e instanceof ChatRequestError ? e.message : 'The connection to the server was lost.';
          patch((m) => ({ ...m, status: 'failed', error: message }));
        }
      }
    } catch {
      this.pageError.set('Could not create the conversation. Is the API running?');
    } finally {
      this.abort = null;
      this.sending.set(false);
    }
  }

  protected trackStatus(m: ChatMessage): string {
    if (m.status === 'interrupted') {
      return 'Stopped — the answer is incomplete.';
    }
    if (m.status === 'failed') {
      return m.error ?? 'The answer failed.';
    }
    return '';
  }

  private async openConversation(id: string | undefined): Promise<void> {
    this.pageError.set(null);
    if (!id) {
      this.messages.set([]);
      return;
    }
    if (this.skipLoadFor === id) {
      this.skipLoadFor = null;
      return;
    }

    this.loadingMessages.set(true);
    try {
      const messages = await this.api.messages(id);
      if (this.id() !== id) {
        return; // the user switched conversations meanwhile
      }
      this.messages.set(messages.map((m) => ({ ...m, error: m.status === 'failed' ? 'The answer failed.' : undefined })));
      this.scrollToBottom();
    } catch {
      this.messages.set([]);
      this.pageError.set('This conversation could not be loaded.');
    } finally {
      this.loadingMessages.set(false);
    }
  }

  private async loadConversations(): Promise<void> {
    try {
      const result = await this.api.list(this.search());
      this.conversations.set(result.items);
    } catch {
      this.pageError.set('Could not load conversations.');
    }
  }

  private touchConversation(id: string, title: string): void {
    this.conversations.update((list) => {
      const existing = list.find((c) => c.id === id);
      if (!existing) {
        return list;
      }
      const updated = { ...existing, title, updatedAt: new Date().toISOString() };
      return [updated, ...list.filter((c) => c.id !== id)];
    });
  }

  private scrollToBottom(): void {
    requestAnimationFrame(() => {
      const element = this.scroller()?.nativeElement;
      if (element) {
        element.scrollTop = element.scrollHeight;
      }
    });
  }
}
