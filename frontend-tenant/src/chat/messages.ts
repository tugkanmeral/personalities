import type { ChatDetail, Message, MessagePage } from './api';

/** Adds the end of a chat, as a later answer has it, to what is shown. `tail` are the last messages of `session`. */
export function mergeTail(prev: ChatDetail, session: ChatDetail, tail: Message[]): ChatDetail {
  const tailStart = session.totalMessagesCount - tail.length;
  const prevEnd = prev.messagesStartIndex + prev.messages.length;
  // Another tab wrote in between: the missing messages are loaded by paging.
  if (tailStart > prevEnd || tailStart < prev.messagesStartIndex) return session;

  const tailIds = new Set(tail.map((m) => m.id));
  const kept = prev.messages.slice(0, tailStart - prev.messagesStartIndex).filter((m) => !tailIds.has(m.id));
  return {
    ...session,
    messages: [...kept, ...tail],
    messagesStartIndex: prev.messagesStartIndex,
    hasMoreMessages: prev.hasMoreMessages,
  };
}

export function prependOlder(prev: ChatDetail, page: MessagePage): ChatDetail {
  const known = new Set(prev.messages.map((m) => m.id));
  return {
    ...prev,
    messages: [...page.messages.filter((m) => !known.has(m.id)), ...prev.messages],
    messagesStartIndex: page.startIndex,
    hasMoreMessages: page.hasMore,
  };
}

/** Whether the quote line of a message says something the reader does not see anyway. */
export function showsQuote(messages: Message[], index: number): boolean {
  const { role, replyToMessageId, replyToSenderName } = messages[index];
  if (!replyToMessageId) return false;
  if (role === 'user') return true;
  const lastFromUser = messages.slice(0, index).reverse().find((m) => m.role === 'user');
  return lastFromUser ? lastFromUser.id !== replyToMessageId : replyToSenderName !== 'User';
}

const MAX_TITLE_LENGTH = 60;

/** One line of at most 60 characters, cut at the end of a word. */
export function titleFromMessage(text: string): string {
  const line = text.trim().replace(/\s+/g, ' ');
  // Graphemes, so that no emoji is cut in half.
  const characters = [...new Intl.Segmenter().segment(line)].map((s) => s.segment);
  if (characters.length <= MAX_TITLE_LENGTH) return line;

  const cut = characters.slice(0, MAX_TITLE_LENGTH - 1);
  const wordEnd = characters[cut.length] === ' ' ? cut.length : cut.lastIndexOf(' ');
  return `${cut.slice(0, wordEnd > 0 ? wordEnd : cut.length).join('')}…`;
}
