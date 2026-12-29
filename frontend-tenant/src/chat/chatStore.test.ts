import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import { isStoredIn } from './chatStore';
import { persona, settle } from '../testing';
import { answerOf, chat, setup, turnAnswer, userMessage } from './testing';

const NETWORK_ERROR = new TypeError('Failed to fetch');
const ABORTED = new DOMException('Session ended', 'AbortError');
const NOT_FOUND = new ApiError(404, 'Chat session not found.', 'session_not_found');
const UNAVAILABLE = new ApiError(409, 'A persona is gone.', 'persona_unavailable');

const solo = chat('a', ['ethan'], 4);
const group = chat('g', ['ethan', 'lily'], 4);
const answered = (before = solo, text = 'Hi') =>
  turnAnswer(before, [userMessage('q', text), answerOf('r', 'ethan', 'q')]);
const chatIds = (s: ReturnType<typeof setup>) => s.state.list.chats.map((c) => c.id);

describe('opening a chat', () => {
  it('ends in the last one, whatever answers first', async () => {
    const s = setup();
    s.store.openChat('a');
    s.store.closeChat('a');
    s.store.openChat('b');
    await s.api.getChat.calls[1].resolve(chat('b', ['ethan'], 2));
    await s.api.getChat.calls[0].resolve(solo);
    expect(s.state.open).toMatchObject({ id: 'b', status: 'ready', chat: { id: 'b' } });
  });

  it('can be closed and opened again while loading', async () => {
    const s = setup();
    s.store.openChat('a');
    s.store.closeChat('a');
    s.store.openChat('a');
    await s.api.getChat.calls[0].resolve(chat('a', ['ethan'], 2));
    expect(s.state.open?.status).toBe('loading');
    await s.api.getChat.calls[1].resolve(solo);
    expect(s.shownIds).toHaveLength(4);
  });

  it('shows a missing chat and removes it from the list', async () => {
    const s = setup();
    void s.store.loadList();
    await s.api.listChats.calls[0].resolve([solo, group]);
    s.store.openChat('a');
    await s.api.getChat.calls[0].reject(NOT_FOUND);
    expect(s.state.open?.status).toBe('missing');
    expect(chatIds(s)).toEqual(['g']);
  });

  it('can be tried again after an error', async () => {
    const s = setup();
    s.store.openChat('a');
    await s.api.getChat.calls[0].reject(new ApiError(500, 'Server text'));
    expect(s.state.open).toMatchObject({ status: 'error', error: 'Server text' });
    s.store.openChat('a');
    expect(s.state.open?.status).toBe('loading');
    await s.api.getChat.calls[1].resolve(solo);
    expect(s.state.open?.status).toBe('ready');
  });
});

describe('changes during a load', () => {
  it.each(['first', 'last'])('keeps the new answer if the older load answers %s', async (order) => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    s.store.closeChat('a');
    s.store.openChat('a');
    if (order === 'first') {
      await s.api.getChat.calls[1].resolve(solo);
      await s.api.sendTurn.calls[0].resolve(answered());
      expect(s.shownIds?.slice(-2)).toEqual(['q', 'r']);
    } else {
      await s.api.sendTurn.calls[0].resolve(answered());
      await s.api.getChat.calls[1].resolve(solo);
      expect(s.state.open?.status).toBe('loading');
      await s.api.getChat.calls[2].resolve(answered().session);
      expect(s.shownIds?.slice(-2)).toEqual(['q', 'r']);
    }
    expect(s.state.turns).toEqual({});
  });

  it('loads the list again if a chat was created, moved or deleted meanwhile', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    void s.store.deleteChat('g');
    s.store.editNewChat({ personaIds: ['ethan'], text: 'New' });
    void s.store.startChat();

    const changes = [
      () => s.api.createChat.calls[0].resolve(chat('n', ['ethan'])),
      () => s.api.sendTurn.calls[0].resolve(answered()),
      () => s.api.deleteChat.calls[0].resolve(undefined),
    ];
    void s.store.loadList();
    for (const [i, change] of changes.entries()) {
      await change();
      await s.api.listChats.calls[i].resolve([group, solo]);
      expect(s.state.list.status).toBe('loading');
    }
    await s.api.listChats.calls[3].resolve([solo, chat('n', ['ethan'])]);
    expect(s.state.list.status).toBe('ready');
    expect(chatIds(s)).toEqual(['a', 'n']);
  });

  it('reports only a failed first load of the list', async () => {
    const s = setup();
    void s.store.loadList();
    await s.api.listChats.calls[0].reject(NETWORK_ERROR);
    expect(s.state.list.status).toBe('error');
    void s.store.loadList();
    await s.api.listChats.calls[1].resolve([solo]);
    void s.store.loadList();
    await s.api.listChats.calls[2].reject(NETWORK_ERROR);
    expect(s.state.list).toMatchObject({ status: 'ready', chats: [{ id: 'a' }] });
  });
});

