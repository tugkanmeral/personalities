import { memo, type RefObject, useEffect, useId, useRef, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { NavLink } from 'react-router';
import { Button } from '../ui/Button';
import { ConfirmDialog } from '../ui/ConfirmDialog';
import { IconButton } from '../ui/IconButton';
import { Spinner } from '../ui/Spinner';
import type { ChatSummary } from './api';
import { useChat } from './ChatProvider';
import { nameList } from './text';

interface ChatHistoryProps {
  onNavigate?: () => void;
  /** Gets the focus when the last chat is deleted. */
  newChatRef: RefObject<HTMLAnchorElement | null>;
}

export function ChatHistory({ onNavigate, newChatRef }: ChatHistoryProps) {
  const { state, store } = useChat();
  const { status, chats } = state.list;
  const [deleting, setDeleting] = useState<ChatSummary | null>(null);
  // The sidebar can be in the page twice: as a column and as a drawer.
  const headingId = useId();
  const listRef = useRef<HTMLUListElement>(null);
  const deletedIndexRef = useRef<number | null>(null);

  // Only now: closing the dialog has tried to give the focus back to a button that is gone.
  useEffect(() => {
    const index = deletedIndexRef.current;
    if (deleting || index === null) return;
    deletedIndexRef.current = null;
    const links = listRef.current?.querySelectorAll('a') ?? [];
    (links[index] ?? links[index - 1] ?? newChatRef.current)?.focus();
  }, [deleting, newChatRef]);

  async function confirmDelete(chat: ChatSummary) {
    const index = chats.findIndex((c) => c.id === chat.id);
    await store.deleteChat(chat.id);
    deletedIndexRef.current = index;
  }

  return (
    <section aria-labelledby={headingId} className="mt-5">
      <h2 id={headingId} className="px-3 pb-1.5 text-xs font-medium text-text-muted">
        Chats
      </h2>
      {chats.length > 0 && (
        <ul ref={listRef} className="space-y-0.5">
          {chats.map((chat) => (
            <HistoryRow key={chat.id} chat={chat} onNavigate={onNavigate} onDelete={setDeleting} />
          ))}
        </ul>
      )}
      {status === 'loading' && chats.length === 0 && (
        <div className="px-3 py-2 text-text-muted">
          <Spinner />
        </div>
      )}
      {status === 'ready' && chats.length === 0 && (
        <p className="px-3 py-1.5 text-sm text-text-muted">No chats yet.</p>
      )}
      {status === 'error' && (
        <div role="alert" className="space-y-2 px-3 py-1.5 text-sm text-text-muted">
          <p>Could not load your chats.</p>
          <Button size="sm" className="max-md:h-11" onClick={() => store.loadList()}>
            Try again
          </Button>
        </div>
      )}
      {deleting && (
        <ConfirmDialog
          title="Delete this chat?"
          confirmLabel="Delete chat"
          onConfirm={() => confirmDelete(deleting)}
          onClose={() => setDeleting(null)}
        >
          “{deleting.title}” will be deleted for good. What personas remember from it stays.
        </ConfirmDialog>
      )}
    </section>
  );
}

interface HistoryRowProps {
  chat: ChatSummary;
  onNavigate?: () => void;
  onDelete: (chat: ChatSummary) => void;
}

const HistoryRow = memo(function HistoryRow({ chat, onNavigate, onDelete }: HistoryRowProps) {
  const { participants } = chat;
  return (
    <li className="group relative">
      <NavLink
        to={`/chat/${chat.id}`}
        onClick={onNavigate}
        title={`${chat.title}\n${nameList(participants.map((p) => p.name))}`}
        className={({ isActive }) =>
          `flex h-11 items-center gap-2 rounded-md pr-11 pl-3 text-sm transition-colors group-hover:bg-surface-hover md:h-9 md:pr-3 md:group-focus-within:pr-10 md:group-hover:pr-10 pointer-coarse:pr-11 ${
            isActive ? 'bg-surface-hover font-medium' : ''
          }`
        }
      >
        <span aria-hidden className="shrink-0">
          {participants[0]?.avatarEmoji}
          {participants.length > 1 && (
            <span className="ml-1 text-xs text-text-muted">+{participants.length - 1}</span>
          )}
        </span>
        <span className="truncate">{chat.title}</span>
      </NavLink>
      <IconButton
        label={`Delete chat ${chat.title}`}
        icon={<Trash2 />}
        iconSize="sm"
        onClick={() => onDelete(chat)}
        className="absolute top-0 right-0 md:opacity-0 md:group-focus-within:opacity-100 md:group-hover:opacity-100 pointer-coarse:opacity-100"
      />
    </li>
  );
});
