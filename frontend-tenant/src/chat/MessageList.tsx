import { memo } from 'react';
import { ArrowDown, History } from 'lucide-react';
import { Button } from '../ui/Button';
import { Spinner } from '../ui/Spinner';
import type { ChatDetail, Message, Participant } from './api';
import { isStoredIn, type OpenChat, type Turn } from './chatStore';
import { MemoryNote } from './MemoryNote';
import { Avatar, MessageItem, UserBubble } from './MessageItem';
import { showsQuote } from './messages';
import { answeringText, shortNameList } from './text';
import { useMessageScroll } from './useMessageScroll';

interface MessageListProps {
  chat: ChatDetail;
  turn: Turn | undefined;
  older: OpenChat['older'];
  readOnly: boolean;
  onLoadOlder: (options: { byButton: boolean }) => void;
  onReply: (message: Message) => void;
  onHaveReply: (messageId: string, personaId: string) => void;
}

const NOBODY: Participant[] = [];

// memo: typing in the composer must not render every message again.
export const MessageList = memo(function MessageList({
  chat,
  turn,
  older,
  readOnly,
  onLoadOlder,
  onReply,
  onHaveReply,
}: MessageListProps) {
  const { messages, participants, hasMoreMessages } = chat;
  const scroll = useMessageScroll(messages, turn, () => onLoadOlder({ byButton: false }));

  return (
    <div className="relative min-h-0 flex-1">
      <div
        ref={scroll.scrollRef}
        onScroll={scroll.onScroll}
        tabIndex={-1}
        className="relative h-full overflow-y-auto outline-none [overflow-anchor:none]"
      >
        <div className="mx-auto max-w-3xl px-4 pt-3 pb-6 md:px-6">
          {hasMoreMessages ? (
            <OlderMessages status={older} onLoad={() => onLoadOlder({ byButton: true })} />
          ) : (
            <div className="pt-1 pb-6">
              <MemoryNote />
            </div>
          )}
          {messages.length === 0 && !turn && (
            <p className="py-10 text-center text-lg text-text-muted">
              Say hello to {shortNameList(participants.map((p) => p.name))}!
            </p>
          )}
          <ol ref={scroll.listRef} aria-label="Messages" className="space-y-2">
            {messages.map((message, i) => (
              <MessageItem
                key={message.id}
                message={message}
                quoted={showsQuote(messages, i)}
                participants={chat.isGroupChat ? participants : NOBODY}
                readOnly={readOnly}
                busy={!!turn}
                onReply={onReply}
                onHaveReply={onHaveReply}
              />
            ))}
            {turn?.phase === 'sending' && !isStoredIn(chat, turn) && <PendingTurn turn={turn} />}
          </ol>
        </div>
      </div>
      {scroll.hasNewAnswer && (
        <Button
          icon={<ArrowDown />}
          onClick={scroll.showNewAnswer}
          className="absolute bottom-3 left-1/2 -translate-x-1/2 rounded-full shadow-popover max-md:h-11"
        >
          New answer
        </Button>
      )}
      <div aria-live="polite" className="sr-only">
        {scroll.announcements.map((text, i) => (
          <p key={i}>{text}</p>
        ))}
      </div>
    </div>
  );
});

/** Has a fixed height, so that loading does not move the messages. */
function OlderMessages({ status, onLoad }: { status: OpenChat['older']; onLoad: () => void }) {
  const failed = status === 'error';
  return (
    <div className="flex h-14 items-start justify-center gap-2 text-sm text-text-muted">
      <span className="py-2.5">{failed && 'Older messages could not be loaded.'}</span>
      {/* Not disabled while loading, because that would take the focus away. */}
      <Button
        variant="ghost"
        icon={status === 'loading' ? <Spinner /> : <History />}
        aria-busy={status === 'loading'}
        onClick={onLoad}
        className="max-md:h-11"
      >
        {failed ? 'Try again' : 'Load older messages'}
      </Button>
    </div>
  );
}

function PendingTurn({ turn: { kind, text, replyTo, responders } }: { turn: Turn }) {
  return (
    <>
      {kind === 'message' && (
        <li className="flex flex-col items-end pb-11 md:pb-9">
          {replyTo && (
            <p className="mb-1 max-w-[85%] truncate text-sm text-text-muted">
              Replying to {replyTo.sender}: {replyTo.preview}
            </p>
          )}
          <UserBubble>{text}</UserBubble>
        </li>
      )}
      <li className="flex items-center gap-3 text-sm text-text-muted">
        <Avatar emoji={responders[0]?.avatarEmoji} />
        <Spinner />
        <span className="min-w-0 wrap-anywhere">{answeringText(responders.map((p) => p.name))}</span>
      </li>
    </>
  );
}