describe('older messages', () => {
  const long = chat('a', ['ethan'], 70, 30);
  const page = { messages: chat('a', ['ethan'], 40, 30).messages, startIndex: 10, hasMore: true, totalCount: 70 };

  it('requests one page at a time', async () => {
    const s = setup();
    await s.open(long);
    void s.store.loadOlder({ byButton: false });
    void s.store.loadOlder({ byButton: true });
    expect(s.api.getOlder.calls.map((c) => c.args)).toEqual([['a', 40, 'm40', 30]]);
    await s.api.getOlder.calls[0].resolve(page);
    expect(s.shownIds).toHaveLength(60);
    expect(s.shownIds?.[0]).toBe('m10');
  });

  it('ignores a page for a chat that was left or loaded again', async () => {
    const s = setup();
    await s.open(long);
    void s.store.loadOlder({ byButton: false });
    s.store.closeChat('a');
    s.store.openChat('a');
    await s.api.getOlder.calls[0].resolve(page);
    await s.api.getChat.calls[1].resolve(long);
    expect(s.state.open?.older).toBe('idle');
    expect(s.shownIds).toHaveLength(30);
  });

  it('keeps both a page and a turn that arrive together', async () => {
    const s = setup();
    await s.open(long);
    s.send('a', 'Hi');
    void s.store.loadOlder({ byButton: false });
    await s.api.sendTurn.calls[0].resolve(answered(long));
    await s.api.getOlder.calls[0].resolve(page);
    const expected = Array.from({ length: 60 }, (_, i) => `m${i + 10}`);
    expect(s.shownIds).toEqual([...expected, 'q', 'r']);
    expect(s.state.open?.chat?.totalMessagesCount).toBe(72);
  });

  it('tries again only by button after a failure', async () => {
    const s = setup();
    await s.open(long);
    void s.store.loadOlder({ byButton: false });
    await s.api.getOlder.calls[0].reject(NETWORK_ERROR);
    expect(s.state.open?.older).toBe('error');
    void s.store.loadOlder({ byButton: false });
    expect(s.api.getOlder.calls).toHaveLength(1);
    void s.store.loadOlder({ byButton: true });
    expect(s.api.getOlder.calls).toHaveLength(2);
    await s.api.getOlder.calls[1].reject(NOT_FOUND);
    expect(s.state.open?.status).toBe('missing');
  });
});

