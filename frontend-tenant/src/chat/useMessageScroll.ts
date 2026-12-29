import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { Message } from './api';
import type { Turn } from './chatStore';
import { answeringText } from './text';

/** This close to the bottom, the reader follows the conversation. */
const NEAR_BOTTOM = 120;
const NEAR_TOP = 80;
const MARGIN = 16;
const MAX_ANNOUNCED = 300;

const answeringTurn = (turn: Turn) => answeringText(turn.responders.map((p) => p.name));

/** Keeps the reader's place while messages are added above and below. Item i of the list shows message i. */
export function useMessageScroll(messages: Message[], turn: Turn | undefined, onNearTop: () => void) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const listRef = useRef<HTMLOListElement>(null);
  const shownRef = useRef<{ messages: Message[]; turn?: Turn; firstTop: number } | null>(null);
  const fromBottomRef = useRef(0);
  const [newAnswerId, setNewAnswerId] = useState<string | null>(null);
  /** For screen readers: only what happens while the chat is open. */
  const [announcements, setAnnouncements] = useState<string[]>([]);

  const topOf = (index: number) => (listRef.current!.children[index] as HTMLElement | undefined)?.offsetTop ?? 0;

  function remember() {
    const el = scrollRef.current!;
    fromBottomRef.current = el.scrollHeight - el.clientHeight - el.scrollTop;
  }

  useLayoutEffect(() => {
    const el = scrollRef.current!;
    const prev = shownRef.current;
    shownRef.current = { messages, turn, firstTop: topOf(0) };
    if (prev) follow(el, prev);
    else el.scrollTop = el.scrollHeight;
    remember();
  }, [messages, turn]);

  function follow(el: HTMLElement, prev: NonNullable<typeof shownRef.current>) {
    const oldFirst = messages.findIndex((m) => m.id === prev.messages[0]?.id);
    if (oldFirst > 0) {
      el.scrollTop += topOf(oldFirst) - prev.firstTop;
      // The button that loaded the first page is gone.
      if (document.activeElement === document.body) el.focus({ preventScroll: true });
    }

    if (turn?.phase === 'sending' && turn !== prev.turn) {
      el.scrollTop = el.scrollHeight;
      setNewAnswerId(null);
      setAnnouncements([answeringTurn(turn)]);
      return;
    }

    const known = new Set(prev.messages.map((m) => m.id));
    const lastKnown = messages.reduce((last, m, i) => (known.has(m.id) ? i : last), -1);
    if (lastKnown === -1 && prev.messages.length > 0) {
      el.scrollTop = el.scrollHeight;
      return;
    }
    const answers = messages.slice(lastKnown + 1).filter((m) => m.role === 'assistant');
    if (answers.length === 0) {
      if (prev.turn !== turn) setAnnouncements([]);
      return;
    }
    // A long answer is read from its beginning.
    if (fromBottomRef.current <= NEAR_BOTTOM) {
      el.scrollTop = Math.max(el.scrollTop, topOf(messages.indexOf(answers[0])) - MARGIN);
    } else {
      setNewAnswerId(answers[0].id);
    }
    setAnnouncements(answers.map((m) => `${m.personaName} answered: ${m.content.slice(0, MAX_ANNOUNCED)}`));
  }

  // A chat opens with a running turn right after its start. Later than the first render, because
  // screen readers only announce changes.
  useEffect(() => {
    if (turn?.phase === 'sending' && messages.length === 0) setAnnouncements([answeringTurn(turn)]);
  }, []);

  // The phone keyboard, the composer and notices change the height.
  useEffect(() => {
    const el = scrollRef.current!;
    const observer = new ResizeObserver(() => {
      if (fromBottomRef.current > NEAR_BOTTOM) return;
      el.scrollTop = el.scrollHeight - el.clientHeight - fromBottomRef.current;
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  const newAnswerTop = () => topOf(messages.findIndex((m) => m.id === newAnswerId)) - MARGIN;

  return {
    scrollRef,
    listRef,
    announcements,
    hasNewAnswer: newAnswerId !== null,
    onScroll() {
      const el = scrollRef.current!;
      remember();
      if (el.scrollTop <= NEAR_TOP) onNearTop();
      if (newAnswerId && newAnswerTop() < el.scrollTop + el.clientHeight - MARGIN * 2) setNewAnswerId(null);
    },
    showNewAnswer() {
      const el = scrollRef.current!;
      const isCalm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
      el.scrollTo({ top: newAnswerTop(), behavior: isCalm ? 'instant' : 'smooth' });
      el.focus({ preventScroll: true });
      setNewAnswerId(null);
    },
  };
}
