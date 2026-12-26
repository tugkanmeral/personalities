import { ApiError, isAbortError } from '@shared/client';
import type { ChatApi, ChatDetail } from './api';

/** A turn whose answer never arrived, so it may or may not be stored. */
export interface LostTurn {
  chatId: string;
  /** How many of the latest messages to look at. */
  limit: number;
  isStoredIn(chat: ChatDetail): boolean;
}

export type LookResult = { kind: 'found'; chat: ChatDetail } | { kind: 'missing' | 'failed' | 'gone' };

/** Waits before each later look. */
const LATER_LOOKS_MS = [5_000, 15_000, 30_000, 60_000];
const LOOK_TIMEOUT_MS = 15_000;

interface Search {
  api: Pick<ChatApi, 'getChat'>;
  wait(ms: number, signal: AbortSignal): Promise<void>;
  /** Ends the search. */
  signal: AbortSignal;
  onLook(result: LookResult): void;
}

/** Looks until the turn is found. Never sends anything again. */
export async function searchLostTurn(turn: LostTurn, { api, wait, signal, onLook }: Search): Promise<void> {
  try {
    for (const delay of [0, ...LATER_LOOKS_MS]) {
      if (delay > 0) await wait(delay, signal);
      const result = await look(turn, api, signal);
      if (signal.aborted) return;
      onLook(result);
      if (result.kind === 'found' || result.kind === 'gone') return;
    }
  } catch (err) {
    if (!isAbortError(err)) throw err;
  }
}

async function look(turn: LostTurn, api: Search['api'], signal: AbortSignal): Promise<LookResult> {
  try {
    const timeout = AbortSignal.any([signal, AbortSignal.timeout(LOOK_TIMEOUT_MS)]);
    const chat = await api.getChat(turn.chatId, turn.limit, timeout);
    return turn.isStoredIn(chat) ? { kind: 'found', chat } : { kind: 'missing' };
  } catch (err) {
    if (isAbortError(err)) throw err;
    return { kind: err instanceof ApiError && err.status === 404 ? 'gone' : 'failed' };
  }
}