describe('turns', () => {
  const target = { id: 'm1', sender: 'Ethan', preview: 'm1' };

  it('shows the pending message, then the answer, and moves the chat to the top', async () => {
    const s = setup();
    void s.store.loadList();
    await s.api.listChats.calls[0].resolve([group, solo]);
    await s.open(solo);
    s.send('a', '  Hi  ');
    expect(s.state.turns.a).toMatchObject({ phase: 'sending', text: 'Hi', responders: [{ name: 'Ethan' }] });
    expect(s.state.drafts.a.text).toBe('');
    expect(s.api.sendTurn.calls[0].args).toEqual(['a', { content: 'Hi' }]);
    await s.api.sendTurn.calls[0].resolve(answered());
    expect(s.state.turns).toEqual({});
    expect(s.shownIds).toEqual(['m0', 'm1', 'm2', 'm3', 'q', 'r']);
    expect(chatIds(s)).toEqual(['a', 'g']);
    expect(s.notify).not.toHaveBeenCalled();
  });

  it('ignores blank text and a second message while one is running', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', '  \n ');
    expect(s.api.sendTurn.calls).toHaveLength(0);
    s.send('a', 'one');
    s.send('a', 'two');
    void s.store.haveReply('a', 'm1', 'ethan');
    expect(s.api.sendTurn.calls).toHaveLength(1);
  });

  it('asks the chosen personas and keeps the choice', async () => {
    const s = setup();
    await s.open(group);
    s.store.editDraft('g', { responderIds: ['lily'], replyTo: target });
    s.send('g', 'Hi');
    expect(s.api.sendTurn.calls[0].args[1]).toEqual({
      content: 'Hi',
      replyToMessageId: 'm1',
      targetPersonaIds: ['lily'],
    });
    await s.api.sendTurn.calls[0].resolve(answered(group));
    expect(s.state.drafts.g).toEqual({ text: '', replyTo: null, responderIds: ['lily'] });
    s.store.editDraft('g', { responderIds: ['lily', 'ethan'] });
    s.send('g', 'Hi');
    expect(s.api.sendTurn.calls[1].args[1]).toEqual({ content: 'Hi' });
  });

  it('names who could not answer', async () => {
    const s = setup();
    await s.open(group);
    s.send('g', 'Hi');
    await s.api.sendTurn.calls[0].resolve({ ...answered(group), errors: turnAnswer(group, [], ['lily']).errors });
    expect(s.shownIds?.at(-1)).toBe('r');
    expect(s.state.notices.g).toMatchObject({ tone: 'warning', text: expect.stringContaining('Lily could not') });
    expect(s.state.drafts.g.text).toBe('');
  });

  it('gives the text back if nobody answered', async () => {
    const s = setup();
    await s.open(solo);
    s.store.editDraft('a', { replyTo: target });
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].resolve(turnAnswer(solo, [], ['ethan']));
    expect(s.shownIds).toHaveLength(4);
    expect(s.state.drafts.a).toMatchObject({ text: 'Hi', replyTo: target });
    expect(s.state.notices.a).toMatchObject({ tone: 'danger', text: expect.stringContaining('not saved') });
  });

  it('has a persona reply without touching the draft', async () => {
    const s = setup();
    await s.open(group);
    s.store.editDraft('g', { text: 'unfinished' });
    void s.store.haveReply('g', 'm1', 'lily');
    expect(s.state.turns.g).toMatchObject({ kind: 'reply', responders: [{ name: 'Lily' }] });
    expect(s.api.sendTurn.calls[0].args[1]).toEqual({
      content: '',
      replyToMessageId: 'm1',
      targetPersonaIds: ['lily'],
    });
    await s.api.sendTurn.calls[0].resolve(turnAnswer(group, [], ['lily']));
    expect(s.state.notices.g.text).toBe('Lily could not answer. Please try again.');
    expect(s.state.drafts.g.text).toBe('unfinished');
  });

  it('runs in two chats at once and never changes the open one for another', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    s.store.closeChat('a');
    await s.open(group);
    s.send('g', 'Hello');
    expect(Object.keys(s.state.turns)).toEqual(['a', 'g']);
    const shown = s.state.open;
    await s.api.sendTurn.calls[0].resolve(turnAnswer(solo, [], ['ethan']));
    expect(s.state.open).toBe(shown);
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.notices.a).toBeDefined();
    expect(s.notify).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ text: expect.stringMatching(/^“Title a”: Ethan could not answer/) })
    );
    await s.api.sendTurn.calls[1].resolve(answered(group));
    expect(s.shownIds?.at(-1)).toBe('r');
  });
});

