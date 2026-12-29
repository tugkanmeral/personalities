import { vi } from 'vitest';
import { createPersonaStore } from '../personas/personaStore';
import { manual, persona } from '../testing';
import type { ChatApi, ChatDetail, Message, TurnAnswer } from './api';
import { createChatStore } from './chatStore';

export const userMessage = (id: string, content = id): Message => ({ id, role: 'user', content });
export const answerOf = (id: string, personaId = 'ethan', replyToMessageId?: string): Message => ({
  id,
  role: 'assistant',
  personaId,
  personaName: persona(personaId).name,
  content: id,
  replyToMessageId,
});

/** `count` messages with the ids m0, m1, …; only the last `shown` of them are loaded. */
export function chat(id: string, personaIds: string[], count = 0, shown = count): ChatDetail {
  const messages = Array.from({ length: count }, (_, i) => (i % 2 ? answerOf(`m${i}`) : userMessage(`m${i}`)));
  return {
    id,
    title: `Title ${id}`,
    isGroupChat: personaIds.length > 1,
    participants: personaIds.map((personaId) => ({
      personaId,
      name: persona(personaId).name,
      avatarEmoji: '🙂',
      summaryTagline: '',
    })),
    updatedAtUtc: '2026-01-01T00:00:00Z',
    totalMessagesCount: count,
    messages: messages.slice(count - shown),
    messagesStartIndex: count - shown,
    hasMoreMessages: shown < count,
  };
}

/** The server's answer to a turn that added `newMessages` to `before`. */
export function turnAnswer(before: ChatDetail, newMessages: Message[], failed: string[] = []): TurnAnswer {
  const all = [...before.messages, ...newMessages];
  const total = before.totalMessagesCount + newMessages.length;
  const latest = all.slice(-10);
  return {
    session: {
      ...before,
      messages: latest,
      totalMessagesCount: total,
      messagesStartIndex: total - latest.length,
      hasMoreMessages: total > latest.length,
    },
    newMessages,
    errors: failed.map((personaId) => ({ personaId, personaName: persona(personaId).name })),
  };
}

export function setup({ personas = ['ethan', 'lily'], canRead = true } = {}) {
  const api = {
    listChats: manual(),
    getChat: manual(),
    getOlder: manual(),
    createChat: manual(),
    sendTurn: manual(),
    deleteChat: manual(),
  } satisfies Record<keyof ChatApi, unknown>;
  const listPersonas = manual();
  const waits = manual();
  const notify = vi.fn();

  const personaStore = createPersonaStore({ api: { list: listPersonas.fn }, canRead: () => canRead });
  const store = createChatStore({
    api: {
      listChats: api.listChats.fn,
      getChat: api.getChat.fn,
      getOlder: api.getOlder.fn,
      createChat: api.createChat.fn,
      sendTurn: api.sendTurn.fn,
      deleteChat: api.deleteChat.fn,
    },
    personas: personaStore,
    wait: waits.fn,
    notify,
  });
  const disconnect = store.connect();

  return {
    store,
    api,
    waits,
    notify,
    listPersonas,
    personaStore,
    disconnect,
    get state() {
      return store.getSnapshot();
    },
    get shownIds() {
      return store.getSnapshot().open?.chat?.messages.map((m) => m.id);
    },
    /** Loads the persona list and opens a chat. */
    async open(detail: ChatDetail) {
      store.openChat(detail.id);
      if (canRead && personaStore.getSnapshot().status !== 'ready') {
        await listPersonas.calls.at(-1)!.resolve(personas.map((id) => persona(id)));
      }
      await api.getChat.calls.at(-1)!.resolve(detail);
    },
    /** Writes and sends; answers nothing. */
    send(chatId: string, text: string) {
      store.editDraft(chatId, { text });
      void store.sendMessage(chatId);
    },
  };
}
