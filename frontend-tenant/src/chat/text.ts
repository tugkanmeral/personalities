import type { ChatSummary } from './api';

export interface Notice {
  tone: 'info' | 'warning' | 'danger';
  text: string;
}

/** Whether the user sent a message or asked a persona for a reply. */
export type TurnKind = 'message' | 'reply';

const warning = (text: string): Notice => ({ tone: 'warning', text });
const danger = (text: string): Notice => ({ tone: 'danger', text });

/** "A", "A and B", "A, B and C" */
export function nameList(names: string[]): string {
  if (names.length < 2) return names.join('');
  return `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`;
}

/** At most three names, then "and 2 more". */
export function shortNameList(names: string[]): string {
  return names.length > 3 ? `${names.slice(0, 3).join(', ')} and ${names.length - 3} more` : nameList(names);
}

export function answeringText(names: string[]): string {
  return `${shortNameList(names)} ${names.length === 1 ? 'is' : 'are'} answering…`;
}

export const CHOOSE_PERSONA = 'Choose at least one persona.';
export const PERSONA_GONE =
  'A persona you selected is no longer available. Check your selection and try again.';
export const START_UNKNOWN =
  'The server did not answer. Your message was not sent. An empty chat may have been created. Please try again.';
export const CHAT_GONE = danger('Chat not found. It may have been deleted.');

export function partialFailure(names: string[]): Notice {
  return warning(
    `${nameList(names)} could not answer. The other answers are saved. To ask again, choose "Have ${names[0]} reply" in the menu of your message.`
  );
}

export function totalFailure(kind: TurnKind, names: string[]): Notice {
  return danger(
    kind === 'message'
      ? `${nameList(names)} could not answer, so your message was not saved. Your text is back in the message box.`
      : `${nameList(names)} could not answer. Please try again.`
  );
}

export function conflict(kind: TurnKind): Notice {
  return danger(
    `This chat was changed in another tab at the same time. ${
      kind === 'message'
        ? 'Your message was not sent; your text is back in the message box.'
        : 'No reply was requested. Please try again.'
    }`
  );
}

export function notSent(kind: TurnKind, serverText: string): Notice {
  return danger(`${kind === 'message' ? 'Your message was not sent.' : 'No reply was added.'} ${serverText}`);
}

const thing = (kind: TurnKind) => (kind === 'message' ? 'your message' : 'the reply');
const Thing = (kind: TurnKind) => (kind === 'message' ? 'Your message' : 'The reply');
const checkFirst = (kind: TurnKind) =>
  kind === 'message'
    ? 'Your text is in the message box; check the chat before you send it again.'
    : 'Check the chat before you ask again.';

export const lostTurn = {
  checking: (kind: TurnKind) =>
    warning(`The server did not answer. Checking whether ${thing(kind)} was saved…`),
  found: (kind: TurnKind): Notice => ({
    tone: 'info',
    text: `The connection was lost, but ${thing(kind)} was saved.`,
  }),
  missing: (kind: TurnKind) =>
    warning(
      `The server did not answer. ${Thing(kind)} is not in the chat yet, but may still arrive. ${checkFirst(kind)}`
    ),
  failed: (kind: TurnKind) =>
    warning(`The server did not answer. ${Thing(kind)} may have been saved or not. ${checkFirst(kind)}`),
};

/** `missing` may be empty: a refusal does not say who is gone. */
export function unavailable(chat: ChatSummary, missing: string[]): Notice {
  const names = missing.length === 0 && !chat.isGroupChat ? [chat.participants[0].name] : missing;
  const stillPossible = 'You can still read or delete this chat.';
  return warning(
    chat.isGroupChat && names.length > 0
      ? `No longer available in your workspace: ${nameList(names)}. ${stillPossible}`
      : `${names[0] ?? 'A persona'} is no longer available in your workspace. ${stillPossible}`
  );
}