describe('isStoredIn', () => {
  it('recognises a turn that is loaded before its answer arrives', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'm2');
    const turn = s.state.turns.a;
    s.store.closeChat('a');
    s.store.openChat('a');
    // The same text was sent before, so only its place tells whether it is this turn.
    await s.api.getChat.calls[1].resolve(solo);
    expect(isStoredIn(s.state.open!.chat!, turn)).toBe(false);
    s.store.openChat('a');
    await s.api.getChat.calls[2].resolve(answered(solo, 'm2').session);
    expect(isStoredIn(s.state.open!.chat!, turn)).toBe(true);
    await s.api.sendTurn.calls[0].resolve(answered(solo, 'm2'));
    expect(s.shownIds).toEqual(['m0', 'm1', 'm2', 'm3', 'q', 'r']);
    expect(s.state.turns).toEqual({});
  });

  it('recognises a reply by its persona and target', async () => {
    const s = setup();
    await s.open(group);
    void s.store.haveReply('g', 'm1', 'lily');
    const turn = s.state.turns.g;
    const loaded = (message: ReturnType<typeof answerOf>) => turnAnswer(group, [message]).session;
    expect(isStoredIn(loaded(answerOf('r', 'lily', 'm1')), turn)).toBe(true);
    expect(isStoredIn(loaded(answerOf('r', 'ethan', 'm1')), turn)).toBe(false);
    expect(isStoredIn(loaded(answerOf('r', 'lily', 'm3')), turn)).toBe(false);
  });
});

describe('refused turns', () => {
  async function refusedWith(error: unknown) {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].reject(error);
    return s;
  }

  it.each([
    ['400', new ApiError(400, 'Server text.')],
    ['403', new ApiError(403, 'Server text.', 'forbidden')],
    ['413', new ApiError(413, 'Server text.')],
    ['500 with text', new ApiError(500, 'Server text.')],
    ['503 with text', new ApiError(503, 'Server text.')],
    ['failed session renewal', new ApiError(0, 'Server text.', 'refresh_unavailable')],
  ])('gives the text back: %s', async (_name, error) => {
    const s = await refusedWith(error);
    expect(s.state.turns).toEqual({});
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.notices.a).toEqual({ tone: 'danger', text: 'Your message was not sent. Server text.' });
    expect(s.api.getChat.calls).toHaveLength(1);
  });

  it('loads the chat again after a conflict', async () => {
    const s = await refusedWith(new ApiError(409, 'x', 'session_conflict'));
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.notices.a.text).toContain('changed in another tab');
    expect(s.state.open?.status).toBe('ready');
    await s.api.getChat.calls[1].resolve(answered(solo, 'other tab').session);
    expect(s.shownIds?.slice(-2)).toEqual(['q', 'r']);
  });

  it('keeps the draft of a chat that was deleted in another tab', async () => {
    const s = await refusedWith(NOT_FOUND);
    expect(s.state.open?.status).toBe('missing');
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.turns).toEqual({});
  });

  it('shows nothing after the session has ended', async () => {
    const s = await refusedWith(ABORTED);
    expect(s.state.notices).toEqual({});
    expect(s.notify).not.toHaveBeenCalled();
  });
});

describe('deleting', () => {
  it.each([
    ['an answer', (c: { resolve(v: unknown): Promise<void> }) => c.resolve(answered())],
    ['a 404', (c: { reject(v: unknown): Promise<void> }) => c.reject(NOT_FOUND)],
    ['no answer', (c: { reject(v: unknown): Promise<void> }) => c.reject(NETWORK_ERROR)],
  ])('ends a running turn: %s comes too late', async (_name, answer) => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    void s.store.deleteChat('a');
    await s.api.deleteChat.calls[0].resolve(undefined);
    const after = s.state;
    await answer(s.api.sendTurn.calls[0] as never);
    expect(s.state).toBe(after);
    expect(after).toMatchObject({ turns: {}, drafts: {}, notices: {}, list: { chats: [] } });
    expect(after.deleted.has('a')).toBe(true);
    expect(s.notify).not.toHaveBeenCalled();
    expect(s.api.getChat.calls).toHaveLength(1);
  });

  it('ends the search for a lost answer and a running load', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    s.store.closeChat('a');
    s.store.openChat('a');
    void s.store.deleteChat('a');
    await s.api.deleteChat.calls[0].reject(NOT_FOUND);
    const after = s.state;
    await s.api.getChat.calls[1].resolve(answered().session);
    await s.api.getChat.calls[2].resolve(answered().session);
    expect(s.state).toBe(after);
    expect(s.waits.calls).toHaveLength(0);
  });

  it('keeps the chat if the server refuses', async () => {
    const s = setup();
    await s.open(solo);
    const error = new ApiError(500, 'Server text.');
    const result = expect(s.store.deleteChat('a')).rejects.toBe(error);
    await s.api.deleteChat.calls[0].reject(error);
    await result;
    expect(s.state.open?.status).toBe('ready');
  });
});

