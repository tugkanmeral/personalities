import { ApiError, errorText, isAbortError, isOutcomeUnknown } from '@shared/client';
import type { PersonaState, PersonaStore } from '../personas/personaStore';
import type { ChatApi, ChatDetail, ChatSummary, Message, Participant, TurnRequest } from './api';
import { type LookResult, searchLostTurn } from './lostTurn';
import { mergeTail, prependOlder, titleFromMessage } from './messages';
import * as text from './text';
import type { Notice, TurnKind } from './text';

export interface ReplyTarget {
  id: string;
  sender: string;
  preview: string;
}

export interface Draft {
  text: string;
  replyTo: ReplyTarget | null;
  /** Who answers in a group. Empty = everyone. */
  responderIds: string[];
}

export interface Turn {
  /** 'checking': the answer got lost, and the first look for it is running. */
  phase: 'sending' | 'checking';
  kind: TurnKind;
  text: string;
  replyTo: ReplyTarget | null;
  /** The message a persona was asked to reply to. */
  targetId?: string;
  responders: Participant[];
  /** Messages in the chat before the turn. */
  countBefore: number;
}

export interface OpenChat {
  id: string;
  status: 'loading' | 'ready' | 'error' | 'missing';
  chat: ChatDetail | null;
  error?: string;
  older: 'idle' | 'loading' | 'error';
}

export interface ChatState {
  list: { status: 'loading' | 'ready' | 'error'; chats: ChatSummary[] };
  open: OpenChat | null;
  drafts: Record<string, Draft>;
  turns: Record<string, Turn>;
  notices: Record<string, Notice>;
  /** Chats the server refused because of a missing persona, with the persona load that can release them. */
  refused: Record<string, number>;
  /** Deleted here. They never come back, whatever a late answer says. */
  deleted: ReadonlySet<string>;
  newChat: { personaIds: string[]; text: string; starting: boolean; error: string | null };
}

export type ChatStore = ReturnType<typeof createChatStore>;

interface Dependencies {
  api: ChatApi;
  personas: PersonaStore;
  wait(ms: number, signal: AbortSignal): Promise<void>;
  /** Tells the user about a chat that is not open. */
  notify(notice: Notice): void;
}

type Answer<T> = { value: T; error?: undefined } | { value?: undefined; error: unknown };

const PAGE_SIZE = 30;
const MAX_LIMIT = 100;

export const EMPTY_DRAFT: Draft = { text: '', replyTo: null, responderIds: [] };
const EMPTY_NEW_CHAT: ChatState['newChat'] = { personaIds: [], text: '', starting: false, error: null };

function toSummary(chat: ChatDetail): ChatSummary {
  const { id, title, isGroupChat, participants, updatedAtUtc, totalMessagesCount } = chat;
  return { id, title, isGroupChat, participants, updatedAtUtc, totalMessagesCount };
}

function without<T>(record: Record<string, T>, id: string): Record<string, T> {
  if (!(id in record)) return record;
  const { [id]: _removed, ...rest } = record;
  return rest;
}

/** Names of the participants that are gone; null if the chat can be used. */
export function unavailableNames(
  chat: ChatSummary,
  personas: PersonaState,
  refused: ChatState['refused']
): string[] | null {
  const visible = new Set(personas.items.map((p) => p.id));
  const missing = personas.status === 'ready' ? chat.participants.filter((p) => !visible.has(p.personaId)) : [];
  return missing.length > 0 || chat.id in refused ? missing.map((p) => p.name) : null;
}

/** Who answers the next message. */
export function respondersOf(chat: ChatSummary, draft: Draft): Participant[] {
  const chosen = chat.participants.filter((p) => draft.responderIds.includes(p.personaId));
  return chosen.length > 0 ? chosen : chat.participants;
}

/** Whether the chat already contains the turn, although its answer has not arrived here. */
export function isStoredIn(chat: ChatDetail, turn: Turn): boolean {
  return chat.messages.some((message, i) => {
    if (chat.messagesStartIndex + i < turn.countBefore) return false;
    if (turn.kind === 'message') return message.role === 'user' && message.content === turn.text;
    return (
      message.role === 'assistant' &&
      message.replyToMessageId === turn.targetId &&
      message.personaId === turn.responders[0].personaId
    );
  });
}

