import { useCallback, useEffect, useRef } from 'react';
import { MessageSquareOff, RotateCw, X } from 'lucide-react';
import { Link, Navigate, useParams } from 'react-router';
import { usePersonas } from '../personas/PersonasProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Banner } from '../ui/Banner';
import { Button, buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { IconButton } from '../ui/IconButton';
import { isTouch } from '../ui/pointer';
import { Spinner } from '../ui/Spinner';
import type { ChatDetail, ChatSummary, Message } from './api';
import { useChat } from './ChatProvider';
import { EMPTY_DRAFT, unavailableNames } from './chatStore';
import { Composer } from './Composer';
import { MessageList } from './MessageList';
import { ResponderPicker } from './ResponderPicker';
import { nameList, shortNameList, unavailable } from './text';

export function ConversationPage() {
  const chatId = useParams().chatId!;
  // The key gives every chat its own scroll position and focus handling.
  return <Conversation key={chatId} chatId={chatId} />;
}

function Conversation({ chatId }: { chatId: string }) {
  const { state, store } = useChat();
  const open = state.open?.id === chatId ? state.open : null;
  const known = open?.chat ?? state.list.chats.find((c) => c.id === chatId);
  const isMissing = open?.status === 'missing';
  usePageTitle(isMissing ? 'Chat not found' : (known?.title ?? 'Chat'));

  useEffect(() => {
    store.openChat(chatId);
    return () => store.closeChat(chatId);
  }, [store, chatId]);

  // Whatever had the focus may be gone in the new state, e.g. the composer of a deleted chat.
  const status = open?.status;
  const previousStatusRef = useRef(status);
  useEffect(() => {
    const previous = previousStatusRef.current;
    previousStatusRef.current = status;
    const wasUsable = previous === 'ready' || previous === 'error';
    if (wasUsable && document.activeElement === document.body) document.querySelector('main')?.focus();
  }, [status]);

  if (state.deleted.has(chatId)) return <Navigate to="/chat" replace />;
  if (isMissing) return <MissingChat unsentText={state.drafts[chatId]?.text.trim()} />;
  return (
    <div className="flex h-full flex-col">
      {known && <ConversationHeader chat={known} />}
      {open?.chat ? (
        <OpenConversation chat={open.chat} />
      ) : (
        <div className="flex flex-1 items-center justify-center">
          {open?.status === 'error' ? (
            <EmptyState
              headingLevel={known ? 2 : 1}
              title="Could not open the chat."
              text={open.error}
              action={
                <Button icon={<RotateCw />} onClick={() => store.openChat(chatId)}>
                  Try again
                </Button>
              }
            />
          ) : (
            <span className="text-text-muted">
              <Spinner size="md" />
            </span>
          )}
        </div>
      )}
    </div>
  );
}

function ConversationHeader({ chat: { participants, isGroupChat } }: { chat: ChatSummary }) {
  const names = participants.map((p) => p.name);
  return (
    <header className="shrink-0 border-b short:sr-only">
      <div className="mx-auto flex min-h-14 max-w-3xl items-center gap-3 px-4 py-2 md:px-6">
        <span aria-hidden className="shrink-0 space-x-1 text-xl">
          {participants.slice(0, 4).map((p) => (
            <span key={p.personaId}>{p.avatarEmoji}</span>
          ))}
        </span>
        <div className="min-w-0">
          <h1 title={nameList(names)} className="truncate text-sm font-semibold">
            {shortNameList(names)}
          </h1>
          {!isGroupChat && <p className="truncate text-xs text-text-muted">{participants[0]?.summaryTagline}</p>}
        </div>
      </div>
    </header>
  );
}

function MissingChat({ unsentText }: { unsentText?: string }) {
  return (
    <div role="alert" className="flex min-h-full flex-col items-center justify-center p-6">
      <EmptyState
        headingLevel={1}
        icon={<MessageSquareOff />}
        title="Chat not found"
        text="It may have been deleted."
        action={
          <Link to="/chat" className={buttonClass()}>
            New chat
          </Link>
        }
      />
      {unsentText && (
        <div className="w-full max-w-lg">
          <p className="mb-1.5 text-sm font-medium">Your unsent message:</p>
          <p className="max-h-60 overflow-y-auto rounded-md border bg-surface px-4 py-3 whitespace-pre-wrap wrap-anywhere">
            {unsentText}
          </p>
        </div>
      )}
    </div>
  );
}

function OpenConversation({ chat }: { chat: ChatDetail }) {
  const { state, store } = useChat();
  const { state: personas } = usePersonas();
  const { id, participants } = chat;
  const draft = state.drafts[id] ?? EMPTY_DRAFT;
  const turn = state.turns[id];
  const missing = unavailableNames(chat, personas, state.refused);
  const notice = missing ? unavailable(chat, missing) : state.notices[id];
  const textareaRef = useRef<HTMLTextAreaElement>(null);

  // On opening, and when a button of the notice is gone. On touch screens the keyboard would cover the chat.
  useEffect(() => {
    const { activeElement } = document;
    const isIdle = activeElement === document.body || activeElement?.tagName === 'MAIN';
    if (isIdle && !isTouch()) textareaRef.current?.focus();
  }, [notice]);

  const reply = useCallback(
    (message: Message) => {
      const sender = message.role === 'user' ? 'you' : (message.personaName ?? '');
      store.editDraft(id, { replyTo: { id: message.id, sender, preview: message.content.slice(0, 200) } });
      textareaRef.current?.focus();
    },
    [store, id]
  );
  const haveReply = useCallback(
    (messageId: string, personaId: string) => void store.haveReply(id, messageId, personaId),
    [store, id]
  );

  return (
    <>
      <MessageList
        chat={chat}
        turn={turn}
        older={state.open!.older}
        readOnly={missing !== null}
        onLoadOlder={store.loadOlder}
        onReply={reply}
        onHaveReply={haveReply}
      />
      <div className="mx-auto w-full max-w-3xl shrink-0 space-y-3 px-4 pt-2 pb-4 md:px-6 md:pb-6">
        {notice && (
          <Banner
            tone={notice.tone}
            action={
              missing ? (
                <Button size="sm" className="max-md:h-11" onClick={() => store.checkAgain(id)}>
                  Check again
                </Button>
              ) : (
                <IconButton label="Dismiss" icon={<X />} iconSize="sm" onClick={() => store.dismissNotice(id)} />
              )
            }
          >
            {notice.text}
          </Banner>
        )}
        <Composer
          label={`Message ${shortNameList(participants.map((p) => p.name))}`}
          value={draft.text}
          onChange={(text) => store.editDraft(id, { text })}
          onSend={() => store.sendMessage(id)}
          readOnly={!!turn || missing !== null}
          hideHint={missing !== null}
          textareaRef={textareaRef}
          header={
            draft.replyTo && (
              <div className="flex items-center gap-2 border-b py-1 pr-1 pl-4 text-sm text-text-muted">
                <p className="min-w-0 flex-1 truncate">
                  Replying to {draft.replyTo.sender}: {draft.replyTo.preview}
                </p>
                <IconButton
                  label="Cancel reply"
                  icon={<X />}
                  iconSize="sm"
                  onClick={() => {
                    store.editDraft(id, { replyTo: null });
                    textareaRef.current?.focus();
                  }}
                />
              </div>
            )
          }
          tools={
            chat.isGroupChat &&
            !missing && (
              <ResponderPicker
                participants={participants}
                chosenIds={draft.responderIds}
                onChange={(responderIds) => store.editDraft(id, { responderIds })}
              />
            )
          }
        />
      </div>
    </>
  );
}