describe('lost answers', () => {
  async function lost(s = setup()) {
    await s.open(solo);
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    return s;
  }
  const stored = answered().session;

  it('is found at once', async () => {
    const s = await lost();
    expect(s.state.turns.a.phase).toBe('checking');
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.notices.a.text).toContain('Checking');
    expect(s.api.getChat.calls[1].args.slice(0, 2)).toEqual(['a', 32]);
    await s.api.getChat.calls[1].resolve(stored);
    expect(s.state.turns).toEqual({});
    expect(s.state.drafts.a.text).toBe('');
    expect(s.shownIds).toEqual(['m0', 'm1', 'm2', 'm3', 'q', 'r']);
    expect(s.state.notices.a).toMatchObject({ tone: 'info', text: expect.stringContaining('was saved') });
    expect(s.waits.calls).toHaveLength(0);
  });

  it('is found on the third look, also if an earlier look failed', async () => {
    const s = await lost();
    await s.api.getChat.calls[1].reject(NETWORK_ERROR);
    expect(s.state.turns).toEqual({});
    expect(s.state.notices.a.text).toContain('may have been saved or not');
    await s.waits.calls[0].resolve(undefined);
    await s.api.getChat.calls[2].resolve(solo);
    await s.waits.calls[1].resolve(undefined);
    await s.api.getChat.calls[3].resolve(stored);
    expect(s.shownIds?.at(-1)).toBe('r');
    expect(s.state.notices.a.tone).toBe('info');
    expect(s.waits.calls.map((c) => c.args[0])).toEqual([5_000, 15_000]);
  });

  it('gives up after five looks and never sends again', async () => {
    const s = await lost();
    for (let look = 1; look <= 5; look++) {
      await s.api.getChat.calls[look].resolve(solo);
      await s.waits.calls[look - 1]?.resolve(undefined);
    }
    expect(s.api.getChat.calls).toHaveLength(6);
    expect(s.api.sendTurn.calls).toHaveLength(1);
    expect(s.state.notices.a.text).toContain('is not in the chat yet');
    expect(s.state.drafts.a.text).toBe('Hi');
  });

  it('ends with a new message', async () => {
    const s = await lost();
    await s.api.getChat.calls[1].resolve(solo);
    void s.store.sendMessage('a');
    expect(s.state.notices).toEqual({});
    await s.waits.calls[0].resolve(undefined);
    await s.api.getChat.calls[2]?.resolve(stored);
    expect(s.state.turns.a.phase).toBe('sending');
    expect(s.shownIds).toHaveLength(4);
  });

  it('does not take the same text sent earlier for the lost message', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'm2');
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    await s.api.getChat.calls[1].resolve(solo);
    expect(s.state.notices.a.text).toContain('is not in the chat yet');
  });

  it('keeps a draft that was changed meanwhile', async () => {
    const s = await lost();
    await s.api.getChat.calls[1].resolve(solo);
    s.store.editDraft('a', { text: 'Hi again' });
    await s.waits.calls[0].resolve(undefined);
    await s.api.getChat.calls[2].resolve(stored);
    expect(s.state.drafts.a.text).toBe('Hi again');
  });

  it('finds a reply by its persona and target', async () => {
    const s = setup();
    await s.open(group);
    s.store.editDraft('g', { text: 'unfinished' });
    void s.store.haveReply('g', 'm1', 'lily');
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    expect(s.state.notices.g.text).toContain('Checking whether the reply was saved');
    await s.api.getChat.calls[1].resolve(turnAnswer(group, [answerOf('r', 'lily', 'm1')]).session);
    expect(s.state.notices.g.text).toBe('The connection was lost, but the reply was saved.');
    expect(s.state.drafts.g.text).toBe('unfinished');
  });

  it('treats an answer of a proxy like a lost connection', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    const error = new ApiError(504, 'Request failed (HTTP 504).');
    error.isGeneric = true;
    await s.api.sendTurn.calls[0].reject(error);
    expect(s.state.turns.a.phase).toBe('checking');
  });
});

