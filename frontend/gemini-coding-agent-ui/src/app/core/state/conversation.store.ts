import { Injectable, inject, signal } from '@angular/core';
import { ConversationApiService } from '../api/conversation-api.service';
import { ConversationDto } from '../api/models';

/** The conversation list shared by the sidebar and the chat page. */
@Injectable({ providedIn: 'root' })
export class ConversationStore {
  private readonly api = inject(ConversationApiService);

  readonly conversations = signal<ConversationDto[]>([]);
  readonly search = signal('');
  readonly error = signal<string | null>(null);
  /** True while an answer is streaming; the sidebar blocks navigation meanwhile. */
  readonly busy = signal(false);

  async load(): Promise<void> {
    try {
      this.conversations.set((await this.api.list(this.search())).items);
      this.error.set(null);
    } catch {
      this.error.set('Could not load conversations.');
    }
  }

  add(conversation: ConversationDto): void {
    this.conversations.update((list) => [
      conversation,
      ...list.filter((c) => c.id !== conversation.id),
    ]);
  }

  /** Moves a conversation to the top with its latest title. */
  touch(id: string, title: string): void {
    this.conversations.update((list) => {
      const existing = list.find((c) => c.id === id);
      if (!existing) {
        return list;
      }
      return [
        { ...existing, title, updatedAt: new Date().toISOString() },
        ...list.filter((c) => c.id !== id),
      ];
    });
  }

  async rename(id: string, title: string): Promise<void> {
    const updated = await this.api.rename(id, title);
    this.conversations.update((list) => list.map((c) => (c.id === id ? updated : c)));
  }

  async remove(id: string): Promise<void> {
    await this.api.delete(id);
    this.conversations.update((list) => list.filter((c) => c.id !== id));
  }
}
