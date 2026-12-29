import { type KeyboardEvent, type MouseEvent, type ReactNode, type RefObject, useLayoutEffect } from 'react';
import { ArrowUp } from 'lucide-react';
import { Button } from '../ui/Button';
import { IconButton } from '../ui/IconButton';
import { isTouch } from '../ui/pointer';

interface ComposerProps {
  /** Label and placeholder. */
  label: string;
  value: string;
  onChange: (text: string) => void;
  onSend: () => void;
  readOnly: boolean;
  textareaRef: RefObject<HTMLTextAreaElement | null>;
  /** Replaces the send button while it works. */
  busyLabel?: string;
  /** Above the text, e.g. what it replies to. */
  header?: ReactNode;
  /** Left of the send button. */
  tools?: ReactNode;
  hideHint?: boolean;
}

const TEXT = 'col-start-1 row-start-1 px-4 pt-3 pb-2 whitespace-pre-wrap wrap-anywhere';

export function Composer(props: ComposerProps) {
  const { label, value, onChange, onSend, readOnly, textareaRef, busyLabel, header, tools, hideHint } = props;

  // Browsers put the cursor of a new field before its text, but a draft is continued at its end.
  useLayoutEffect(() => {
    const textarea = textareaRef.current!;
    textarea.setSelectionRange(textarea.value.length, textarea.value.length);
  }, [textareaRef]);

  function send() {
    if (readOnly || !value.trim()) return;
    onSend();
    // From the button back to the text; on touch screens this would open the keyboard.
    if (!isTouch()) textareaRef.current?.focus();
  }

  function handleKeyDown(e: KeyboardEvent) {
    // 229: Safari reports the Enter that ends a composition this way.
    const isComposing = e.nativeEvent.isComposing || e.keyCode === 229;
    if (e.key !== 'Enter' || e.shiftKey || isComposing || isTouch()) return;
    e.preventDefault();
    send();
  }

  /** The whole box looks like the text field, so it also reacts like one. */
  function handleClick(e: MouseEvent) {
    const isOnControl = (e.target as Element).closest('button, fieldset');
    const isSelecting = !window.getSelection()?.isCollapsed;
    if (!isOnControl && !isSelecting) textareaRef.current?.focus();
  }

  return (
    <div
      onClick={handleClick}
      className="cursor-text rounded-lg border border-border-strong bg-surface shadow-card has-[textarea:focus]:border-accent has-[textarea:focus]:ring-3 has-[textarea:focus]:ring-accent-soft"
    >
      {header}
      <div className="grid grid-cols-1 max-h-[min(13rem,40dvh)] overflow-y-auto">
        {/* An invisible copy of the text gives the textarea its height. */}
        <div aria-hidden className={`invisible ${TEXT}`}>
          {`${value}\n`}
        </div>
        <textarea
          ref={textareaRef}
          aria-label={label}
          placeholder={label}
          rows={1}
          value={value}
          readOnly={readOnly}
          onChange={(e) => onChange(e.target.value)}
          onKeyDown={handleKeyDown}
          className={`w-full resize-none overflow-hidden bg-transparent outline-none placeholder-shown:truncate placeholder:truncate ${TEXT}`}
        />
      </div>
      <div className="flex items-center gap-2 px-2 pb-2">
        <div className="flex min-w-0 flex-1 items-center gap-3">
          {tools}
          {/* A container of its own: the hint only shows where the tools leave enough room. */}
          <div className="@container min-w-0 flex-1">
            {!hideHint && (
              <p className="hidden px-2 text-xs text-text-muted md:pointer-fine:@min-[15.5rem]:block">
                Enter to send, Shift+Enter for a new line
              </p>
            )}
          </div>
        </div>
        {busyLabel ? (
          <Button variant="primary" size="sm" loading>
            {busyLabel}
          </Button>
        ) : (
          <IconButton
            label="Send"
            icon={<ArrowUp />}
            variant="primary"
            disabled={readOnly || !value.trim()}
            // Leaves the focus, and with it the phone keyboard, where it is.
            onMouseDown={(e) => e.preventDefault()}
            onClick={send}
          />
        )}
      </div>
    </div>
  );
}