describe('unavailable personas', () => {
  it('blocks a chat whose participant is not in the list', async () => {
    const s = setup({ personas: ['lily'] });
    await s.open(solo);
    s.send('a', 'Hi');
    expect(s.api.sendTurn.calls).toHaveLength(0);
    expect(s.state.drafts.a.text).toBe('Hi');
  });

  it('is released only by a load that started after the refusal', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    s.personaStore.reload();
    const older = s.listPersonas.calls.at(-1)!;
    await s.api.sendTurn.calls[0].reject(UNAVAILABLE);
    expect(s.state.drafts.a.text).toBe('Hi');
    expect(s.state.refused).toHaveProperty('a');
    await older.resolve([persona('ethan')]);
    expect(s.state.refused).toHaveProperty('a');
    await s.listPersonas.calls.at(-1)!.resolve([persona('lily')]);
    expect(s.state.refused).toHaveProperty('a');
    s.store.checkAgain('a');
    await s.listPersonas.calls.at(-1)!.resolve([persona('ethan')]);
    expect(s.state.refused).toEqual({});
  });

  it('leaves the decision to the server without the persona list', async () => {
    const s = setup({ canRead: false });
    await s.open(solo);
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].reject(UNAVAILABLE);
    void s.store.sendMessage('a');
    expect(s.api.sendTurn.calls).toHaveLength(1);
    s.store.checkAgain('a');
    void s.store.sendMessage('a');
    expect(s.api.sendTurn.calls).toHaveLength(2);
  });
});

