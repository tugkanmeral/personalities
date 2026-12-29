import { describe, expect, it } from 'vitest';
import { mergeTail, prependOlder, showsQuote, titleFromMessage } from './messages';
import { answerOf, chat, turnAnswer, userMessage } from './testing';

const ids = (detail: { messages: { id: string }[] }) => detail.messages.map((m) => m.id);

describe('mergeTail', () => {
  const merge = (prev: ReturnType<typeof chat>, answer: ReturnType<typeof turnAnswer>) =>
    mergeTail(prev, answer.session, answer.newMessages);

  it('appends the messages of a turn', () => {
    const prev = chat('c', ['ethan'], 40, 30);
    const next = merge(prev, turnAnswer(prev, [userMessage('q'), answerOf('a')]));
    expect(ids(next)).toEqual([...ids(prev), 'q', 'a']);
    expect(next).toMatchObject({ messagesStartIndex: 10, hasMoreMessages: true, totalMessagesCount: 42 });
  });

  it('works in an empty chat, also with more new messages than the session view holds', () => {
    const prev = chat('c', ['ethan']);
    const added = Array.from({ length: 12 }, (_, i) => answerOf(`n${i}`));
    expect(ids(merge(prev, turnAnswer(prev, added)))).toEqual(added.map((m) => m.id));
  });

  it('replaces an overlap', () => {
    const before = chat('c', ['ethan'], 4);
    const answer = turnAnswer(before, [userMessage('q'), answerOf('a')]);
    const prev = { ...before, messages: [...before.messages, userMessage('q')], totalMessagesCount: 5 };
    expect(ids(merge(prev, answer))).toEqual(['m0', 'm1', 'm2', 'm3', 'q', 'a']);
  });

  it('shows the view of the server after a gap', () => {
    const prev = chat('c', ['ethan'], 4);
    const answer = turnAnswer(chat('c', ['ethan'], 20), [userMessage('q'), answerOf('a')]);
    expect(merge(prev, answer)).toBe(answer.session);
  });

  it('never repeats an id, even if the count is wrong', () => {
    const before = chat('c', ['ethan'], 4);
    const answer = turnAnswer({ ...before, totalMessagesCount: 5 }, [answerOf('m3'), answerOf('a')]);
    const next = merge({ ...before, messages: [...before.messages, userMessage('x')] }, answer);
    expect(ids(next)).toEqual(['m0', 'm1', 'm2', 'x', 'm3', 'a']);
  });
});

describe('prependOlder', () => {
  it('adds the page in front without repeating messages', () => {
    const all = chat('c', ['ethan'], 10);
    const prev = chat('c', ['ethan'], 10, 4);
    const next = prependOlder(prev, {
      messages: all.messages.slice(2, 7),
      startIndex: 2,
      hasMore: true,
      totalCount: 10,
    });
    expect(ids(next)).toEqual(ids(all).slice(2));
    expect(next).toMatchObject({ messagesStartIndex: 2, hasMoreMessages: true });
  });
});

describe('showsQuote', () => {
  const question = userMessage('q');
  const toQuestion = { ...answerOf('a', 'ethan', 'q'), replyToSenderName: 'User' };
  const toEthan = { ...answerOf('b', 'lily', 'a'), replyToSenderName: 'Ethan' };

  it.each([
    ['a user message with a target', [answerOf('a'), { ...question, replyToMessageId: 'a' }], true],
    ['a message without a target', [question, answerOf('a')], false],
    ['an answer to the user message above', [question, toQuestion], false],
    ['the second answer to the same user message', [question, answerOf('x', 'lily', 'q'), toQuestion], false],
    ['an answer to another persona', [question, toQuestion, toEthan], true],
    ['an answer to an earlier user message', [question, userMessage('q2'), toQuestion], true],
    ['an answer to a user message that is not loaded', [toQuestion], false],
    ['an answer to a persona message that is not loaded', [toEthan], true],
  ])('%s', (_name, messages, expected) => {
    expect(showsQuote(messages, messages.length - 1)).toBe(expected);
  });
});

describe('titleFromMessage', () => {
  it('makes one line', () => {
    expect(titleFromMessage('  Hello\n\n  you\tthere ')).toBe('Hello you there');
  });

  it('keeps 60 characters and cuts longer texts at the end of a word', () => {
    const sixty = `${'word '.repeat(11)}words`;
    expect(titleFromMessage(sixty)).toBe(sixty);
    expect(titleFromMessage(`${sixty} more`)).toBe(`${'word '.repeat(11).trim()}…`);
  });

  it('cuts one long word', () => {
    expect(titleFromMessage('x'.repeat(100))).toBe(`${'x'.repeat(59)}…`);
  });

  it('does not split an emoji', () => {
    expect(titleFromMessage('👩‍👩‍👧'.repeat(70))).toBe(`${'👩‍👩‍👧'.repeat(59)}…`);
  });
});
