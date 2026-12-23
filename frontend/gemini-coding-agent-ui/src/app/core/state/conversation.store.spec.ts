import { TestBed } from '@angular/core/testing';
import { ConversationApiService } from '../api/conversation-api.service';
import { ConversationDto } from '../api/models';
import { ConversationStore } from './conversation.store';

function conversation(id: string, title: string): ConversationDto {
  return {
    id,
    title,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
  } as ConversationDto;
}

describe('ConversationStore', () => {
  let store: ConversationStore;
  const api = {
    list: vi.fn(),
    rename: vi.fn(),
    delete: vi.fn(),
  };

  beforeEach(() => {
    vi.resetAllMocks();
    TestBed.configureTestingModule({
      providers: [{ provide: ConversationApiService, useValue: api }],
    });
    store = TestBed.inject(ConversationStore);
  });

  it('loads with the current search text', async () => {
    api.list.mockResolvedValue({ items: [conversation('a', 'A')] });
    store.search.set('abc');
    await store.load();
    expect(api.list).toHaveBeenCalledWith('abc');
    expect(store.conversations().map((c) => c.id)).toEqual(['a']);
  });

  it('shows an error when loading fails', async () => {
    api.list.mockRejectedValue(new Error('down'));
    await store.load();
    expect(store.error()).toBe('Could not load conversations.');
  });

  it('moves a touched conversation to the top with its new title', () => {
    store.conversations.set([conversation('a', 'A'), conversation('b', 'B')]);
    store.touch('b', 'Better title');
    expect(store.conversations().map((c) => `${c.id}:${c.title}`)).toEqual([
      'b:Better title',
      'a:A',
    ]);
  });

  it('adds without duplicates and removes', async () => {
    store.conversations.set([conversation('a', 'A')]);
    store.add(conversation('a', 'A2'));
    expect(store.conversations()).toHaveLength(1);

    api.delete.mockResolvedValue(undefined);
    await store.remove('a');
    expect(store.conversations()).toEqual([]);
  });
});
