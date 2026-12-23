import {
  ChangeDetectionStrategy,
  Component,
  computed,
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
import { Router } from '@angular/router';
import { ATTACHMENT_ACCEPT, AttachmentApiService } from '../../core/api/attachment-api.service';
import { ConversationApiService } from '../../core/api/conversation-api.service';
import { KnowledgeApiService } from '../../core/api/knowledge-api.service';
import {
  AttachmentDto,
  ConversationHitDto,
  MessageRole,
  MessageStatus,
  errorMessage,
} from '../../core/api/models';
import { ConversationStore } from '../../core/state/conversation.store';
import { ChatRequestError, ChatStreamService, Usage } from '../../core/chat/chat-stream.service';
import { MarkdownComponent } from '../../shared/markdown/markdown.component';

interface ChatMessage {
  id: string;
  role: MessageRole;
  content: string;
  status: MessageStatus | 'streaming';
  error?: string;
  usage?: Usage;
  attachments?: AttachmentDto[];
}

/** A file in the composer: uploading, uploaded, or failed. */
interface PendingFile {
  key: string;
  name: string;
  attachment?: AttachmentDto;
  error?: string;
}

const MAX_FILES = 5;
const MAX_CONTEXT = 3;

/** An earlier conversation added as background to the messages of this one (Phase 6). */
export interface ContextConversation {
  id: string;
  title: string;
}

@Component({
  selector: 'app-chat-page',
  imports: [FormsModule, MarkdownComponent],
  templateUrl: './chat-page.component.html',
  styleUrl: './chat-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChatPageComponent implements OnDestroy {
  private readonly api = inject(ConversationApiService);
  private readonly stream = inject(ChatStreamService);
  private readonly router = inject(Router);
  private readonly attachmentsApi = inject(AttachmentApiService);
  private readonly store = inject(ConversationStore);
  private readonly knowledge = inject(KnowledgeApiService);
  protected readonly accept = ATTACHMENT_ACCEPT;
  protected readonly maxContext = MAX_CONTEXT;

  /** Past conversations used as context; they stay until removed or the conversation changes. */
  protected readonly context = signal<ContextConversation[]>([]);
  protected readonly contextPickerOpen = signal(false);
  protected readonly contextResults = signal<ConversationHitDto[] | null>(null);
  protected readonly contextError = signal<string | null>(null);
  protected contextQuery = '';
  /** Deep mode uses the stronger (paid) model for the next messages (Phase 7). */
  protected readonly deep = signal(false);

  /** Conversation ID from the route (/chat/:id), bound by withComponentInputBinding. */
  readonly id = input<string | undefined>();

  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly loadingMessages = signal(false);
  protected readonly sending = signal(false);
  protected readonly pageError = signal<string | null>(null);
  protected readonly files = signal<PendingFile[]>([]);
  protected readonly uploading = computed(() =>
    this.files().some((f) => !f.attachment && !f.error),
  );
  protected draft = '';

  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private abort: AbortController | null = null;
  /** Set while a new conversation is created by sending, so the route change does not reload it. */
  private skipLoadFor: string | null = null;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.openConversation(id));
    });
  }

  ngOnDestroy(): void {
    this.abort?.abort();
    this.store.busy.set(false);
  }

  protected async addFiles(input: HTMLInputElement): Promise<void> {
    const picked = Array.from(input.files ?? []);
    input.value = '';
    const room = MAX_FILES - this.files().length;
    if (picked.length > room) {
      this.pageError.set(`You can attach at most ${MAX_FILES} files to one message.`);
    }
    await Promise.all(picked.slice(0, Math.max(room, 0)).map((file) => this.upload(file)));
  }

  protected async removeFile(file: PendingFile): Promise<void> {
    this.files.update((list) => list.filter((f) => f.key !== file.key));
    if (file.attachment) {
      await this.attachmentsApi.remove(file.attachment.id).catch(() => undefined);
    }
  }

  private async upload(file: File): Promise<void> {
    const key = crypto.randomUUID();
    this.files.update((list) => [...list, { key, name: file.name }]);
    const set = (change: Partial<PendingFile>) =>
      this.files.update((list) => list.map((f) => (f.key === key ? { ...f, ...change } : f)));
    try {
      set({ attachment: await this.attachmentsApi.upload(file) });
    } catch (e) {
      set({ error: errorMessage(e, 'Upload failed.') });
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
    if (!content || this.sending() || this.uploading()) {
      return;
    }

    const attachments = this.files()
      .map((f) => f.attachment)
      .filter((a): a is AttachmentDto => !!a);
    this.sending.set(true);
    this.store.busy.set(true);
    this.pageError.set(null);
    let conversationId = this.id();

    try {
      if (!conversationId) {
        const created = await this.api.create();
        conversationId = created.id;
        this.store.add(created);
        this.skipLoadFor = created.id;
        this.messages.set([]);
        await this.router.navigate(['/chat', created.id]);
      }

      this.draft = '';
      this.files.set([]);
      const assistantTempId = crypto.randomUUID();
      this.messages.update((list) => [
        ...list,
        { id: crypto.randomUUID(), role: 'user', content, status: 'completed', attachments },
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
              this.store.touch(start.conversationId, start.conversationTitle);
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
          attachments.map((a) => a.id),
          this.context().map((c) => c.id),
          this.deep() ? 'deep' : 'default',
        );
        patch((m) => (m.status === 'streaming' ? { ...m, status: 'interrupted' } : m));
      } catch (e) {
        if (e instanceof DOMException && e.name === 'AbortError') {
          patch((m) => ({ ...m, status: 'interrupted' }));
        } else {
          const message =
            e instanceof ChatRequestError ? e.message : 'The connection to the server was lost.';
          patch((m) => ({ ...m, status: 'failed', error: message }));
        }
      }
    } catch {
      this.pageError.set('Could not create the conversation. Is the API running?');
    } finally {
      this.abort = null;
      this.sending.set(false);
      this.store.busy.set(false);
    }
  }

  protected icon(kind: AttachmentDto['kind']): string {
    return kind === 'image' ? '🖼' : kind === 'pdf' ? '📕' : '📄';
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

  protected toggleContextPicker(): void {
    this.contextPickerOpen.update((open) => !open);
    this.contextResults.set(null);
    this.contextError.set(null);
  }

  protected async searchContext(): Promise<void> {
    const query = this.contextQuery.trim();
    if (!query) {
      return;
    }
    this.contextError.set(null);
    try {
      const result = await this.knowledge.search(query, 'conversations', undefined, 8);
      this.contextResults.set(result.conversations.filter((c) => c.conversationId !== this.id()));
    } catch (e) {
      this.contextError.set(errorMessage(e, 'Search failed.'));
    }
  }

  protected addContext(hit: ConversationHitDto): void {
    if (
      this.context().length >= MAX_CONTEXT ||
      this.context().some((c) => c.id === hit.conversationId)
    ) {
      return;
    }
    this.context.update((list) => [...list, { id: hit.conversationId, title: hit.title }]);
    this.contextPickerOpen.set(false);
  }

  protected removeContext(id: string): void {
    this.context.update((list) => list.filter((c) => c.id !== id));
  }

  private async openConversation(id: string | undefined): Promise<void> {
    this.pageError.set(null);
    if (this.skipLoadFor !== id) {
      this.context.set([]);
    }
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
      this.messages.set(
        messages.map((m) => ({
          ...m,
          error: m.status === 'failed' ? 'The answer failed.' : undefined,
        })),
      );
      this.scrollToBottom();
    } catch {
      this.messages.set([]);
      this.pageError.set('This conversation could not be loaded.');
    } finally {
      this.loadingMessages.set(false);
    }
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
