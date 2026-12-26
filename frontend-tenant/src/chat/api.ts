import { apiJson, apiVoid } from '@shared/client';
import type { ChatMessage, ChatMessagesPageResponse, ChatParticipant, ChatSession, ChatTurnError } from '@shared/types';

export type Participant = ChatParticipant;

export type Message = Pick<
  ChatMessage,
  | 'id'
  | 'role'
  | 'personaId'
  | 'personaName'
  | 'avatarEmoji'
  | 'content'
  | 'replyToMessageId'
  | 'replyToSenderName'
  | 'replyToContentPreview'
>;

export type ChatSummary = Required<
  Pick<ChatSession, 'id' | 'title' | 'isGroupChat' | 'participants' | 'updatedAtUtc' | 'totalMessagesCount'>
>;

export interface ChatDetail extends ChatSummary {
  /** The latest messages; older ones are loaded page by page. */
  messages: Message[];
  messagesStartIndex: number;
  hasMoreMessages: boolean;
}

export interface TurnAnswer {
  /** Holds only the latest 10 messages. */
  session: ChatDetail;
  /** The user's message, if there was one, and the answers. Empty if nobody answered. */
  newMessages: Message[];
  errors?: Pick<ChatTurnError, 'personaId' | 'personaName'>[];
}

export interface MessagePage extends Pick<ChatMessagesPageResponse, 'startIndex' | 'hasMore' | 'totalCount'> {
  messages: Message[];
}

export interface TurnRequest {
  content: string;
  replyToMessageId?: string;
  /** Missing = everyone answers. */
  targetPersonaIds?: string[];
}

export interface ChatApi {
  listChats(): Promise<ChatSummary[]>;
  getChat(id: string, limit: number, signal?: AbortSignal): Promise<ChatDetail>;
  getOlder(id: string, beforeIndex: number, beforeMessageId: string, limit: number): Promise<MessagePage>;
  createChat(personaIds: string[], title: string): Promise<ChatDetail>;
  sendTurn(id: string, body: TurnRequest): Promise<TurnAnswer>;
  deleteChat(id: string): Promise<void>;
}

const SESSIONS = '/api/chat/sessions';
const pathOf = (id: string) => `${SESSIONS}/${encodeURIComponent(id)}`;

export const chatApi: ChatApi = {
  listChats: () => apiJson(SESSIONS),
  getChat: (id, limit, signal) => apiJson(`${pathOf(id)}?limit=${limit}`, { signal }),
  getOlder: (id, beforeIndex, beforeMessageId, limit) => {
    const query = new URLSearchParams({ limit: `${limit}`, beforeIndex: `${beforeIndex}`, beforeMessageId });
    return apiJson(`${pathOf(id)}/messages?${query}`);
  },
  createChat: (personaIds, title) => apiJson(SESSIONS, { method: 'POST', body: { personaIds, title } }),
  sendTurn: (id, body) => apiJson(`${pathOf(id)}/messages`, { method: 'POST', body }),
  deleteChat: (id) => apiVoid(pathOf(id), { method: 'DELETE' }),
};