describe('starting a chat', () => {
  function ready() {
    const s = setup();
    s.store.editNewChat({ personaIds: ['ethan'], text: 'Hello there' });
    return s;
  }
  const newChat = chat('n', ['ethan']);

  it('creates one chat, sends the message and shows the chat without loading it', async () => {
    const s = ready();
    const first = s.store.startChat();
    expect(await s.store.startChat()).toBeNull();
    expect(s.api.createChat.calls.map((c) => c.args)).toEqual([[['ethan'], 'Hello there']]);
    await s.api.createChat.calls[0].resolve(newChat);
    expect(await first).toBe('n');
    expect(s.api.sendTurn.calls[0].args).toEqual(['n', { content: 'Hello there' }]);
    expect(s.state.newChat).toEqual({ personaIds: [], text: '', starting: false, error: null });
    s.store.openChat('n');
    s.store.closeChat('n');
    s.store.openChat('n');
    expect(s.state.open?.status).toBe('ready');
    expect(s.api.getChat.calls).toHaveLength(0);
    await s.api.sendTurn.calls[0].resolve(answered(newChat));
    expect(s.shownIds).toEqual(['q', 'r']);
    s.store.closeChat('n');
    s.store.openChat('n');
    expect(s.api.getChat.calls).toHaveLength(1);
  });

  it('needs a persona and a text', async () => {
    const s = setup();
    s.store.editNewChat({ personaIds: ['ethan'], text: '  ' });
    expect(await s.store.startChat()).toBeNull();
    s.store.editNewChat({ personaIds: [], text: 'Hi' });
    expect(await s.store.startChat()).toBeNull();
    expect(s.state.newChat.error).toBe('Choose at least one persona.');
    s.store.editNewChat({ personaIds: ['ethan'] });
    expect(s.state.newChat.error).toBeNull();
    expect(s.api.createChat.calls).toHaveLength(0);
  });

  it.each([
    ['refused', new ApiError(500, 'Server text.'), 'Could not start the chat. Server text.', 0],
    ['no answer', NETWORK_ERROR, 'An empty chat may have been created', 1],
  ])('keeps text and selection if creating fails: %s', async (_name, error, message, listLoads) => {
    const s = ready();
    void s.store.startChat();
    await s.api.createChat.calls[0].reject(error);
    expect(s.state.newChat).toMatchObject({ personaIds: ['ethan'], text: 'Hello there', starting: false });
    expect(s.state.newChat.error).toContain(message);
    expect(s.api.listChats.calls).toHaveLength(listLoads);
  });

  it('leaves the text in the new chat if sending fails', async () => {
    const s = ready();
    void s.store.startChat();
    await s.api.createChat.calls[0].resolve(newChat);
    await s.api.sendTurn.calls[0].reject(new ApiError(500, 'Server text.'));
    expect(s.state.drafts.n.text).toBe('Hello there');
    expect(chatIds(s)).toEqual(['n']);
  });

  it('drops a persona that is gone from the selection', async () => {
    const s = setup();
    s.store.editNewChat({ personaIds: ['ethan', 'lily'], text: 'Hi' });
    void s.store.startChat();
    await s.api.createChat.calls[0].reject(new ApiError(404, 'x', 'persona_not_found'));
    await s.listPersonas.calls[0].resolve([persona('lily')]);
    expect(s.state.newChat).toMatchObject({ personaIds: ['lily'], text: 'Hi', starting: false });
    expect(s.state.newChat.error).toContain('no longer available');
  });
});

describe('personas that disappear', () => {
  it('leave the selection of a new chat, and its text stays', async () => {
    const s = setup();
    s.store.editNewChat({ personaIds: ['ethan', 'lily'], text: 'Hi' });
    s.personaStore.reload();
    s.personaStore.reload();
    await s.listPersonas.calls[1].resolve([persona('lily')]);
    await s.listPersonas.calls[0].resolve([persona('ethan'), persona('lily')]);
    expect(s.state.newChat).toMatchObject({ personaIds: ['lily'], text: 'Hi' });
  });

  it('do not change a chat that is just being created', async () => {
    const s = setup();
    s.store.editNewChat({ personaIds: ['ethan'], text: 'Hi' });
    void s.store.startChat();
    s.personaStore.reload();
    await s.listPersonas.calls[0].resolve([]);
    expect(s.state.newChat).toMatchObject({ personaIds: ['ethan'], text: 'Hi', starting: true });
  });
});

describe('connect', () => {
  it('can be repeated', async () => {
    const s = setup();
    void s.store.loadList();
    s.disconnect();
    s.store.connect();
    void s.store.loadList();
    await s.api.listChats.calls[0].resolve([group]);
    expect(s.state.list.status).toBe('loading');
    await s.api.listChats.calls[1].resolve([solo]);
    expect(chatIds(s)).toEqual(['a']);
  });

  it('changes nothing after disconnecting', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    void s.store.loadList();
    s.disconnect();
    const after = s.state;
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    await s.api.listChats.calls[0].resolve([solo]);
    await s.listPersonas.calls.at(-1)!.resolve([]);
    await settle();
    expect(s.state).toBe(after);
    expect(s.api.getChat.calls).toHaveLength(1);
  });

  it('stops looking for a lost answer', async () => {
    const s = setup();
    await s.open(solo);
    s.send('a', 'Hi');
    await s.api.sendTurn.calls[0].reject(NETWORK_ERROR);
    await s.api.getChat.calls[1].resolve(solo);
    const signal = s.waits.calls[0].args[1] as AbortSignal;
    s.disconnect();
    expect(signal.aborted).toBe(true);
  });
});
