import { memo, type ReactNode } from 'react';
import { CornerDownRight, Ellipsis, Reply } from 'lucide-react';
import { IconButton } from '../ui/IconButton';
import { Menu } from '../ui/Menu';
import type { Message, Participant } from './api';

const TEXT = 'whitespace-pre-wrap wrap-anywhere';

export function UserBubble({ children }: { children: string }) {
  return (
    <div className={`max-w-[85%] rounded-lg bg-surface-muted px-4 py-2.5 ${TEXT}`}>
      <span className="sr-only">You: </span>
      {children}
    </div>
  );
}

export function Avatar({ emoji }: { emoji?: string }) {
  return (
    <span
      aria-hidden
      className="flex size-8 shrink-0 items-center justify-center rounded-full bg-surface-muted text-lg"
    >
      {emoji}
    </span>
  );
}

interface MessageItemProps {
  message: Message;
  quoted: boolean;
  /** Who can be asked to reply; empty in a 1-on-1 chat. */
  participants: Participant[];
  readOnly: boolean;
  /** The chat has a running turn. */
  busy: boolean;
  onReply: (message: Message) => void;
  onHaveReply: (messageId: string, personaId: string) => void;
}

export const MessageItem = memo(function MessageItem({ message, quoted, ...rest }: MessageItemProps) {
  const quote = quoted && (
    <p className="flex max-w-full items-center gap-1.5 text-sm text-text-muted">
      <CornerDownRight aria-hidden className="size-3.5 shrink-0" />
      <span className="truncate">
        Replying to {message.replyToSenderName === 'User' ? 'you' : message.replyToSenderName}:{' '}
        {message.replyToContentPreview}
      </span>
    </p>
  );
  const actions = !rest.readOnly && <MessageActions message={message} {...rest} />;

  if (message.role === 'user') {
    return (
      <li className="group flex flex-col items-end">
        {quote && <div className="mb-1 flex max-w-[85%]">{quote}</div>}
        <UserBubble>{message.content}</UserBubble>
        {actions}
      </li>
    );
  }
  return (
    <li className="group flex gap-3">
      <Avatar emoji={message.avatarEmoji} />
      <div className="min-w-0 flex-1 pt-1">
        <p className="text-sm font-semibold wrap-anywhere">{message.personaName}</p>
        {quote}
        <div className={`mt-1 ${TEXT}`}>{message.content}</div>
        {actions && <div className="-ml-2.5">{actions}</div>}
      </div>
    </li>
  );
});

function MessageActions({
  message,
  participants,
  busy,
  onReply,
  onHaveReply,
}: Omit<MessageItemProps, 'quoted' | 'readOnly'>): ReactNode {
  const others = participants.filter((p) => p.personaId !== message.personaId);
  return (
    <div className="flex transition-opacity md:opacity-0 md:group-focus-within:opacity-100 md:group-hover:opacity-100 pointer-coarse:opacity-100">
      <IconButton label="Reply" icon={<Reply />} iconSize="sm" disabled={busy} onClick={() => onReply(message)} />
      {others.length > 0 && (
        <Menu
          label="More"
          placement={message.role === 'user' ? 'bottom-end' : 'bottom-start'}
          items={others.map((p) => ({
            label: `Have ${p.name} reply`,
            icon: p.avatarEmoji,
            disabled: busy,
            onSelect: () => onHaveReply(message.id, p.personaId),
          }))}
          trigger={(triggerProps) => (
            <IconButton {...triggerProps} label="More" icon={<Ellipsis />} iconSize="sm" />
          )}
        />
      )}
    </div>
  );
}