/** Everything the chat pages and the history show. It outlives the pages, because an answer can take minutes. */
export function createChatStore({ api, personas, wait, notify }: Dependencies) {
  let state: ChatState = {
    list: { status: 'loading', chats: [] },
    open: null,
    drafts: {},
    turns: {},
    notices: {},
    refused: {},
    deleted: new Set(),
    newChat: EMPTY_NEW_CHAT,
  };
  const listeners = new Set<() => void>();

  /** Changes on disconnect: answers to earlier requests are then ignored. */
  let connection = 0;
  /** Changes with every load of the open chat: only the answer of the latest one counts. */
  let openSeq = 0;
  let openLoading = false;
  let listLoading = false;
  /** The running load may have read the state before the latest change, so its answer is discarded. */
  let openOutdated = false;
  let listOutdated = false;
  /** The chat that was just created: nothing to load until its first turn has ended. */
  let created: ChatDetail | null = null;
  const searches = new Map<string, AbortController>();

  function update(patch: Partial<ChatState>) {
    state = { ...state, ...patch };
    for (const listener of [...listeners]) listener();
  }

  /** null if nobody may see the answer any more: the session has ended or the store is disconnected. */
  async function answerOf<T>(request: Promise<T>): Promise<Answer<T> | null> {
    const startedIn = connection;
    let answer: Answer<T>;
    try {
      answer = { value: await request };
    } catch (error) {
      if (isAbortError(error)) return null;
      answer = { error };
    }
    return connection === startedIn ? answer : null;
  }

  // ================= HISTORY =================

  async function loadList() {
    if (listLoading) return;
    listLoading = true;
    if (state.list.status === 'error') update({ list: { ...state.list, status: 'loading' } });
    let answer: Answer<ChatSummary[]> | null;
    do {
      listOutdated = false;
      answer = await answerOf(api.listChats());
      if (!answer) return;
    } while (listOutdated && answer.value);
    listLoading = false;

    if (answer.value) {
      update({ list: { status: 'ready', chats: answer.value.filter((c) => !state.deleted.has(c.id)) } });
    } else if (state.list.status !== 'ready') {
      update({ list: { ...state.list, status: 'error' } });
    }
  }

  function listWithout(id: string): ChatState['list'] {
    listOutdated = true;
    return { ...state.list, chats: state.list.chats.filter((c) => c.id !== id) };
  }

  function listWithOnTop(chat: ChatDetail): ChatState['list'] {
    const list = listWithout(chat.id);
    return { ...list, chats: [toSummary(chat), ...list.chats] };
  }

  // ================= OPEN CHAT =================

  function updateOpen(patch: Partial<OpenChat>) {
    if (state.open) update({ open: { ...state.open, ...patch } });
  }

  /** Also used to refresh a chat that is shown already; it then stays visible. */
  async function loadOpen(id: string) {
    const seq = ++openSeq;
    openLoading = true;
    updateOpen({ status: state.open?.chat ? 'ready' : 'loading', older: 'idle' });
    let answer: Answer<ChatDetail> | null;
    do {
      openOutdated = false;
      answer = await answerOf(api.getChat(id, PAGE_SIZE));
      if (!answer || seq !== openSeq) return;
    } while (openOutdated && answer.value);
    openLoading = false;

    if (answer.value) {
      const { value } = answer;
      const shown = state.open?.chat;
      updateOpen({ status: 'ready', chat: shown ? mergeTail(shown, value, value.messages) : value });
    } else if (isNotFound(answer.error)) {
      markMissing(id);
    } else if (!state.open?.chat) {
      updateOpen({ status: 'error', error: errorText(answer.error) });
    }
  }

  /** The open chat after a change that `session` already contains. */
  function openWith(session: ChatDetail, tail: Message[]): OpenChat | null {
    const { open } = state;
    if (open?.id !== session.id) return open;
    if (openLoading) openOutdated = true;
    return open.chat ? { ...open, chat: mergeTail(open.chat, session, tail) } : open;
  }

  function closeChat(id: string) {
    if (state.open?.id !== id) return;
    openSeq++;
    openLoading = false;
    update({ open: null });
  }

  function openChat(id: string) {
    if (state.deleted.has(id)) return;
    personas.refresh();
    if (created?.id === id) {
      openSeq++;
      openLoading = false;
      update({ open: { id, status: 'ready', chat: created, older: 'idle' } });
      return;
    }
    update({ open: { id, status: 'loading', chat: null, older: 'idle' } });
    void loadOpen(id);
  }

  /** After a failure only the button tries again, not scrolling. */
  async function loadOlder({ byButton }: { byButton: boolean }) {
    const { open } = state;
    if (!open?.chat?.hasMoreMessages || open.older === 'loading') return;
    if (open.older === 'error' && !byButton) return;

    const seq = openSeq;
    const cursor = open.chat.messages[0].id;
    updateOpen({ older: 'loading' });
    const answer = await answerOf(api.getOlder(open.id, open.chat.messagesStartIndex, cursor, PAGE_SIZE));
    const shown = state.open?.chat;
    if (!answer || seq !== openSeq || !shown) return;

    if (shown.messages[0]?.id !== cursor) updateOpen({ older: 'idle' });
    else if (answer.value) updateOpen({ older: 'idle', chat: prependOlder(shown, answer.value) });
    else if (isNotFound(answer.error)) markMissing(open.id);
    else updateOpen({ older: 'error' });
  }

  function isNotFound(error: unknown): boolean {
    return error instanceof ApiError && error.status === 404;
  }

  /** Everything about a chat that no longer exists, except its draft. */
  function withoutChat(id: string): Partial<ChatState> {
    endSearch(id);
    if (created?.id === id) created = null;
    const isOpen = state.open?.id === id;
    if (isOpen) {
      openSeq++;
      openLoading = false;
    }
    return {
      list: listWithout(id),
      open: isOpen ? { id, status: 'missing', chat: null, older: 'idle' } : state.open,
      turns: without(state.turns, id),
      notices: without(state.notices, id),
      refused: without(state.refused, id),
    };
  }

  /** Deleted in another tab. The "not found" page shows the draft. */
  function markMissing(id: string) {
    update(withoutChat(id));
  }

  // ================= DRAFTS AND NOTICES =================

  const draftOf = (id: string) => state.drafts[id] ?? EMPTY_DRAFT;

  function draftsWith(id: string, patch: Partial<Draft>): ChatState['drafts'] {
    return { ...state.drafts, [id]: { ...draftOf(id), ...patch } };
  }

  /** The message was not stored, so its text goes back to the chat it was written in. */
  function draftsRestored(id: string, turn: Turn): ChatState['drafts'] {
    return turn.kind === 'message' ? draftsWith(id, { text: turn.text, replyTo: turn.replyTo }) : state.drafts;
  }

  function noticesWith(id: string, notice: Notice): ChatState['notices'] {
    return { ...state.notices, [id]: notice };
  }

  /** A notice waits in its chat; if another page is open, the user hears about it there. */
  function notifyIfElsewhere(chat: ChatSummary, notice: Notice) {
    if (state.open?.id !== chat.id) notify({ ...notice, text: `“${chat.title}”: ${notice.text}` });
  }

  // ================= TURNS =================

  /** Turns only start in a chat that is shown or was just created. */
  function chatOf(id: string): ChatDetail | null {
    if (state.open?.id === id && state.open.chat) return state.open.chat;
    return created?.id === id ? created : null;
  }

  function canStartTurn(chat: ChatDetail | null): chat is ChatDetail {
    return !!chat && !state.turns[chat.id] && !unavailableNames(chat, personas.getSnapshot(), state.refused);
  }

  async function sendMessage(id: string) {
    const chat = chatOf(id);
    const draft = draftOf(id);
    const content = draft.text.trim();
    if (!content || !canStartTurn(chat)) return;

    const responders = respondersOf(chat, draft);
    await runTurn(
      chat,
      {
        phase: 'sending',
        kind: 'message',
        text: content,
        replyTo: draft.replyTo,
        responders,
        countBefore: chat.totalMessagesCount,
      },
      {
        content,
        replyToMessageId: draft.replyTo?.id,
        targetPersonaIds:
          responders.length < chat.participants.length ? responders.map((p) => p.personaId) : undefined,
      }
    );
  }

  async function haveReply(id: string, messageId: string, personaId: string) {
    const chat = chatOf(id);
    if (!canStartTurn(chat)) return;
    await runTurn(
      chat,
      {
        phase: 'sending',
        kind: 'reply',
        text: '',
        replyTo: null,
        targetId: messageId,
        responders: chat.participants.filter((p) => p.personaId === personaId),
        countBefore: chat.totalMessagesCount,
      },
      { content: '', replyToMessageId: messageId, targetPersonaIds: [personaId] }
    );
  }

  async function runTurn(chat: ChatDetail, turn: Turn, body: TurnRequest) {
    const { id } = chat;
    endSearch(id);
    update({
      turns: { ...state.turns, [id]: turn },
      notices: without(state.notices, id),
      drafts: turn.kind === 'message' ? draftsWith(id, { text: '', replyTo: null }) : state.drafts,
    });

    const answer = await answerOf(api.sendTurn(id, body));
    if (!answer || state.deleted.has(id)) return;
    if (created?.id === id) created = null;

    if (!answer.value) {
      failTurn(chat, turn, answer.error);
      return;
    }
    const { session, newMessages, errors = [] } = answer.value;
    const failed = errors.map((e) => e.personaName);
    const nothingStored = newMessages.length === 0;
    const notice =
      failed.length === 0
        ? null
        : nothingStored
          ? text.totalFailure(turn.kind, failed)
          : text.partialFailure(failed);
    update({
      list: listWithOnTop(session),
      open: openWith(session, newMessages),
      turns: without(state.turns, id),
      drafts: nothingStored ? draftsRestored(id, turn) : state.drafts,
      notices: notice ? noticesWith(id, notice) : state.notices,
    });
    if (notice) notifyIfElsewhere(session, notice);
  }

  function failTurn(chat: ChatDetail, turn: Turn, error: unknown) {
    const { id } = chat;
    if (isOutcomeUnknown(error)) {
      trackLostTurn(chat, turn);
      return;
    }
    update({ turns: without(state.turns, id), drafts: draftsRestored(id, turn) });

    const code = error instanceof ApiError ? error.code : undefined;
    if (code === 'session_not_found') {
      markMissing(id);
      notifyIfElsewhere(chat, text.CHAT_GONE);
    } else if (code === 'persona_unavailable') {
      update({ refused: { ...state.refused, [id]: personas.reload() } });
      notifyIfElsewhere(
        chat,
        text.unavailable(chat, unavailableNames(chat, personas.getSnapshot(), state.refused) ?? [])
      );
    } else {
      const isConflict = code === 'session_conflict';
      const notice = isConflict ? text.conflict(turn.kind) : text.notSent(turn.kind, errorText(error));
      update({ notices: noticesWith(id, notice) });
      notifyIfElsewhere(chat, notice);
      if (isConflict && state.open?.id === id) void loadOpen(id);
    }
  }

  // ================= LOST ANSWERS =================

  function endSearch(id: string) {
    searches.get(id)?.abort();
    searches.delete(id);
  }

  function trackLostTurn(chat: ChatDetail, turn: Turn) {
    const { id } = chat;
    const search = new AbortController();
    searches.set(id, search);
    const say = (notice: Notice) => {
      update({ notices: noticesWith(id, notice) });
      notifyIfElsewhere(chat, notice);
    };

    update({
      turns: { ...state.turns, [id]: { ...turn, phase: 'checking' } },
      drafts: draftsRestored(id, turn),
    });
    say(text.lostTurn.checking(turn.kind));

    let isFirstLook = true;
    const onLook = (result: LookResult) => {
      if (isFirstLook) update({ turns: without(state.turns, id) });
      if (result.kind === 'found') {
        const draft = draftOf(id);
        const isUnchanged = draft.text.trim() === turn.text && draft.replyTo?.id === turn.replyTo?.id;
        update({
          list: listWithOnTop(result.chat),
          open: openWith(result.chat, result.chat.messages),
          drafts:
            turn.kind === 'message' && isUnchanged ? draftsWith(id, { text: '', replyTo: null }) : state.drafts,
        });
        say(text.lostTurn.found(turn.kind));
      } else if (result.kind === 'gone') {
        markMissing(id);
        notifyIfElsewhere(chat, text.CHAT_GONE);
      } else if (isFirstLook) {
        say(text.lostTurn[result.kind](turn.kind));
      }
      isFirstLook = false;
    };

    void searchLostTurn(
      {
        chatId: id,
        limit: Math.min(MAX_LIMIT, PAGE_SIZE + chat.participants.length + 1),
        isStoredIn: (loaded) => isStoredIn(loaded, turn),
      },
      { api, wait, signal: search.signal, onLook }
    );
  }

  // ================= NEW CHAT AND DELETING =================

  /** Returns the id of the new chat. Its first message is sent in any case, also if the page is gone. */
  async function startChat(): Promise<string | null> {
    const { personaIds, text: message, starting } = state.newChat;
    if (starting || !message.trim()) return null;
    const fail = (error: string) => update({ newChat: { ...state.newChat, starting: false, error } });
    if (personaIds.length === 0) {
      fail(text.CHOOSE_PERSONA);
      return null;
    }

    update({ newChat: { ...state.newChat, starting: true, error: null } });
    const answer = await answerOf(api.createChat(personaIds, titleFromMessage(message)));
    if (!answer) return null;

    if (answer.value) {
      created = answer.value;
      update({
        list: listWithOnTop(created),
        drafts: draftsWith(created.id, { text: message }),
        newChat: EMPTY_NEW_CHAT,
      });
      void sendMessage(answer.value.id);
      return answer.value.id;
    }
    if (answer.error instanceof ApiError && answer.error.code === 'persona_not_found') {
      fail(text.PERSONA_GONE);
      personas.reload();
    } else if (isOutcomeUnknown(answer.error)) {
      fail(text.START_UNKNOWN);
      listOutdated = true;
      void loadList();
    } else {
      fail(`Could not start the chat. ${errorText(answer.error)}`);
    }
    return null;
  }

  /** Throws if the server refuses. */
  async function deleteChat(id: string): Promise<void> {
    const answer = await answerOf(api.deleteChat(id));
    if (!answer) return;
    const isGone = answer.error instanceof ApiError && answer.error.code === 'session_not_found';
    if (answer.error && !isGone) throw answer.error;

    update({
      ...withoutChat(id),
      drafts: without(state.drafts, id),
      deleted: new Set(state.deleted).add(id),
    });
  }

  // ================= PERSONAS =================

  function onPersonasChanged() {
    const { status, items, loadNo } = personas.getSnapshot();
    if (status !== 'ready') return;
    const visible = new Set(items.map((p) => p.id));

    const { newChat, refused } = state;
    const personaIds = newChat.personaIds.filter((id) => visible.has(id));
    if (!newChat.starting && personaIds.length < newChat.personaIds.length) {
      update({ newChat: { ...newChat, personaIds } });
    }

    const stillRefused = Object.entries(refused).filter(([id, neededLoad]) => {
      const chat = chatOf(id) ?? state.list.chats.find((c) => c.id === id);
      return loadNo < neededLoad || !chat || chat.participants.some((p) => !visible.has(p.personaId));
    });
    if (stillRefused.length < Object.keys(refused).length) update({ refused: Object.fromEntries(stillRefused) });
  }

  return {
    getSnapshot: () => state,
    subscribe(listener: () => void) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    /** The returned function stops timers and makes all later answers count for nothing. */
    connect() {
      const unsubscribe = personas.subscribe(onPersonasChanged);
      onPersonasChanged();
      return () => {
        unsubscribe();
        connection++;
        openLoading = false;
        listLoading = false;
        for (const id of [...searches.keys()]) endSearch(id);
      };
    },
    loadList,
    openChat,
    closeChat,
    loadOlder,
    sendMessage,
    haveReply,
    startChat,
    deleteChat,
    editDraft: (id: string, patch: Partial<Draft>) => update({ drafts: draftsWith(id, patch) }),
    editNewChat: (patch: Partial<Pick<ChatState['newChat'], 'personaIds' | 'text'>>) =>
      update({ newChat: { ...state.newChat, ...patch, error: patch.personaIds ? null : state.newChat.error } }),
    dismissNotice: (id: string) => update({ notices: without(state.notices, id) }),
    /** Looks whether the missing personas of a read-only chat are back. */
    checkAgain(id: string) {
      personas.reload();
      // Without the persona list only the next message can tell.
      if (personas.getSnapshot().status === 'forbidden') update({ refused: without(state.refused, id) });
    },
  };
}
