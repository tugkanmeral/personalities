import React, { useEffect, useLayoutEffect, useRef, useState } from 'react';
import {
  Users,
  Sparkles,
  Plus,
  Trash2,
  Send,
  Sliders,
  FileJson,
  FileText,
  Brain,
  CheckSquare,
  Square,
  Settings,
  Database,
  Cpu,
  AlertCircle,
  CheckCircle2,
  Edit3,
  Copy,
  Layers,
  RotateCw,
  MessageSquare,
  Lock,
  Globe,
  Zap,
  Archive,
  ShieldCheck,
  LayoutDashboard,
  Building2,
  CopyPlus,
  Eye,
} from 'lucide-react';
import { ApiError, apiFetch, apiJson, apiVoid, errorText, isAbortError, isOutcomeUnknown, readApiError } from '@shared/client';
import { canClonePersona, canDeleteFact, canEditPersona } from '@shared/personaAccess';
import {
  CustomFactor,
  FactorCatalog,
  PersonaPackage,
  PlatformArenaAskResponse as ArenaAskResponse,
  PlatformChatMessage as ChatMessage,
  PlatformChatMessagesPageResponse as ChatMessagesPageResponse,
  PlatformChatMessageTurnResponse as ChatMessageTurnResponse,
  PlatformChatSession as ChatSession,
  PlatformChatTurnError as ChatTurnError,
  PlatformPersonaCharacter as PersonaCharacter,
  PlatformPersonaMemoryFact as PersonaMemoryFact,
  SystemStatus,
} from '@shared/types';
import { PlatformAdminPanel } from './admin/PlatformAdminPanel';
import { FormModal } from './admin/shared';
import { TenantAdminPanel } from './admin/TenantAdminPanel';
import { defaultTab, TabId, visibleTabs } from './auth/access';
import { AuthProvider, useAuth } from './auth/AuthContext';
import { AuthSplash, LoginPage } from './auth/LoginPage';
import { LabelsField } from './components/LabelsField';
import { ReadOnlyBadge } from './components/ReadOnlyBadge';
import { TenantSwitcher } from './components/TenantSwitcher';
import { Notice, NoticeToast } from './components/ui';
import { UserMenu } from './components/UserMenu';
import { Dashboard } from './Dashboard';

const CHAT_MESSAGES_PAGE_SIZE = 10;

/** Tailwind's xl: from here on the memory panel fits beside the chat; below it covers the chat. */
const WIDE_SCREEN_QUERY = '(min-width: 80rem)';

/** Pauses before looking again for a turn whose answer got lost; the server may still be working on it. */
const LOST_TURN_RECHECK_DELAYS_MS = [5_000, 15_000, 30_000, 60_000];
const LOST_TURN_CHECK_TIMEOUT_MS = 15_000;

/** A chat turn that was sent without an answer coming back. */
interface LostTurn {
  sessionId: string;
  /** Number of messages in the chat before the turn. */
  countBefore: number;
  isPartOfTurn: (message: ChatMessage) => boolean;
  onStored?: () => void;
  texts: { checking: string; stored: string; missing: string; unknown: string };
}

interface ChatDraft {
  text: string;
  replyTo: ChatMessage | null;
}

const EMPTY_CHAT_DRAFT: ChatDraft = { text: '', replyTo: null };

const TABS: Record<TabId, { label: string; icon: React.ReactNode }> = {
  dashboard: { label: 'Dashboard', icon: <LayoutDashboard className="w-4 h-4" /> },
  arena: { label: 'Multi-Persona Arena', icon: <Sparkles className="w-4 h-4" /> },
  chat: { label: 'Persona Chat (1:1 & Group)', icon: <MessageSquare className="w-4 h-4" /> },
  studio: { label: 'Persona Studio', icon: <Sliders className="w-4 h-4" /> },
  'tenant-admin': { label: 'Workspace Admin', icon: <Building2 className="w-4 h-4" /> },
  'platform-admin': { label: 'Platform Admin', icon: <Globe className="w-4 h-4" /> },
};

/** Avatars shown in the chat header before the rest is summed up as "+N". */
const MAX_HEADER_AVATARS = 4;

const panelToggleClass = (open: boolean) =>
  `flex items-center gap-1.5 px-3 py-2 rounded-lg text-xs font-medium border transition ${
    open
      ? 'bg-indigo-600/20 border-indigo-500/50 text-indigo-200'
      : 'bg-slate-950 border-slate-800 text-slate-300 hover:text-white'
  }`;

/** Whether two states of the Studio form hold the same input; the live preview fills the compiled fields on its own. */
function hasSameInput(a: PersonaCharacter, b: PersonaCharacter): boolean {
  const input = (p: PersonaCharacter) =>
    JSON.stringify({ ...p, synthesizedProfile: undefined, compiledSystemPromptMd: undefined });
  return a === b || input(a) === input(b);
}

const EMOJI_OPTIONS = ['🏍️', '🎀', '📰', '👩‍💻', '👨‍🔬', '🎨', '🧒', '👵', '🚀', '🎸', '📚', '💼'];

const DEFAULT_NEW_PERSONA: PersonaCharacter = {
  name: '',
  avatarEmoji: '🧑',
  summaryTagline: '',
  labels: [],
  demographics: {
    age: 30,
    gender: 'Male',
    country: 'United States',
    city: 'Austin',
    growingUpEnvironment: 'Metropolitan / Urban Center',
    maritalStatus: 'Single',
  },
  socioEconomic: {
    childhoodFinancialStatus: 'Standard Middle Class (Balanced)',
    currentFinancialStatus: 'Financially Comfortable / Upper-Middle Income',
    educationLevel: "Bachelor's Degree",
    educationField: 'Computer / Software / Electrical Engineering',
    profession: 'Software Engineer',
    financialAttitude: 'Value-for-Money & Functionality Focused (Analytical Consumer)',
  },
  bigFive: {
    openness: 75,
    conscientiousness: 70,
    extraversion: 50,
    agreeableness: 60,
    neuroticism: 35,
  },
  valuesAndInterests: {
    interests: ['Embedded Systems & Technology'],
    dislikes: [],
    coreMotivation: 'Acquiring Knowledge, Technology, and Competence',
    decisionStyle: 'Analytical, Data-Driven, and Engineering-Minded',
    speechStyleNote: '',
  },
  customFactors: [],
};

const PRESET_QUESTIONS = [
  {
    label: '🏍️ News Preference (Football vs MotoGP vs Technology)',
    question:
      'Do you follow football news, MotoGP news, or technology news the most? What is your priority order?',
    options: ['Technology news', 'MotoGP news', 'Football news'],
  },
  {
    label: '🎀 Favorite Color',
    question: 'What is your favorite color and why do you like it?',
    options: [],
  },
  {
    label: '💰 $10,000 Windfall Decision',
    question:
      'If you unexpectedly received $10,000 to spend or allocate today, which of the following would you choose?',
    options: [
      'Buy high-end tech gear, computing hardware, or motorsport equipment',
      'Put it into a low-risk savings bond, index fund, or gold',
      'Spend it on fun, toys, games, or an immediate vacation',
    ],
  },
];

const GEMINI_MODEL_TIERS = [
  {
    id: 'gemini-3-flash-preview',
    name: 'Gemini 3 Flash Preview',
    tierBadge: 'High Quality • Higher Cost',
    badgeClass: 'bg-purple-500/20 text-purple-300 border-purple-500/40',
    description:
      'Highest reasoning depth, nuanced persona consistency, and complex group-chat awareness (higher token cost).',
  },
  {
    id: 'gemini-3.5-flash-lite',
    name: 'Gemini 3.5 Flash-Lite',
    tierBadge: 'Balanced • Reliable',
    badgeClass: 'bg-indigo-500/20 text-indigo-300 border-indigo-500/40',
    description:
      'Strong balance of persona fidelity, low latency, and moderate cost for everyday Arena & Chat sessions.',
  },
  {
    id: 'gemini-3.1-flash-lite',
    name: 'Gemini 3.1 Flash-Lite',
    tierBadge: 'Best Price / Performance',
    badgeClass: 'bg-emerald-500/20 text-emerald-300 border-emerald-500/40',
    description:
      'Lowest cost and fastest response speed (~700ms). Ideal for long chats, rapid iteration, and avoiding 503 spikes.',
  },
];

export function App() {
  return (
    <AuthProvider>
      <AuthGate />
    </AuthProvider>
  );
}

function AuthGate() {
  const { status, workspaceKey, notice, clearNotice } = useAuth();
  if (status === 'loading' || status === 'unavailable') return <AuthSplash />;
  if (status === 'anonymous') return <LoginPage />;
  return (
    <>
      {/* The key is the reset mechanism: another user or tenant gets a fresh Workspace without any old state. */}
      <Workspace key={workspaceKey} />
      {notice && (
        <div className="fixed top-20 inset-x-0 mx-auto z-50 max-w-md w-full px-4">
          <NoticeToast notice={notice} onDismiss={clearNotice} />
        </div>
      )}
    </>
  );
}

function Workspace() {
  const { hasPermission, isPlatformContext, user } = useAuth();
  const canConfigureLlm = hasPermission('system:llm-config');
  const canReadPersonas = hasPermission('personas:read');
  const canWritePersonas = hasPermission('personas:write');
  // How a persona is compiled is the platform's know-how: tenants only see the factors they enter.
  const canInspectPersonas = hasPermission('personas:inspect');
  const [notice, setNotice] = useState<Notice | null>(null);
  const tabs = visibleTabs(hasPermission, isPlatformContext);
  const [requestedTab, setActiveTab] = useState<TabId | null>(null);
  const activeTab = requestedTab && tabs.includes(requestedTab) ? requestedTab : defaultTab(tabs);
  const hasPersonaPool = activeTab === 'arena' || activeTab === 'chat' || activeTab === 'studio';
  const [personas, setPersonas] = useState<PersonaCharacter[]>([]);
  const [personasLoaded, setPersonasLoaded] = useState(false);
  const personasSeqRef = useRef(0);
  const personaLoadsRef = useRef(0);
  const [personaToDelete, setPersonaToDelete] = useState<PersonaCharacter | null>(null);
  const [selectedPersonaIds, setSelectedPersonaIds] = useState<string[]>([]);
  const [labelFilter, setLabelFilter] = useState<string>('');
  const [catalog, setCatalog] = useState<FactorCatalog | null>(null);
  const [status, setStatus] = useState<SystemStatus | null>(null);
  const [statusFailed, setStatusFailed] = useState(false);

  // LLM Provider & Model State
  const [provider, setProvider] = useState<'Gemini' | 'Ollama'>('Ollama');
  const [geminiModel, setGeminiModel] = useState<string>(
    () => localStorage.getItem('personalab_gemini_model') || 'gemini-3.5-flash-lite'
  );
  const [ollamaModel, setOllamaModel] = useState('hf.co/inclusionAI/Ling-3.0-tiny-GGUF:Q4_K_M');
  const [apiKeyOverride, setApiKeyOverride] = useState('');
  const [showSettingsModal, setShowSettingsModal] = useState(false);

  // Arena State
  const [question, setQuestion] = useState('');
  const [options, setOptions] = useState<string[]>([]);
  const [newOptionInput, setNewOptionInput] = useState('');
  const [arenaLoading, setArenaLoading] = useState(false);
  const [retryingPersonaIds, setRetryingPersonaIds] = useState<string[]>([]);
  const [arenaResponse, setArenaResponse] = useState<ArenaAskResponse | null>(null);
  const [inspectedPersona, setInspectedPersona] = useState<PersonaCharacter | null>(null);

  // Chat State (1-on-1 & Group Chat + Memory & Privacy Inspector)
  const [chatSessions, setChatSessions] = useState<ChatSession[]>([]);
  const [activeChatSession, setActiveChatSession] = useState<ChatSession | null>(null);
  const [loadingChatSession, setLoadingChatSession] = useState(false);
  const [loadingOlderMessages, setLoadingOlderMessages] = useState(false);
  // Composer content per chat id, so a draft or reply target can never end up in another chat.
  const [chatDrafts, setChatDrafts] = useState<Record<string, ChatDraft>>({});
  const [chatSending, setChatSending] = useState(false);
  const [startingChat, setStartingChat] = useState(false);
  const startingChatRef = useRef(false);
  const [compactingMemory, setCompactingMemory] = useState(false);
  const [targetResponderIds, setTargetResponderIds] = useState<string[]>([]);
  const [showMemoryInspector, setShowMemoryInspector] = useState(() => window.matchMedia(WIDE_SCREEN_QUERY).matches);
  // Small screens only: the persona pool and the chat list lie over the content instead of beside it.
  const [poolOpen, setPoolOpen] = useState(false);
  const [chatListOpen, setChatListOpen] = useState(false);
  const [recentMemoryBanner, setRecentMemoryBanner] = useState<PersonaMemoryFact[]>([]);
  const [chatToastWarnings, setChatToastWarnings] = useState<ChatTurnError[]>([]);
  const chatEndRef = useRef<HTMLDivElement | null>(null);
  const messagesContainerRef = useRef<HTMLDivElement | null>(null);
  const activeChatSessionRef = useRef<ChatSession | null>(null);
  const pendingScrollModeRef = useRef<'instant-bottom' | 'smooth-bottom' | null>(null);
  const prependScrollSnapshotRef = useRef<{ prevScrollHeight: number; prevScrollTop: number } | null>(null);
  const loadingOlderMessagesRef = useRef(false);
  const justCreatedSessionIdRef = useRef<string | null>(null);
  const chatLoadSeqRef = useRef(0);
  const pendingChatIdRef = useRef<string | null>(null);
  const chatSessionsRef = useRef<ChatSession[]>(chatSessions);
  chatSessionsRef.current = chatSessions;
  // Answers that were still on their way must not bring a deleted chat back.
  const deletedChatIdsRef = useRef(new Set<string>());
  /** The turn being looked for per chat id; a newer turn in the same chat ends the search. */
  const lostTurnsRef = useRef(new Map<string, LostTurn>());
  // Chats the server refused to continue because a participant is not visible any more.
  const [unavailableSessionIds, setUnavailableSessionIds] = useState<ReadonlySet<string>>(new Set());
  const { text: chatInput, replyTo: replyToMessage } =
    chatDrafts[activeChatSession?.id ?? ''] ?? EMPTY_CHAT_DRAFT;

  // Studio State
  const [editingPersona, setEditingPersona] = useState<PersonaCharacter>(DEFAULT_NEW_PERSONA);
  const [previewTab, setPreviewTab] = useState<'md' | 'json' | 'psych'>('md');
  const [interestInput, setInterestInput] = useState('');
  const [dislikeInput, setDislikeInput] = useState('');
  const editingPersonaRef = useRef(editingPersona);
  editingPersonaRef.current = editingPersona;
  // A new object per opening, so a late answer can tell whether the user has moved on.
  const openedRef = useRef({ persona: editingPersona });
  const [savingPersona, setSavingPersona] = useState(false);
  const savingPersonaRef = useRef(false);
  const [saveMessage, setSaveMessage] = useState<string | null>(null);
  const [cloningPersonaId, setCloningPersonaId] = useState<string | null>(null);
  const cloningRef = useRef(false);
  // undefined after a failed load: labels can then be typed instead.
  const [packages, setPackages] = useState<PersonaPackage[] | null | undefined>(null);
  const canEditCurrent = canEditPersona(hasPermission, editingPersona);
  const canCloneCurrent = canClonePersona(hasPermission, editingPersona);
  // A global persona gets its labels from the packages; a tenant persona has free group labels.
  const picksPackages = isPlatformContext && hasPermission('packages:publish');

  const missingFrom = (session: ChatSession) =>
    personasLoaded
      ? session.participants.filter((part) => !personas.some((p) => p.id === part.personaId))
      : [];
  const isBlocked = (session: ChatSession) =>
    missingFrom(session).length > 0 || unavailableSessionIds.has(session.id);
  const missingParticipants = activeChatSession ? missingFrom(activeChatSession) : [];
  const chatUnavailable = !!activeChatSession && isBlocked(activeChatSession);

  useEffect(() => {
    const controller = new AbortController();
    loadInitialData(controller.signal);
    return () => {
      controller.abort();
      // A later check would run in the session or tenant that comes next.
      lostTurnsRef.current.clear();
    };
  }, []);

  useEffect(() => {
    const query = window.matchMedia(WIDE_SCREEN_QUERY);
    const onChange = () => setShowMemoryInspector(query.matches);
    query.addEventListener('change', onChange);
    return () => query.removeEventListener('change', onChange);
  }, []);

  useEffect(() => {
    setPoolOpen(false);
    setChatListOpen(false);
  }, [activeTab]);

  async function reportFailure(res: Response, fallback: string) {
    const { message } = await readApiError(res);
    setNotice({ kind: 'error', text: `${fallback} ${message}` });
  }

  function reportError(err: unknown, fallback: string) {
    // Aborted requests belong to a session, tenant or view the user has already left.
    if (isAbortError(err)) return;
    console.error(fallback, err);
    setNotice({ kind: 'error', text: `${fallback} ${errorText(err)}` });
  }

  // The LLM is configured centrally; only callers allowed to override it may name a provider, model or key.
  function llmOverrides() {
    return canConfigureLlm
      ? {
          provider,
          model: provider === 'Gemini' ? geminiModel : ollamaModel,
          apiKeyOverride: apiKeyOverride || undefined,
        }
      : {};
  }

  /** Shows a persona in the Studio form, replacing whatever is in it. */
  function openPersona(persona: PersonaCharacter) {
    openedRef.current = { persona };
    setEditingPersona(persona);
  }

  /** Returns null when a newer load has replaced this one, or without the permission to list personas. */
  async function loadPersonas(signal?: AbortSignal): Promise<PersonaCharacter[] | null> {
    if (!canReadPersonas) return null;
    const seq = ++personasSeqRef.current;
    personaLoadsRef.current++;
    let list: PersonaCharacter[];
    try {
      list = await apiJson<PersonaCharacter[]>('/api/personas', { signal });
    } finally {
      personaLoadsRef.current--;
    }
    if (seq !== personasSeqRef.current) return null;
    const visibleIds = new Set(list.map((p) => p.id));
    setPersonas(list);
    setPersonasLoaded(true);
    setSelectedPersonaIds((prev) =>
      prev.every((id) => visibleIds.has(id)) ? prev : prev.filter((id) => visibleIds.has(id))
    );
    // Keeps a chat blocked only while one of its personas is still missing.
    setUnavailableSessionIds((prev) => {
      const blocked = [...prev].filter((sessionId) =>
        chatSessionsRef.current
          .find((s) => s.id === sessionId)
          ?.participantPersonaIds.some((id) => !visibleIds.has(id))
      );
      return blocked.length === prev.size ? prev : new Set(blocked);
    });
    // The Studio must not keep showing a package persona that has left the workspace.
    const shown = editingPersonaRef.current;
    if (shown.id && shown.isReadOnly !== false && !visibleIds.has(shown.id)) openPersona(firstPersonaToEdit(list));
    return list;
  }

  function firstPersonaToEdit(list: PersonaCharacter[]): PersonaCharacter {
    return list.find((p) => canEditPersona(hasPermission, p)) ?? list[0] ?? DEFAULT_NEW_PERSONA;
  }

  // Follow-up reload after an action that already succeeded: its failure must not look like the action failed.
  async function refreshPersonas() {
    try {
      await loadPersonas();
    } catch (err) {
      reportError(err, 'Could not refresh the persona list.');
    }
  }

  /** A manager may have switched packages meanwhile, which can block a chat or release it. */
  async function recheckPersonas() {
    // Without the list only the server can tell, so the next message has to find out.
    if (!canReadPersonas) setUnavailableSessionIds(new Set());
    else if (personaLoadsRef.current === 0) await refreshPersonas();
  }

  async function loadStatus(signal: AbortSignal) {
    if (!canConfigureLlm) return;
    let st: SystemStatus;
    try {
      st = await apiJson<SystemStatus>('/api/status', { signal });
    } catch (err) {
      if (!isAbortError(err)) setStatusFailed(true);
      throw err;
    }
    setStatus(st);
    if (st.defaultProvider === 'Gemini' || st.defaultProvider === 'Ollama') {
      setProvider(st.defaultProvider);
    }
    if (st.ollamaDefaultModel) setOllamaModel(st.ollamaDefaultModel);
    if (
      st.ollamaAvailableModels &&
      st.ollamaAvailableModels.length > 0 &&
      (!st.ollamaDefaultModel || !st.ollamaAvailableModels.includes(st.ollamaDefaultModel))
    ) {
      setOllamaModel(st.ollamaAvailableModels[0]);
    }
    if (st.geminiDefaultModel && !localStorage.getItem('personalab_gemini_model')) {
      setGeminiModel(st.geminiDefaultModel);
    }
  }

  async function loadCatalog(signal: AbortSignal) {
    if (!canWritePersonas) return;
    setCatalog(await apiJson<FactorCatalog>('/api/factors/catalog', { signal }));
  }

  async function loadInitialPersonas(signal: AbortSignal) {
    const list = await loadPersonas(signal);
    if (!list || list.length === 0) return;
    setSelectedPersonaIds((prev) => (prev.length === 0 ? list.map((p) => p.id!) : prev));
    if (editingPersonaRef.current === DEFAULT_NEW_PERSONA) openPersona(firstPersonaToEdit(list));
  }

  async function loadInitialData(signal: AbortSignal) {
    // Independent loads: one failure must not discard the others.
    const results = await Promise.allSettled([
      loadStatus(signal),
      loadCatalog(signal),
      loadInitialPersonas(signal),
    ]);
    const failed = results.find((r) => r.status === 'rejected' && !isAbortError(r.reason));
    if (failed?.status === 'rejected') reportError(failed.reason, 'Could not load all workspace data.');
  }

  // Load lightweight session list and the latest 10 messages of the active chat when entering Chat tab
  useEffect(() => {
    if (activeTab !== 'chat') return;
    enterChatPage();
    recheckPersonas();
  }, [activeTab]);

  // Synchronously position scroll container before browser paint:
  // - preserve exact visual offset when prepending older pages
  // - open at the bottom showing the latest message when entering or switching chats
  // - smoothly scroll to the bottom when new messages arrive
  useLayoutEffect(() => {
    if (activeTab !== 'chat') return;
    const container = messagesContainerRef.current;
    if (!container) return;

    if (prependScrollSnapshotRef.current) {
      const { prevScrollHeight, prevScrollTop } = prependScrollSnapshotRef.current;
      const heightDelta = container.scrollHeight - prevScrollHeight;
      container.scrollTop = prevScrollTop + heightDelta;
      prependScrollSnapshotRef.current = null;
      return;
    }

    if (pendingScrollModeRef.current === 'instant-bottom') {
      container.scrollTop = container.scrollHeight;
      pendingScrollModeRef.current = null;
      requestAnimationFrame(() => {
        if (messagesContainerRef.current) {
          messagesContainerRef.current.scrollTop = messagesContainerRef.current.scrollHeight;
        }
      });
    } else if (pendingScrollModeRef.current === 'smooth-bottom') {
      pendingScrollModeRef.current = null;
      container.scrollTo({ top: container.scrollHeight, behavior: 'smooth' });
    }
  }, [
    activeTab,
    activeChatSession?.id,
    activeChatSession?.messages.length,
    loadingChatSession,
    loadingOlderMessages,
  ]);

  // Live preview compilation (only active while in the Studio tab)
  useEffect(() => {
    if (activeTab !== 'studio') return;
    // A read-only persona already carries its compiled prompt.
    if (!canInspectPersonas || !canEditCurrent) return;

    const controller = new AbortController();
    const timer = setTimeout(async () => {
      try {
        const res = await apiFetch('/api/personas/preview-compile', {
          method: 'POST',
          body: editingPersona,
          signal: controller.signal,
        });
        if (res.ok) {
          const compiled: PersonaCharacter = await res.json();
          // The form has moved on: this result may belong to another persona.
          if (controller.signal.aborted) return;
          setEditingPersona((prev) => ({
            ...prev,
            synthesizedProfile: compiled.synthesizedProfile,
            compiledSystemPromptMd: compiled.compiledSystemPromptMd,
          }));
        }
      } catch {
        // ignore preview error
      }
    }, 250);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [
    activeTab,
    canInspectPersonas,
    canEditCurrent,
    editingPersona.name,
    editingPersona.avatarEmoji,
    editingPersona.demographics,
    editingPersona.socioEconomic,
    editingPersona.bigFive,
    editingPersona.valuesAndInterests,
    editingPersona.customFactors,
  ]);

  // Reloaded on every visit, because packages are edited in another tab of this page.
  useEffect(() => {
    if (activeTab !== 'studio' || !picksPackages) return;
    const controller = new AbortController();
    apiJson<PersonaPackage[]>('/api/packages', { signal: controller.signal })
      .then(setPackages)
      .catch((err) => {
        if (isAbortError(err)) return;
        setPackages(undefined);
        reportError(err, 'Could not load the packages.');
      });
    return () => controller.abort();
  }, [activeTab, picksPackages]);

  function toggleSelectPersona(id: string) {
    setSelectedPersonaIds((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]
    );
  }

  async function handleAskArena(e?: React.FormEvent) {
    if (e) e.preventDefault();
    if (!question.trim() || selectedPersonaIds.length === 0) return;

    setArenaLoading(true);
    try {
      const res = await apiFetch('/api/arena/ask', {
        method: 'POST',
        body: {
          personaIds: selectedPersonaIds,
          question,
          options,
          ...llmOverrides(),
        },
      });

      if (res.ok) {
        const data: ArenaAskResponse = await res.json();
        setArenaResponse(data);
      } else {
        await reportFailure(res, 'Could not get answers.');
        // A selected persona has left the workspace since the list was loaded.
        if (res.status === 404) await refreshPersonas();
      }
    } catch (err) {
      reportError(err, 'Could not get answers.');
    } finally {
      setArenaLoading(false);
    }
  }

  async function handleRetryPersona(personaId: string) {
    if (!arenaResponse) return;
    const activeQuestion = arenaResponse.question || question;
    const activeOptions = arenaResponse.options ?? options;
    if (!activeQuestion.trim()) return;

    setRetryingPersonaIds((prev) => (prev.includes(personaId) ? prev : [...prev, personaId]));
    try {
      const res = await apiFetch('/api/arena/ask', {
        method: 'POST',
        body: {
          personaIds: [personaId],
          question: activeQuestion,
          options: activeOptions,
          ...llmOverrides(),
        },
      });

      if (res.ok) {
        const data: ArenaAskResponse = await res.json();
        const updatedResult = data.results.find((r) => r.personaId === personaId) || data.results[0];
        if (updatedResult) {
          setArenaResponse((prev) =>
            prev
              ? {
                  ...prev,
                  results: prev.results.map((r) =>
                    r.personaId === personaId ? updatedResult : r
                  ),
                }
              : prev
          );
        }
      } else {
        await reportFailure(res, 'Could not retry this persona.');
      }
    } catch (err) {
      reportError(err, 'Could not retry this persona.');
    } finally {
      setRetryingPersonaIds((prev) => prev.filter((id) => id !== personaId));
    }
  }

  async function handleSavePersona() {
    if (!canEditCurrent || savingPersonaRef.current) return;
    if (!editingPersona.name.trim()) {
      alert('Please enter a name for the persona.');
      return;
    }

    const sent = editingPersona;
    const opened = openedRef.current;
    savingPersonaRef.current = true;
    setSavingPersona(true);
    setSaveMessage(null);
    try {
      const res = await apiFetch('/api/personas', { method: 'POST', body: sent });

      if (res.ok) {
        const saved: PersonaCharacter = await res.json();
        const stillOpen = openedRef.current === opened;
        const reopenedAs = openedRef.current.persona;
        setEditingPersona((prev) => {
          if (stillOpen) {
            if (hasSameInput(prev, sent)) return saved;
            // Edited while saving: keep the edits, but take the id, so that the next save updates this persona.
            const { id, scope, isReadOnly, createdAtUtc, updatedAtUtc } = saved;
            return { ...prev, id, scope, isReadOnly, createdAtUtc, updatedAtUtc };
          }
          // Closed and opened again from the old list: without edits it has to show what was saved.
          return prev.id === saved.id && hasSameInput(prev, reopenedAs) ? saved : prev;
        });

        await refreshPersonas();
        if (saved.id) {
          const savedId = saved.id;
          setSelectedPersonaIds((prev) => (prev.includes(savedId) ? prev : [...prev, savedId]));
        }
        setSaveMessage(
          stillOpen
            ? 'Persona saved successfully!'
            : `${saved.name} was saved successfully!`
        );
        setTimeout(() => setSaveMessage(null), 3500);
      } else {
        await reportFailure(res, 'Could not save the persona.');
      }
    } catch (err) {
      reportError(err, 'Could not save the persona.');
    } finally {
      savingPersonaRef.current = false;
      setSavingPersona(false);
    }
  }

  async function handleClonePersona(id: string) {
    if (cloningRef.current) return;
    const opened = openedRef.current;
    const shown = editingPersona;
    cloningRef.current = true;
    setCloningPersonaId(id);
    try {
      const clone = await apiJson<PersonaCharacter>(`/api/personas/${id}/clone`, { method: 'POST' });
      await refreshPersonas();
      const text = 'Cloned. This copy belongs to your workspace and starts without memories.';
      // Another persona or new edits in the Studio by now: opening the copy would throw them away.
      if (openedRef.current === opened && hasSameInput(editingPersonaRef.current, shown)) {
        openPersona(clone);
        setPoolOpen(false);
        setActiveTab('studio');
        setNotice({ kind: 'success', text });
      } else {
        setNotice({ kind: 'success', text: `${text} Open it from the Persona Pool.` });
      }
    } catch (err) {
      reportError(err, 'Could not clone the persona.');
    } finally {
      cloningRef.current = false;
      setCloningPersonaId(null);
    }
  }

  /** Throws when the server refuses; the confirmation dialog shows the reason. */
  async function handleDeletePersona(id: string) {
    await apiVoid(`/api/personas/${id}`, { method: 'DELETE' });
    setPersonas((prev) => prev.filter((p) => p.id !== id));
    setSelectedPersonaIds((prev) => prev.filter((x) => x !== id));
  }

  // ================= PERSONA CHAT (1-ON-1 & GROUP CHAT) HANDLERS =================

  function updateChatDraft(sessionId: string, update: (prev: ChatDraft) => ChatDraft) {
    setChatDrafts((prev) => ({ ...prev, [sessionId]: update(prev[sessionId] ?? EMPTY_CHAT_DRAFT) }));
  }

  function setChatInput(text: string) {
    if (activeChatSession) updateChatDraft(activeChatSession.id, (prev) => ({ ...prev, text }));
  }

  function setReplyToMessage(replyTo: ChatMessage | null) {
    if (activeChatSession) updateChatDraft(activeChatSession.id, (prev) => ({ ...prev, replyTo }));
  }

  function toSessionSummary(sess: ChatSession): ChatSession {
    const total = messageCountOf(sess);
    return {
      ...sess,
      messages: [],
      totalMessagesCount: total,
      messagesStartIndex: total,
      hasMoreMessages: total > 0,
      contextMetrics: {
        ...sess.contextMetrics,
        totalMessageCount: total,
      },
    };
  }

  function mergeTurnIntoActiveSession(prev: ChatSession, data: ChatMessageTurnResponse): ChatSession {
    const existingIds = new Set(prev.messages.map((m) => m.id));
    const freshValidMessages = (data.newMessages || []).filter(
      (m) => !m.hasError && !m.content?.startsWith('[LLM Connection Error') && !existingIds.has(m.id)
    );
    const mergedMessages = [...prev.messages, ...freshValidMessages];
    const totalCount =
      data.session.totalMessagesCount ??
      data.session.contextMetrics?.totalMessageCount ??
      Math.max((prev.messagesStartIndex ?? 0) + mergedMessages.length, mergedMessages.length);
    const startIndex = prev.messages.length === 0 ? 0 : (prev.messagesStartIndex ?? 0);

    return {
      ...data.session,
      messages: mergedMessages,
      messagesStartIndex: startIndex,
      hasMoreMessages: startIndex > 0,
      totalMessagesCount: totalCount,
      contextMetrics: {
        ...data.session.contextMetrics,
        totalMessageCount: totalCount,
      },
    };
  }

  /** Applies a turn; a slow reply for a chat the user has left only updates the session list. */
  function applyTurn(data: ChatMessageTurnResponse) {
    if (deletedChatIdsRef.current.has(data.session.id)) return false;
    const isActive = activeChatSessionRef.current?.id === data.session.id;
    if (isActive) {
      pendingScrollModeRef.current = 'smooth-bottom';
      setActiveChatSession((prev) => {
        if (!prev || prev.id !== data.session.id) return prev;
        const next = mergeTurnIntoActiveSession(prev, data);
        activeChatSessionRef.current = next;
        return next;
      });
    }
    setChatSessions((prev) => [
      toSessionSummary(data.session),
      ...prev.filter((s) => s.id !== data.session.id),
    ]);
    return isActive;
  }

  async function enterChatPage() {
    const loadSeq = chatLoadSeqRef.current;
    try {
      const res = await apiFetch('/api/chat/sessions');
      if (!res.ok) {
        await reportFailure(res, 'Could not load your chats.');
        return;
      }
      const sessions = ((await res.json()) as ChatSession[]).filter((s) => !deletedChatIdsRef.current.has(s.id));
      setChatSessions(sessions);

      if (justCreatedSessionIdRef.current) {
        justCreatedSessionIdRef.current = null;
        pendingScrollModeRef.current = 'instant-bottom';
        return;
      }

      // The user opened a chat while the list was loading: keep that choice.
      if (loadSeq !== chatLoadSeqRef.current) return;

      const currentId = activeChatSessionRef.current?.id;
      const targetId =
        currentId && sessions.some((s) => s.id === currentId)
          ? currentId
          : sessions[0]?.id;

      if (targetId) {
        await loadChatSessionLatest(targetId);
      } else {
        activeChatSessionRef.current = null;
        setActiveChatSession(null);
      }
    } catch (err) {
      reportError(err, 'Could not load your chats.');
    }
  }

  function messageCountOf(sess: ChatSession): number {
    return sess.totalMessagesCount ?? sess.contextMetrics?.totalMessageCount ?? sess.messages.length;
  }

  function showChatSession(detail: ChatSession) {
    pendingScrollModeRef.current = 'instant-bottom';
    activeChatSessionRef.current = detail;
    setActiveChatSession(detail);
    updateSessionSummary(detail);
  }

  function updateSessionSummary(detail: ChatSession) {
    setChatSessions((prev) =>
      prev.some((s) => s.id === detail.id)
        ? prev.map((s) => (s.id === detail.id ? toSessionSummary(detail) : s))
        : [toSessionSummary(detail), ...prev]
    );
  }

  async function loadChatSessionLatest(sessionId: string) {
    const loadSeq = ++chatLoadSeqRef.current;
    pendingChatIdRef.current = sessionId;
    loadingOlderMessagesRef.current = false;
    setLoadingOlderMessages(false);
    prependScrollSnapshotRef.current = null;
    setLoadingChatSession(true);

    try {
      const res = await apiFetch(`/api/chat/sessions/${sessionId}?limit=${CHAT_MESSAGES_PAGE_SIZE}`);
      if (loadSeq !== chatLoadSeqRef.current) return;
      if (res.ok) {
        const detail: ChatSession = await res.json();
        if (loadSeq !== chatLoadSeqRef.current) return;
        showChatSession(detail);
      } else {
        await reportFailure(res, 'Could not open the chat.');
      }
    } catch (err) {
      if (loadSeq === chatLoadSeqRef.current) reportError(err, 'Could not open the chat.');
    } finally {
      if (loadSeq === chatLoadSeqRef.current) {
        pendingChatIdRef.current = null;
        setLoadingChatSession(false);
      }
    }
  }

  async function loadOlderChatMessages() {
    const current = activeChatSessionRef.current;
    if (!current || !current.hasMoreMessages || loadingOlderMessagesRef.current || loadingChatSession) {
      return;
    }

    const sessionId = current.id;
    const beforeIndex = current.messagesStartIndex ?? 0;
    if (beforeIndex <= 0) {
      return;
    }

    const oldestMsgId = current.messages[0]?.id;
    loadingOlderMessagesRef.current = true;
    setLoadingOlderMessages(true);

    try {
      const params = new URLSearchParams({
        limit: String(CHAT_MESSAGES_PAGE_SIZE),
        beforeIndex: String(beforeIndex),
      });
      if (oldestMsgId) {
        params.set('beforeMessageId', oldestMsgId);
      }

      const res = await apiFetch(`/api/chat/sessions/${sessionId}/messages?${params.toString()}`);
      if (res.ok) {
        const page: ChatMessagesPageResponse = await res.json();
        if (activeChatSessionRef.current?.id !== sessionId) {
          return;
        }

        const container = messagesContainerRef.current;
        if (container) {
          prependScrollSnapshotRef.current = {
            prevScrollHeight: container.scrollHeight,
            prevScrollTop: container.scrollTop,
          };
        }

        setActiveChatSession((prev) => {
          if (!prev || prev.id !== sessionId) return prev;
          const existingIds = new Set(prev.messages.map((m) => m.id));
          const olderUnique = (page.messages || []).filter((m) => !existingIds.has(m.id));
          const next: ChatSession = {
            ...prev,
            messages: [...olderUnique, ...prev.messages],
            messagesStartIndex: page.startIndex,
            hasMoreMessages: page.hasMore,
            totalMessagesCount: page.totalCount,
            contextMetrics: {
              ...prev.contextMetrics,
              totalMessageCount: page.totalCount,
            },
          };
          activeChatSessionRef.current = next;
          return next;
        });
      }
    } catch (err) {
      if (!isAbortError(err)) console.error('Failed to load older chat messages:', err);
    } finally {
      loadingOlderMessagesRef.current = false;
      setLoadingOlderMessages(false);
    }
  }

  function handleMessagesScroll(e: React.UIEvent<HTMLDivElement>) {
    if (pendingScrollModeRef.current || loadingChatSession || loadingOlderMessagesRef.current) {
      return;
    }
    const el = e.currentTarget;
    if (el.scrollTop <= 80 && activeChatSessionRef.current?.hasMoreMessages) {
      loadOlderChatMessages();
    }
  }

  async function handleStartChatSession(customPersonaIds?: string[]) {
    const ids = customPersonaIds && customPersonaIds.length > 0 ? customPersonaIds : selectedPersonaIds;
    if (ids.length === 0) {
      alert('Please select at least one persona from the left sidebar to start a chat.');
      return;
    }
    if (startingChatRef.current) return;

    startingChatRef.current = true;
    setStartingChat(true);
    try {
      const res = await apiFetch('/api/chat/sessions', { method: 'POST', body: { personaIds: ids } });

      if (res.ok) {
        const created: ChatSession = await res.json();
        // A chat that is still loading must not replace the new one.
        chatLoadSeqRef.current++;
        pendingChatIdRef.current = null;
        setLoadingChatSession(false);
        justCreatedSessionIdRef.current = created.id;
        pendingScrollModeRef.current = 'instant-bottom';
        activeChatSessionRef.current = created;
        setChatSessions((prev) => [
          toSessionSummary(created),
          ...prev.filter((s) => s.id !== created.id),
        ]);
        setActiveChatSession(created);
        setTargetResponderIds([]);
        setRecentMemoryBanner([]);
        setPoolOpen(false);
        setChatListOpen(false);
        setActiveTab('chat');
      } else {
        await reportFailure(res, 'Could not start the chat.');
        if (res.status === 404) await refreshPersonas();
      }
    } catch (err) {
      reportError(err, 'Could not start the chat.');
    } finally {
      startingChatRef.current = false;
      setStartingChat(false);
    }
  }

  /** For notices: the user may be looking at another chat or tab by now. */
  function chatName(sessionId: string): string {
    const title = chatSessionsRef.current.find((s) => s.id === sessionId)?.title;
    return title ? `"${title.length > 60 ? `${title.slice(0, 60)}…` : title}"` : 'The chat';
  }

  /** Handles the answers after which the chat itself needs attention; false leaves the error to the caller. */
  async function handleChatRejection(error: ApiError, sessionId: string, outcome: string): Promise<boolean> {
    // The user has deleted this chat meanwhile, so there is nothing left to report.
    if (deletedChatIdsRef.current.has(sessionId)) return true;
    if (error.status !== 409) return false;
    if (error.code === 'persona_unavailable') {
      setUnavailableSessionIds((prev) => new Set(prev).add(sessionId));
      await refreshPersonas();
      return true;
    }
    if (error.code === 'session_conflict') {
      setNotice({ kind: 'error', chatId: sessionId, text: `${chatName(sessionId)} was changed by another request at the same time. ${outcome}` });
      // Another chat the user has opened meanwhile stays open; this one is loaded fresh when it is opened again.
      const shownId = pendingChatIdRef.current ?? activeChatSessionRef.current?.id;
      if (shownId === sessionId) await loadChatSessionLatest(sessionId);
      return true;
    }
    return false;
  }

  /** For a new message in the chat: what was said about the previous one would invite sending it twice. */
  function forgetLastTurnProblem(sessionId: string) {
    lostTurnsRef.current.delete(sessionId);
    setNotice((prev) => (prev?.chatId === sessionId ? null : prev));
  }

  function showChatFailure(title: string, err: unknown) {
    setChatToastWarnings([
      {
        personaId: 'system',
        personaName: title,
        avatarEmoji: '⚠️',
        provider,
        model: provider === 'Gemini' ? geminiModel : ollamaModel,
        errorMessage: errorText(err),
      },
    ]);
  }

  /** Looks once for a turn whose answer got lost and shows the chat as it is on the server. Never sends anything again. */
  async function findLostTurn(turn: LostTurn): Promise<'stored' | 'missing' | 'unknown' | 'dropped'> {
    const { sessionId } = turn;
    const isDropped = () => lostTurnsRef.current.get(sessionId) !== turn || deletedChatIdsRef.current.has(sessionId);
    try {
      // The user's message comes first in a turn, followed by one reply per persona.
      const participants = chatSessionsRef.current.find((s) => s.id === sessionId)?.participants.length ?? 0;
      const detail = await apiJson<ChatSession>(
        `/api/chat/sessions/${sessionId}?limit=${CHAT_MESSAGES_PAGE_SIZE + participants}`,
        { signal: AbortSignal.timeout(LOST_TURN_CHECK_TIMEOUT_MS) }
      );
      if (isDropped()) return 'dropped';

      const startIndex = detail.messagesStartIndex ?? 0;
      const stored = detail.messages.some((m, i) => startIndex + i >= turn.countBefore && turn.isPartOfTurn(m));
      const shown = activeChatSessionRef.current;
      if (shown?.id === sessionId && pendingChatIdRef.current === null) {
        if (messageCountOf(detail) !== messageCountOf(shown)) showChatSession(detail);
      } else {
        updateSessionSummary(detail);
      }
      if (!stored) return 'missing';

      lostTurnsRef.current.delete(sessionId);
      turn.onStored?.();
      await refreshPersonas(); // the turn may have added memories
      return 'stored';
    } catch (err) {
      return isAbortError(err) || isDropped() ? 'dropped' : 'unknown';
    }
  }

  /** Resolves after the first look; the later ones run in the background. */
  async function trackLostTurn(turn: LostTurn) {
    const { sessionId, texts } = turn;
    if (deletedChatIdsRef.current.has(sessionId)) return;
    lostTurnsRef.current.set(sessionId, turn);
    const say = (kind: Notice['kind'], text: string) =>
      setNotice({ kind, chatId: sessionId, text: `The server did not answer (${chatName(sessionId)}). ${text}` });

    say('error', texts.checking);
    const first = await findLostTurn(turn);
    if (first === 'dropped') return;
    say(first === 'stored' ? 'success' : 'error', texts[first]);
    if (first === 'stored') return;

    void (async () => {
      for (const delay of LOST_TURN_RECHECK_DELAYS_MS) {
        await new Promise((resolve) => setTimeout(resolve, delay));
        if (lostTurnsRef.current.get(sessionId) !== turn) return;
        const result = await findLostTurn(turn);
        if (result === 'stored') say('success', texts.stored);
        if (result === 'stored' || result === 'dropped') return;
      }
      if (lostTurnsRef.current.get(sessionId) === turn) lostTurnsRef.current.delete(sessionId);
    })();
  }

  async function handleSendChatMessage(e?: React.FormEvent) {
    if (e) e.preventDefault();
    if (!activeChatSession || chatSending || chatUnavailable) return;
    if (!chatInput.trim() && !replyToMessage) return;

    const sessionId = activeChatSession.id;
    const messageContent = chatInput.trim();
    const previousReplyTarget = replyToMessage;
    const targetMsgId = replyToMessage?.id;
    const countBefore = messageCountOf(activeChatSession);
    forgetLastTurnProblem(sessionId);
    // Goes back to the chat it was written in, whichever chat is open by then; newer content wins.
    const restoreDraft = () =>
      updateChatDraft(sessionId, (prev) => ({
        text: prev.text || messageContent,
        replyTo: prev.replyTo ?? previousReplyTarget,
      }));
    updateChatDraft(sessionId, () => EMPTY_CHAT_DRAFT);
    setChatSending(true);
    setRecentMemoryBanner([]);
    setChatToastWarnings([]);

    try {
      const res = await apiFetch(`/api/chat/sessions/${sessionId}/messages`, {
        method: 'POST',
        body: {
          content: messageContent,
          replyToMessageId: targetMsgId,
          targetPersonaIds: targetResponderIds.length > 0 ? targetResponderIds : undefined,
          ...llmOverrides(),
        },
      });

      if (res.ok) {
        const data: ChatMessageTurnResponse = await res.json();
        const isActive = applyTurn(data);

        if (data.errors && data.errors.length > 0 && !deletedChatIdsRef.current.has(sessionId)) {
          setChatToastWarnings(data.errors);
          // If no persona succeeded, restore the user's draft so they can retry immediately
          if (!data.newMessages || data.newMessages.length === 0) {
            restoreDraft();
          }
        }

        if (data.newlyLearnedFacts && data.newlyLearnedFacts.length > 0) {
          if (isActive) setRecentMemoryBanner(data.newlyLearnedFacts);
          await refreshPersonas();
        }
      } else {
        throw await readApiError(res);
      }
    } catch (err) {
      if (isAbortError(err)) return;
      console.error('Failed to send chat message:', err);
      restoreDraft();
      if (isOutcomeUnknown(err)) {
        await trackLostTurn({
          sessionId,
          countBefore,
          isPartOfTurn: messageContent
            ? (m) => m.role === 'user' && m.content === messageContent
            : (m) => m.role !== 'user' && m.replyToMessageId === targetMsgId,
          // Only the draft that was sent; anything typed since then stays.
          onStored: () =>
            updateChatDraft(sessionId, (prev) =>
              prev.text.trim() === messageContent && prev.replyTo?.id === targetMsgId ? EMPTY_CHAT_DRAFT : prev
            ),
          texts: {
            checking: 'Checking whether your message was saved…',
            stored: 'Your message was saved all the same.',
            missing:
              'Your message is not in the chat yet, but it may still be on its way. The text is kept in the input box; check the chat before you send it again.',
            unknown:
              'Your message may have been saved or not. The text is kept in the input box; check the chat before you send it again.',
          },
        });
        return;
      }
      const handled =
        err instanceof ApiError &&
        (await handleChatRejection(
          err,
          sessionId,
          "Your message was not sent. The text is kept in that chat's input box."
        ));
      if (!handled) showChatFailure('Message not sent', err);
    } finally {
      setChatSending(false);
    }
  }

  async function handleTriggerPersonaReplyToMessage(
    targetMsg: ChatMessage,
    responderPersonaIds: string[]
  ) {
    if (!activeChatSession || chatSending || chatUnavailable || responderPersonaIds.length === 0) return;

    const sessionId = activeChatSession.id;
    const countBefore = messageCountOf(activeChatSession);
    forgetLastTurnProblem(sessionId);
    setChatSending(true);
    setRecentMemoryBanner([]);
    setChatToastWarnings([]);

    try {
      const res = await apiFetch(`/api/chat/sessions/${sessionId}/messages`, {
        method: 'POST',
        body: {
          content: '',
          replyToMessageId: targetMsg.id,
          targetPersonaIds: responderPersonaIds,
          ...llmOverrides(),
        },
      });

      if (res.ok) {
        const data: ChatMessageTurnResponse = await res.json();
        const isActive = applyTurn(data);

        if (data.errors && data.errors.length > 0 && !deletedChatIdsRef.current.has(sessionId)) {
          setChatToastWarnings(data.errors);
        }

        if (data.newlyLearnedFacts && data.newlyLearnedFacts.length > 0) {
          if (isActive) setRecentMemoryBanner(data.newlyLearnedFacts);
          await refreshPersonas();
        }
      } else {
        throw await readApiError(res);
      }
    } catch (err) {
      if (isAbortError(err)) return;
      console.error('Failed to trigger persona-to-persona reply:', err);
      if (isOutcomeUnknown(err)) {
        await trackLostTurn({
          sessionId,
          countBefore,
          isPartOfTurn: (m) => m.role !== 'user' && m.replyToMessageId === targetMsg.id,
          texts: {
            checking: 'Checking whether the reply was saved…',
            stored: 'The reply was saved all the same.',
            missing: 'The reply is not in the chat yet, but it may still be on its way. Check the chat before you ask again.',
            unknown: 'The reply may have been saved or not. Check the chat before you ask again.',
          },
        });
        return;
      }
      const handled =
        err instanceof ApiError &&
        (await handleChatRejection(err, sessionId, 'No reply was requested. Please try again.'));
      if (!handled) showChatFailure('No reply received', err);
    } finally {
      setChatSending(false);
    }
  }

  async function handleCompactSession() {
    if (!activeChatSession || compactingMemory || chatUnavailable) return;
    const sessionId = activeChatSession.id;
    setCompactingMemory(true);
    try {
      const res = await apiFetch(`/api/chat/sessions/${sessionId}/compact`, {
        method: 'POST',
        body: llmOverrides(),
      });

      if (res.ok) {
        const updated: ChatSession = await res.json();
        setActiveChatSession((prev) => {
          // The user moved to another chat meanwhile: only the session list below changes.
          if (!prev || prev.id !== updated.id) return prev;
          const next: ChatSession = {
            ...updated,
            messages: prev.messages,
            messagesStartIndex: prev.messagesStartIndex,
            hasMoreMessages: prev.hasMoreMessages,
            totalMessagesCount: updated.totalMessagesCount ?? prev.totalMessagesCount,
          };
          activeChatSessionRef.current = next;
          return next;
        });
        setChatSessions((prev) =>
          prev.map((s) => (s.id === updated.id ? toSessionSummary(updated) : s))
        );
      } else {
        const error = await readApiError(res);
        const handled = await handleChatRejection(error, sessionId, 'The memory was not compacted. Please try again.');
        if (!handled) reportError(error, 'Could not compact the chat memory.');
      }
    } catch (err) {
      reportError(err, 'Could not compact the chat memory.');
    } finally {
      setCompactingMemory(false);
    }
  }

  async function handleDeleteChatSession(sessionId: string) {
    try {
      const res = await apiFetch(`/api/chat/sessions/${sessionId}`, { method: 'DELETE' });
      if (res.ok) {
        deletedChatIdsRef.current.add(sessionId);
        // Read the refs: the user may have opened another chat while the request was running.
        const remaining = chatSessionsRef.current.filter((s) => s.id !== sessionId);
        setChatSessions((prev) => prev.filter((s) => s.id !== sessionId));
        const shownId = pendingChatIdRef.current ?? activeChatSessionRef.current?.id;
        if (shownId === sessionId) {
          if (remaining.length > 0) {
            await loadChatSessionLatest(remaining[0].id);
          } else {
            // Also drops a load of the deleted chat that is still running.
            chatLoadSeqRef.current++;
            pendingChatIdRef.current = null;
            setLoadingChatSession(false);
            activeChatSessionRef.current = null;
            setActiveChatSession(null);
          }
        }
      } else {
        await reportFailure(res, 'Could not delete the chat.');
      }
    } catch (err) {
      reportError(err, 'Could not delete the chat.');
    }
  }

  async function handleDeletePersonaMemoryFact(personaId: string, factId: string) {
    try {
      const res = await apiFetch(`/api/personas/${personaId}/memories/${factId}`, { method: 'DELETE' });
      // 404: a teammate has already deleted it.
      if (res.ok || res.status === 404) {
        setPersonas((prev) =>
          prev.map((p) =>
            p.id === personaId
              ? {
                  ...p,
                  memoryFacts: (p.memoryFacts || []).filter((f) => f.id !== factId),
                }
              : p
          )
        );
      } else {
        await reportFailure(res, 'Could not delete the memory.');
      }
    } catch (err) {
      reportError(err, 'Could not delete the memory.');
    }
  }

  function toggleTargetResponder(personaId: string) {
    setTargetResponderIds((prev) =>
      prev.includes(personaId)
        ? prev.filter((id) => id !== personaId)
        : [...prev, personaId]
    );
  }

  function handleAgeChange(newAge: number) {
    const isChild = newAge < 18;
    setEditingPersona((prev) => ({
      ...prev,
      demographics: {
        ...prev.demographics,
        age: newAge,
        maritalStatus: isChild ? 'Child / Single' : prev.demographics.maritalStatus,
      },
      socioEconomic: {
        ...prev.socioEconomic,
        currentFinancialStatus: isChild
          ? 'Dependent on Family (Child / Student)'
          : prev.socioEconomic.currentFinancialStatus,
        financialAttitude: isChild
          ? 'No Concept of Money Yet (Child)'
          : prev.socioEconomic.financialAttitude,
      },
    }));
  }

  function addCustomFactorFromTemplate(tplIndex: number) {
    if (!catalog) return;
    const tpl = catalog.extensibleFactorTemplates[tplIndex];
    if (!tpl) return;

    const newFactor: CustomFactor = {
      id: Math.random().toString(36).substring(2, 9),
      category: tpl.category,
      key: tpl.key,
      label: tpl.label,
      value: tpl.suggestedOptions[0] || '',
      influenceDescription: tpl.defaultInfluenceHint,
    };

    setEditingPersona((prev) => ({
      ...prev,
      customFactors: [...prev.customFactors, newFactor],
    }));
  }

  function addBlankCustomFactor() {
    const newFactor: CustomFactor = {
      id: Math.random().toString(36).substring(2, 9),
      category: 'Custom Factor',
      key: `custom_${Date.now()}`,
      label: '',
      value: '',
      influenceDescription: '',
    };
    setEditingPersona((prev) => ({
      ...prev,
      customFactors: [...prev.customFactors, newFactor],
    }));
  }

  return (
    // The minimum height lets the page scroll on short screens (a phone in landscape) instead of hiding the composer.
    <div className="h-dvh min-h-[34rem] overflow-hidden bg-slate-950 text-slate-100 flex flex-col">
      {/* TOP HEADER */}
      <header className="border-b border-slate-800 bg-slate-900/80 backdrop-blur sticky top-0 z-30 px-6 max-sm:px-4 py-3.5 max-sm:py-2.5 flex flex-wrap items-center justify-between gap-4 max-sm:gap-2.5">
        <div className="flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-gradient-to-br from-indigo-500 to-purple-600 flex items-center justify-center shadow-lg shadow-indigo-500/20">
            <Brain className="w-6 h-6 text-white" />
          </div>
          <div>
            <h1 className="text-lg font-bold tracking-tight flex items-center gap-2">
              PersonaLab
              {canInspectPersonas && (
                <span className="max-sm:hidden text-xs font-medium px-2 py-0.5 rounded-full bg-indigo-500/20 text-indigo-300 border border-indigo-500/30">
                  Hybrid JSON + MD Engine
                </span>
              )}
            </h1>
            <p className="max-sm:hidden text-xs text-slate-400">
              Synthetic Persona Builder & Multi-Agent Decision Arena{canInspectPersonas && ' (.NET + MongoDB)'}
            </p>
          </div>
        </div>

        {/* CENTER: TAB SWITCHER */}
        <div
          className={`flex items-center max-w-full overflow-x-auto bg-slate-950 p-1 rounded-xl border border-slate-800 ${
            // With the operator controls the header needs two rows; the tabs take the second one.
            canConfigureLlm ? 'order-last min-[2300px]:order-none' : 'max-sm:order-last'
          }`}
        >
          {tabs.map((tab) => (
            <button
              key={tab}
              onClick={() => setActiveTab(tab)}
              className={`flex items-center gap-2 px-3 py-2 rounded-lg text-sm font-medium whitespace-nowrap transition ${
                activeTab === tab ? 'bg-indigo-600 text-white shadow' : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              {TABS[tab].icon}
              {TABS[tab].label}
            </button>
          ))}
        </div>

        {/* RIGHT: STATUS & LLM ENGINE SELECTOR */}
        <div className="flex max-xl:flex-wrap items-center max-xl:justify-end gap-3 max-w-full max-xl:ml-auto">
          {/* Infrastructure state and the LLM choice are for the platform operator only. */}
          {canConfigureLlm && (
            <>
              {/* MongoDB Status Badge */}
              <div
                title={
                  status?.mongoConnected
                    ? `Connected to MongoDB${status.databaseName ? ` (${status.databaseName})` : ''}`
                    : status
                    ? 'MongoDB unavailable'
                    : statusFailed
                    ? 'The server did not report the database state'
                    : 'Waiting for the server'
                }
                className={`flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs border ${
                  status?.mongoConnected
                    ? 'bg-emerald-500/10 border-emerald-500/30 text-emerald-300'
                    : status
                    ? 'bg-amber-500/10 border-amber-500/30 text-amber-300'
                    : 'bg-slate-800/60 border-slate-700 text-slate-400'
                }`}
              >
                <Database className="w-3.5 h-3.5" />
                <span className="max-sm:sr-only">
                  {status?.mongoConnected
                    ? 'MongoDB Active'
                    : status
                    ? 'Database Offline'
                    : statusFailed
                    ? 'Database Unknown'
                    : 'Checking Database…'}
                </span>
              </div>

              {/* LLM Provider Selector */}
              <div className="flex items-center bg-slate-950 rounded-lg border border-slate-800 p-1 text-xs">
                <button
                  onClick={() => setProvider('Gemini')}
                  className={`px-2.5 py-1 rounded-md font-medium transition ${
                    provider === 'Gemini'
                      ? 'bg-indigo-600 text-white'
                      : 'text-slate-400 hover:text-slate-200'
                  }`}
                >
                  Google Gemini
                </button>
                <button
                  onClick={() => setProvider('Ollama')}
                  className={`px-2.5 py-1 rounded-md font-medium transition ${
                    provider === 'Ollama'
                      ? 'bg-indigo-600 text-white'
                      : 'text-slate-400 hover:text-slate-200'
                  }`}
                >
                  Local Ollama
                </button>
              </div>

              <button
                onClick={() => setShowSettingsModal(true)}
                className="p-2 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300 border border-slate-700 transition"
                title="LLM Model & API Key Settings"
              >
                <Settings className="w-4 h-4" />
              </button>
            </>
          )}

          <TenantSwitcher />
          <UserMenu />
        </div>
      </header>

      {/* SMALL SCREENS: OPEN THE PERSONA POOL AND THE CHAT LIST */}
      {hasPersonaPool && (
        <div className="lg:hidden shrink-0 flex gap-2 px-4 py-2 border-b border-slate-800 bg-slate-900/60">
          <button
            type="button"
            aria-expanded={poolOpen}
            onClick={() => setPoolOpen((prev) => !prev)}
            className={panelToggleClass(poolOpen)}
          >
            <Users className="w-3.5 h-3.5" />
            {activeTab === 'studio' ? 'Personas' : `Personas (${selectedPersonaIds.length} selected)`}
          </button>
          {activeTab === 'chat' && (
            <button
              type="button"
              aria-expanded={chatListOpen}
              onClick={() => {
                setPoolOpen(false);
                setChatListOpen((prev) => !prev);
              }}
              className={`md:hidden ${panelToggleClass(chatListOpen)}`}
            >
              <MessageSquare className="w-3.5 h-3.5" />
              Chats ({chatSessions.length})
            </button>
          )}
        </div>
      )}

      {/* MAIN CONTENT */}
      <div className="relative flex-1 min-h-0 flex overflow-hidden">
        {poolOpen && (
          <div className="lg:hidden absolute inset-0 z-10 bg-black/60" onClick={() => setPoolOpen(false)} />
        )}

        {/* LEFT SIDEBAR: PERSONA POOL */}
        {hasPersonaPool && (
        <aside
          className={`${
            poolOpen ? 'flex' : 'hidden lg:flex'
          } flex-col shrink-0 w-80 max-w-[88%] min-h-0 max-lg:absolute max-lg:inset-y-0 max-lg:left-0 max-lg:z-20 border-r border-slate-800 bg-slate-900 lg:bg-slate-900/40 wrap-anywhere`}
        >
          <div className="p-4 border-b border-slate-800 flex items-center justify-between">
            <div className="flex items-center gap-2">
              <Users className="w-4 h-4 text-indigo-400" />
              <span className="font-semibold text-sm">
                Persona Pool ({labelFilter ? `${personas.filter((p) => p.labels?.includes(labelFilter)).length}/` : ''}{personas.length})
              </span>
            </div>
            {canWritePersonas && (
              <button
                onClick={() => {
                  openPersona({
                    ...DEFAULT_NEW_PERSONA,
                    id: undefined,
                    name: 'New Persona',
                  });
                  setPoolOpen(false);
                  setActiveTab('studio');
                }}
                className="flex items-center gap-1 text-xs bg-indigo-600 hover:bg-indigo-500 text-white px-2.5 py-1.5 rounded-lg font-medium transition"
              >
                <Plus className="w-3.5 h-3.5" />
                New Persona
              </button>
            )}
          </div>

          {Array.from(new Set(personas.flatMap((p) => p.labels ?? []))).length > 0 && (
            <div className="px-4 py-2 border-b border-slate-800 flex items-center gap-2">
              <span className="text-[11px] text-slate-400 shrink-0">Group:</span>
              <select
                value={labelFilter}
                onChange={(e) => setLabelFilter(e.target.value)}
                className="flex-1 min-w-0 text-xs bg-slate-800 border border-slate-700 rounded-md px-2 py-1 text-slate-200"
              >
                <option value="">All personas</option>
                {Array.from(new Set(personas.flatMap((p) => p.labels ?? [])))
                  .sort()
                  .map((label) => (
                    <option key={label} value={label}>
                      {label}
                    </option>
                  ))}
              </select>
            </div>
          )}

          {(activeTab === 'arena' || activeTab === 'chat') && (
            <div className="px-4 py-2.5 bg-slate-900/90 border-b border-slate-800 space-y-2">
              <div className="flex items-center justify-between text-xs text-slate-400">
                <span>
                  {activeTab === 'chat'
                    ? `Selected for Chat (${selectedPersonaIds.length}):`
                    : 'Selected for Arena:'}
                </span>
                <button
                  onClick={() =>
                    setSelectedPersonaIds((() => {
                      const visibleIds = personas
                        .filter((p) => !labelFilter || p.labels?.includes(labelFilter))
                        .map((p) => p.id!);
                      return visibleIds.every((id) => selectedPersonaIds.includes(id))
                        ? selectedPersonaIds.filter((id) => !visibleIds.includes(id))
                        : Array.from(new Set([...selectedPersonaIds, ...visibleIds]));
                    })())
                  }
                  className="text-indigo-400 hover:underline"
                >
                  {(() => {
                    const visibleIds = personas
                      .filter((p) => !labelFilter || p.labels?.includes(labelFilter))
                      .map((p) => p.id!);
                    return visibleIds.length > 0 && visibleIds.every((id) => selectedPersonaIds.includes(id))
                      ? 'Clear All'
                      : 'Select All';
                  })()}
                </button>
              </div>

              {activeTab === 'chat' && (
                <button
                  onClick={() => handleStartChatSession()}
                  disabled={startingChat || selectedPersonaIds.length === 0}
                  className="w-full flex items-center justify-center gap-2 px-3 py-2 rounded-xl bg-emerald-600 hover:bg-emerald-500 disabled:opacity-40 text-xs font-semibold text-white shadow transition"
                >
                  <MessageSquare className="w-3.5 h-3.5" />
                  {selectedPersonaIds.length <= 1
                    ? 'Start Private 1-on-1 Chat'
                    : `Start Group Chat (${selectedPersonaIds.length} Personas)`}
                </button>
              )}
            </div>
          )}

          <div className="flex-1 min-h-0 overflow-y-auto p-3 space-y-2.5">
            {!canReadPersonas && (
              <p className="p-3 text-xs text-slate-500">Your account cannot list personas. Contact your workspace manager.</p>
            )}
            {personasLoaded && personas.length === 0 && (
              <div className="p-3 space-y-2.5 text-xs text-slate-400">
                {isPlatformContext ? (
                  <p>No personas yet. Create the first one.</p>
                ) : hasPermission('packages:toggle') ? (
                  <>
                    <p>No personas yet. Switch on a persona package to make its personas available to your workspace.</p>
                    <button
                      type="button"
                      onClick={() => setActiveTab('tenant-admin')}
                      className="px-3 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-500 text-xs font-semibold text-white transition"
                    >
                      Choose Packages
                    </button>
                  </>
                ) : (
                  <p>No personas are available yet. Ask your workspace manager.</p>
                )}
              </div>
            )}
            {personas.filter((p) => !labelFilter || p.labels?.includes(labelFilter)).map((p) => {
              const isSelected = p.id ? selectedPersonaIds.includes(p.id) : false;
              const isEditing = activeTab === 'studio' && editingPersona.id === p.id;
              const canEdit = canEditPersona(hasPermission, p);
              const memoryCount = p.memoryFacts?.length || 0;
              const secretCount = (p.memoryFacts || []).filter((f) => f.isConfidential).length;

              return (
                <div
                  key={p.id}
                  className={`rounded-xl border p-3 transition cursor-pointer ${
                    isEditing
                      ? 'bg-indigo-950/50 border-indigo-500'
                      : isSelected && (activeTab === 'arena' || activeTab === 'chat')
                      ? 'bg-slate-900 border-indigo-500/50'
                      : 'bg-slate-900/40 border-slate-800 hover:border-slate-700'
                  }`}
                  onClick={() => {
                    if ((activeTab === 'arena' || activeTab === 'chat') && p.id) {
                      toggleSelectPersona(p.id);
                    } else {
                      openPersona(p);
                      setPoolOpen(false);
                    }
                  }}
                >
                  <div className="flex items-start justify-between gap-2">
                    <div className="flex items-center gap-2.5 min-w-0">
                      {(activeTab === 'arena' || activeTab === 'chat') && (
                        <div className="text-indigo-400">
                          {isSelected ? (
                            <CheckSquare className="w-4 h-4" />
                          ) : (
                            <Square className="w-4 h-4 text-slate-600" />
                          )}
                        </div>
                      )}
                      <span className="text-2xl">{p.avatarEmoji}</span>
                      <div className="min-w-0">
                        <h3 className="font-semibold text-sm text-slate-100">{p.name}</h3>
                        <p className="text-xs text-slate-400 line-clamp-1">
                          {p.demographics.age}yo • {p.demographics.city}
                        </p>
                      </div>
                    </div>

                    <div className="flex items-center gap-1" onClick={(e) => e.stopPropagation()}>
                      {p.id && hasPermission('chat:use') && (
                        <button
                          onClick={() => handleStartChatSession([p.id!])}
                          disabled={startingChat}
                          title={`Start 1-on-1 Chat with ${p.name}`}
                          className="p-1.5 rounded-lg disabled:opacity-40 hover:bg-indigo-950/80 text-indigo-400 hover:text-indigo-200"
                        >
                          <MessageSquare className="w-3.5 h-3.5" />
                        </button>
                      )}
                      {canWritePersonas && (
                        <button
                          onClick={() => {
                            openPersona(p);
                            setPoolOpen(false);
                            setActiveTab('studio');
                          }}
                          title={canEdit ? 'Edit Persona Factors' : 'View package persona'}
                          className="p-1.5 rounded-lg hover:bg-slate-800 text-slate-400 hover:text-slate-200"
                        >
                          {canEdit ? <Edit3 className="w-3.5 h-3.5" /> : <Eye className="w-3.5 h-3.5" />}
                        </button>
                      )}
                      {canClonePersona(hasPermission, p) && (
                        <button
                          onClick={() => handleClonePersona(p.id!)}
                          disabled={cloningPersonaId !== null}
                          title="Clone to an editable copy"
                          className="p-1.5 rounded-lg hover:bg-slate-800 disabled:opacity-40 text-slate-400 hover:text-slate-200"
                        >
                          <CopyPlus className="w-3.5 h-3.5" />
                        </button>
                      )}
                      {p.id && canEdit && (
                        <button
                          onClick={() => setPersonaToDelete(p)}
                          title="Delete Persona"
                          className="p-1.5 rounded-lg hover:bg-red-950/60 text-slate-500 hover:text-red-400"
                        >
                          <Trash2 className="w-3.5 h-3.5" />
                        </button>
                      )}
                    </div>
                  </div>

                  <p className="mt-2 text-xs text-slate-300 line-clamp-2">{p.summaryTagline}</p>

                  <div className="mt-2.5 flex flex-wrap gap-1">
                    {canWritePersonas && !canEdit && <ReadOnlyBadge canClone={canClonePersona(hasPermission, p)} />}
                    {memoryCount > 0 && (
                      <span className="text-[10px] px-2 py-0.5 rounded-md bg-emerald-500/15 text-emerald-300 border border-emerald-500/30 flex items-center gap-1">
                        <Brain className="w-2.5 h-2.5" />
                        {memoryCount} {memoryCount === 1 ? 'Memory' : 'Memories'}
                        {secretCount > 0 && ` (${secretCount} 🔒)`}
                      </span>
                    )}
                    {p.valuesAndInterests.interests.slice(0, 2).map((tag, idx) => (
                      <span
                        key={idx}
                        className="text-[10px] px-2 py-0.5 rounded-md bg-slate-800 text-slate-300"
                      >
                        {tag}
                      </span>
                    ))}
                    {p.customFactors.length > 0 && (
                      <span className="text-[10px] px-2 py-0.5 rounded-md bg-purple-500/20 text-purple-300">
                        +{p.customFactors.length} Custom
                      </span>
                    )}
                    {(p.labels ?? []).map((label) => (
                      <span
                        key={label}
                        className="text-[10px] px-2 py-0.5 rounded-md bg-sky-500/15 text-sky-300 border border-sky-500/30"
                        title="Persona group label"
                      >
                        #{label}
                      </span>
                    ))}
                  </div>
                </div>
              );
            })}
          </div>
        </aside>
        )}

        {/* RIGHT MAIN AREA */}
        <main className="flex-1 min-w-0 overflow-y-auto">
          {activeTab === null ? (
            <div className="h-full flex items-center justify-center p-8 text-center text-sm text-slate-400">
              Your account has no access to any area. Contact your workspace manager.
            </div>
          ) : activeTab === 'dashboard' ? (
            /* ================= DASHBOARD VIEW (default home) ================= */
            <Dashboard labelFilter={labelFilter} onLabelFilterChange={setLabelFilter} />
          ) : activeTab === 'arena' ? (
            /* ================= ARENA VIEW ================= */
            <div className="max-w-6xl mx-auto p-6 space-y-6">
              {/* Preset Scenario Buttons */}
              <div className="flex flex-wrap items-center gap-2">
                <span className="text-xs font-medium text-slate-400 mr-1">Sample Prompts:</span>
                {PRESET_QUESTIONS.map((preset, i) => (
                  <button
                    key={i}
                    onClick={() => {
                      setQuestion(preset.question);
                      setOptions(preset.options);
                    }}
                    className="text-xs px-3 py-1.5 rounded-full bg-slate-900 hover:bg-slate-800 text-slate-200 border border-slate-800 transition"
                  >
                    {preset.label}
                  </button>
                ))}
              </div>

              {/* Question & Options Form */}
              <form
                onSubmit={handleAskArena}
                className="bg-slate-900/70 border border-slate-800 rounded-2xl p-5 space-y-4 shadow-xl"
              >
                <div>
                  <label className="block text-xs font-semibold uppercase tracking-wider text-slate-400 mb-2">
                    Question or Scenario for Selected Personas
                  </label>
                  <textarea
                    rows={2}
                    value={question}
                    onChange={(e) => setQuestion(e.target.value)}
                    placeholder="e.g., Do you follow football news, MotoGP news, or technology news the most?"
                    className="w-full rounded-xl bg-slate-950 border border-slate-800 px-4 py-3 text-sm text-slate-100 focus:outline-none focus:border-indigo-500"
                  />
                </div>

                {/* Options (Optional) */}
                <div>
                  <label className="block text-xs font-semibold uppercase tracking-wider text-slate-400 mb-2">
                    Presented Options (Optional • Personas Will Rank Them by Priority)
                  </label>
                  <div className="flex flex-wrap gap-2 mb-2">
                    {options.map((opt, idx) => (
                      <span
                        key={idx}
                        className="inline-flex items-center gap-2 px-3 py-1.5 rounded-lg bg-indigo-950/60 border border-indigo-500/40 text-xs text-indigo-200"
                      >
                        <strong className="text-indigo-400">{idx + 1}.</strong> {opt}
                        <button
                          type="button"
                          onClick={() => setOptions(options.filter((_, i) => i !== idx))}
                          className="text-slate-400 hover:text-red-400"
                        >
                          ×
                        </button>
                      </span>
                    ))}
                  </div>
                  <div className="flex max-sm:flex-wrap gap-2">
                    <input
                      type="text"
                      value={newOptionInput}
                      onChange={(e) => setNewOptionInput(e.target.value)}
                      onKeyDown={(e) => {
                        if (e.key === 'Enter') {
                          e.preventDefault();
                          if (newOptionInput.trim()) {
                            setOptions([...options, newOptionInput.trim()]);
                            setNewOptionInput('');
                          }
                        }
                      }}
                      placeholder="Add an option (e.g., Technology news) and press Enter..."
                      className="flex-1 max-sm:basis-full min-w-0 rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-xs text-slate-100 focus:outline-none focus:border-indigo-500"
                    />
                    <button
                      type="button"
                      onClick={() => {
                        if (newOptionInput.trim()) {
                          setOptions([...options, newOptionInput.trim()]);
                          setNewOptionInput('');
                        }
                      }}
                      className="px-3.5 py-2 rounded-xl bg-slate-800 hover:bg-slate-700 text-xs font-medium"
                    >
                      + Add Option
                    </button>
                    {options.length > 0 && (
                      <button
                        type="button"
                        onClick={() => setOptions([])}
                        className="px-3 py-2 rounded-xl bg-slate-900 hover:bg-slate-800 text-xs text-slate-400"
                      >
                        Clear Options
                      </button>
                    )}
                  </div>
                </div>

                <div className="flex max-sm:flex-wrap items-center justify-between gap-3 pt-2 border-t border-slate-800/80">
                  <div className="text-xs text-slate-400 flex max-sm:flex-wrap items-center gap-2 min-w-0">
                    <Cpu className="w-4 h-4 text-indigo-400" />
                    {canConfigureLlm && (
                      <>
                        Active Engine:{' '}
                        <strong className="text-slate-200">
                          {provider} ({provider === 'Gemini' ? geminiModel : ollamaModel})
                        </strong>
                        <span>•</span>
                      </>
                    )}
                    <span>Selected Personas: {selectedPersonaIds.length}</span>
                  </div>

                  <button
                    type="submit"
                    disabled={arenaLoading || selectedPersonaIds.length === 0}
                    className="shrink-0 flex items-center gap-2 px-6 py-2.5 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-sm font-semibold text-white shadow-lg shadow-indigo-600/25 transition"
                  >
                    <Send className="w-4 h-4" />
                    {arenaLoading
                      ? 'Personas Thinking...'
                      : `Ask Selected Personas (${selectedPersonaIds.length})`}
                  </button>
                </div>
              </form>

              {/* RESULT CARDS */}
              {arenaResponse && (
                <div className="space-y-4 wrap-anywhere">
                  <div className="flex max-md:flex-col md:items-center justify-between gap-x-4 gap-y-1">
                    <h2 className="shrink-0 text-base font-bold text-slate-200 flex items-center gap-2">
                      <Sparkles className="w-4 h-4 shrink-0 text-indigo-400" />
                      Persona Responses & Inner Monologue Analysis
                    </h2>
                    <span className="text-xs text-slate-500">
                      Question: "{arenaResponse.question}"
                    </span>
                  </div>

                  <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-5">
                    {arenaResponse.results.map((res) => {
                      const fullPersona = personas.find((p) => p.id === res.personaId);
                      const isError = Boolean(
                        res.hasError ||
                          res.answer?.startsWith('[LLM Connection Error') ||
                          res.warningMessage?.includes('Error:')
                      );
                      const isRetrying = retryingPersonaIds.includes(res.personaId);

                      return (
                        <div
                          key={res.personaId}
                          className={`bg-slate-900/90 border rounded-2xl p-5 flex flex-col justify-between space-y-4 shadow-lg ${
                            isError ? 'border-amber-500/40' : 'border-slate-800'
                          }`}
                        >
                          <div className="space-y-4">
                            {/* Card Header */}
                            <div className="flex items-start justify-between gap-2 pb-3 border-b border-slate-800">
                              <div className="flex items-center gap-3">
                                <span className="text-3xl">{res.avatarEmoji}</span>
                                <div>
                                  <h3 className="font-bold text-slate-100">{res.personaName}</h3>
                                  <p className="text-xs text-slate-400">{res.summaryTagline}</p>
                                </div>
                              </div>
                              {canInspectPersonas && fullPersona && (
                                <button
                                  onClick={() => setInspectedPersona(fullPersona)}
                                  className="text-[11px] px-2.5 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 text-indigo-300 shrink-0"
                                >
                                  View DNA / MD
                                </button>
                              )}
                            </div>

                            {/* First-Person Answer */}
                            <div className="bg-slate-950/90 border border-slate-800/90 rounded-xl p-4">
                              <span className="text-[10px] font-bold uppercase tracking-wider text-indigo-400 block mb-1">
                                Persona Response
                              </span>
                              <p className="text-sm text-slate-100 leading-relaxed whitespace-pre-line">
                                "{res.answer}"
                              </p>
                            </div>

                            {/* Preference Ranking */}
                            {res.preferenceRanking && res.preferenceRanking.length > 0 && (
                              <div>
                                <span className="text-[11px] font-semibold uppercase tracking-wider text-slate-400 block mb-2">
                                  Preference & Priority Ranking
                                </span>
                                <div className="space-y-1.5">
                                  {res.preferenceRanking.map((item, idx) => (
                                    <div
                                      key={idx}
                                      className={`flex items-center gap-2.5 px-3 py-1.5 rounded-lg text-xs ${
                                        idx === 0
                                          ? 'bg-emerald-500/15 border border-emerald-500/40 text-emerald-200 font-semibold'
                                          : idx === 1
                                          ? 'bg-indigo-500/15 border border-indigo-500/30 text-indigo-200'
                                          : 'bg-slate-950 border border-slate-800 text-slate-400'
                                      }`}
                                    >
                                      <span className="w-5 h-5 shrink-0 rounded-full bg-slate-900 flex items-center justify-center text-[11px] font-bold">
                                        {idx + 1}
                                      </span>
                                      <span>{item}</span>
                                    </div>
                                  ))}
                                </div>
                              </div>
                            )}

                            {/* Inner Monologue */}
                            {res.innerMonologue && (
                              <div className="bg-purple-950/20 border border-purple-500/25 rounded-xl p-3.5">
                                <span className="text-[10px] font-bold uppercase tracking-wider text-purple-300 flex items-center gap-1.5 mb-1">
                                  <Brain className="w-3.5 h-3.5" />
                                  Inner Monologue & Psychological Rationale
                                </span>
                                <p className="text-xs text-slate-300 leading-relaxed">
                                  {res.innerMonologue}
                                </p>
                              </div>
                            )}

                            {/* Triggered Factors */}
                            {res.triggeredFactors && res.triggeredFactors.length > 0 && (
                              <div>
                                <span className="text-[10px] font-semibold uppercase tracking-wider text-slate-500 block mb-1.5">
                                  Triggered Persona Factors
                                </span>
                                <div className="flex flex-wrap gap-1.5">
                                  {res.triggeredFactors.map((tf, i) => (
                                    <span
                                      key={i}
                                      className="text-[10px] px-2 py-0.5 rounded-md bg-slate-800 text-slate-300"
                                    >
                                      {tf}
                                    </span>
                                  ))}
                                </div>
                              </div>
                            )}
                          </div>

                          {/* Card Footer */}
                          <div className="pt-3 border-t border-slate-800/80 space-y-2">
                            {res.warningMessage && (
                              <div className="flex items-start gap-1.5 text-[11px] text-amber-300/90 bg-amber-500/10 border border-amber-500/20 rounded-lg p-2">
                                <AlertCircle className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                                <span>{res.warningMessage}</span>
                              </div>
                            )}
                            {isError && (
                              <button
                                type="button"
                                onClick={() => handleRetryPersona(res.personaId)}
                                disabled={isRetrying}
                                className="w-full flex items-center justify-center gap-2 px-3 py-2 rounded-xl bg-amber-500/15 hover:bg-amber-500/25 border border-amber-500/40 disabled:opacity-50 text-xs font-semibold text-amber-200 transition"
                              >
                                <RotateCw
                                  className={`w-3.5 h-3.5 ${isRetrying ? 'animate-spin' : ''}`}
                                />
                                {isRetrying ? 'Retrying Persona...' : 'Retry This Persona'}
                              </button>
                            )}
                            <div className="flex items-center justify-between text-[11px] text-slate-500">
                              <span>{[res.providerUsed, res.modelUsed].filter(Boolean).join(' • ')}</span>
                              <span>{res.durationMs} ms</span>
                            </div>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}
            </div>
          ) : activeTab === 'chat' ? (
            /* ================= PERSONA CHAT VIEW (1-ON-1 & GROUP + MEMORY INSPECTOR) ================= */
            <div className="relative h-full flex overflow-hidden">
              {/* 1. CHAT SESSIONS LIST COLUMN (covers the conversation on small screens) */}
              <div
                className={`${
                  chatListOpen ? 'flex' : 'hidden md:flex'
                } flex-col shrink-0 w-full md:w-72 max-md:absolute max-md:inset-0 max-md:z-10 border-r border-slate-800 bg-slate-950 md:bg-slate-900/30 wrap-anywhere`}
              >
                <div className="p-3.5 border-b border-slate-800 flex items-center justify-between">
                  <div>
                    <h2 className="text-xs font-bold uppercase tracking-wider text-slate-300 flex items-center gap-1.5">
                      <MessageSquare className="w-3.5 h-3.5 text-indigo-400" />
                      Chat Sessions ({chatSessions.length})
                    </h2>
                    <p className="text-[11px] text-slate-500 mt-0.5">
                      1-on-1 & Group Conversations
                    </p>
                  </div>
                  <button
                    onClick={() => handleStartChatSession()}
                    disabled={startingChat || selectedPersonaIds.length === 0}
                    title="Start new chat with selected personas from left pool"
                    className="px-2.5 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-500 disabled:opacity-40 text-xs font-semibold text-white flex items-center gap-1"
                  >
                    <Plus className="w-3.5 h-3.5" />
                    {selectedPersonaIds.length > 1
                      ? `Group (${selectedPersonaIds.length})`
                      : 'New 1:1'}
                  </button>
                </div>

                <div className="flex-1 overflow-y-auto p-2.5 space-y-2">
                  {chatSessions.length === 0 ? (
                    <div className="text-center py-10 px-3 text-xs text-slate-500 space-y-2">
                      <MessageSquare className="w-7 h-7 mx-auto text-slate-700" />
                      <p>
                        No chat sessions yet. Select 1 persona on the left for a private 1-on-1 chat, or 2+ personas for a Group Chat.
                      </p>
                    </div>
                  ) : (
                    chatSessions.map((sess) => {
                      const isActive = activeChatSession?.id === sess.id;
                      const sessionTotalMsgs =
                        sess.totalMessagesCount ??
                        sess.contextMetrics?.totalMessageCount ??
                        sess.messages.length;
                      return (
                        <div
                          key={sess.id}
                          onClick={() => {
                            setTargetResponderIds([]);
                            setRecentMemoryBanner([]);
                            setChatListOpen(false);
                            loadChatSessionLatest(sess.id);
                            if (isBlocked(sess)) recheckPersonas();
                          }}
                          className={`rounded-xl border p-3 cursor-pointer transition ${
                            isActive
                              ? 'bg-indigo-950/60 border-indigo-500/80 shadow'
                              : 'bg-slate-900/40 border-slate-800/80 hover:border-slate-700'
                          }`}
                        >
                          <div className="flex items-start justify-between gap-2">
                            <div className="flex items-center gap-1.5 flex-wrap">
                              <div className="flex -space-x-1">
                                {sess.participants.map((part) => (
                                  <span
                                    key={part.personaId}
                                    className="text-lg inline-block"
                                    title={part.name}
                                  >
                                    {part.avatarEmoji}
                                  </span>
                                ))}
                              </div>
                              <span
                                className={`text-[10px] px-1.5 py-0.5 rounded font-semibold ${
                                  sess.isGroupChat
                                    ? 'bg-purple-500/20 text-purple-300 border border-purple-500/30'
                                    : 'bg-emerald-500/15 text-emerald-300 border border-emerald-500/30'
                                }`}
                              >
                                {sess.isGroupChat
                                  ? `Group (${sess.participants.length})`
                                  : '1-on-1'}
                              </span>
                            </div>

                            <button
                              onClick={(e) => {
                                e.stopPropagation();
                                handleDeleteChatSession(sess.id);
                              }}
                              title="Delete Chat Session"
                              className="p-1 rounded hover:bg-red-950/60 text-slate-500 hover:text-red-400"
                            >
                              <Trash2 className="w-3.5 h-3.5" />
                            </button>
                          </div>

                          <h4 className="text-xs font-semibold text-slate-200 mt-1.5 line-clamp-1">
                            {sess.title}
                          </h4>

                          <p className="text-[11px] text-slate-400 line-clamp-1 mt-0.5">
                            {sess.participants.map((p) => p.name).join(', ')}
                          </p>

                          <div className="mt-2 flex items-center justify-between text-[10px] text-slate-500">
                            <span>
                              {sessionTotalMsgs} msgs •{' '}
                              <strong className="text-slate-300">
                                {(sess.contextMetrics?.sessionTotalTokensSpent || 0).toLocaleString()} tok spent
                              </strong>
                            </span>
                            {sess.contextMetrics?.savedPercentage > 0 && (
                              <span className="text-emerald-400 font-medium flex items-center gap-0.5">
                                <Zap className="w-2.5 h-2.5" />
                                -{sess.contextMetrics.savedPercentage}%
                              </span>
                            )}
                          </div>
                        </div>
                      );
                    })
                  )}
                </div>
              </div>

              {/* 2. CENTER CONVERSATION STREAM & COMPOSER */}
              <div className="flex-1 min-w-0 flex flex-col bg-slate-950 overflow-hidden">
                {!activeChatSession ? (
                  <div className="flex-1 flex flex-col items-center justify-center p-8 text-center max-w-lg mx-auto space-y-4">
                    <div className="w-14 h-14 rounded-2xl bg-indigo-500/15 border border-indigo-500/30 flex items-center justify-center text-indigo-400">
                      <MessageSquare className="w-7 h-7" />
                    </div>
                    <h2 className="text-lg font-bold text-slate-100">
                      Start a 1-on-1 or Group Persona Conversation
                    </h2>
                    <p className="text-xs text-slate-400 leading-relaxed">
                      Select <strong>1 persona</strong> in the left Persona Pool for a private 1-on-1 conversation (where secrets you confide are stored as{' '}
                      <span className="text-amber-300 font-medium">🔒 Confidential 1:1 Memories</span>), or select{' '}
                      <strong>multiple personas</strong> for a Group Chat where personas remember past 1-on-1 chats without revealing confidential memories to the other personas. Memories are shared with everyone in your workspace, so your teammates can see them.
                    </p>
                    <button
                      onClick={() => handleStartChatSession()}
                      disabled={startingChat || selectedPersonaIds.length === 0}
                      className="px-5 py-2.5 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-40 text-xs font-semibold text-white shadow-lg shadow-indigo-600/20 flex items-center gap-2"
                    >
                      <Plus className="w-4 h-4" />
                      {selectedPersonaIds.length <= 1
                        ? 'Start 1-on-1 Chat with Selected Persona'
                        : `Start Group Chat with ${selectedPersonaIds.length} Selected Personas`}
                    </button>
                  </div>
                ) : (
                  <>
                    {/* Chat Room Top Header */}
                    {/* Every line is cut to one row: in a large group this header would otherwise push the composer out of view. */}
                    <div className="shrink-0 px-5 py-3 border-b border-slate-800 bg-slate-900/70 flex flex-wrap items-center justify-between gap-3">
                      <div className="flex items-center gap-3 min-w-0 max-w-full">
                        <div className="flex items-center -space-x-1.5 shrink-0">
                          {activeChatSession.participants.slice(0, MAX_HEADER_AVATARS).map((p) => (
                            <span
                              key={p.personaId}
                              className="text-2xl inline-block"
                              title={p.name}
                            >
                              {p.avatarEmoji}
                            </span>
                          ))}
                          {activeChatSession.participants.length > MAX_HEADER_AVATARS && (
                            <span
                              className="text-[11px] text-slate-400 pl-2.5"
                              title={activeChatSession.participants
                                .slice(MAX_HEADER_AVATARS)
                                .map((p) => p.name)
                                .join(', ')}
                            >
                              +{activeChatSession.participants.length - MAX_HEADER_AVATARS}
                            </span>
                          )}
                        </div>
                        <div className="min-w-0">
                          <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                            <h3
                              className="text-sm font-bold text-slate-100 truncate max-w-full"
                              title={activeChatSession.title}
                            >
                              {activeChatSession.title}
                            </h3>
                            <span
                              title={
                                activeChatSession.isGroupChat
                                  ? 'Personas do not reveal confidential 1:1 memories to each other'
                                  : 'Only you can open this chat'
                              }
                              className={`text-[10px] px-2 py-0.5 rounded-full font-semibold flex items-center gap-1 max-w-full whitespace-nowrap overflow-hidden ${
                                activeChatSession.isGroupChat
                                  ? 'bg-purple-500/20 text-purple-300 border border-purple-500/30'
                                  : 'bg-emerald-500/15 text-emerald-300 border border-emerald-500/30'
                              }`}
                            >
                              {activeChatSession.isGroupChat ? (
                                <>
                                  <ShieldCheck className="w-3 h-3 shrink-0" />
                                  Group Room • 1:1 Secrets Protected
                                </>
                              ) : (
                                <>
                                  <Lock className="w-3 h-3 shrink-0" />
                                  Private 1-on-1 Room
                                </>
                              )}
                            </span>
                          </div>
                          <p
                            className="text-[11px] text-slate-400 truncate"
                            title={activeChatSession.participants.map((p) => p.name).join(', ')}
                          >
                            Participants:{' '}
                            {activeChatSession.participants.map((p) => p.name).join(', ')}
                          </p>
                        </div>
                      </div>

                      <div className="flex items-center gap-2 min-w-0 max-w-full">
                        {/* Cumulative Session Token Spend + Live Optimization Badge */}
                        <div
                          className="min-w-0 overflow-hidden whitespace-nowrap px-3 py-1.5 rounded-xl bg-slate-950 border border-slate-800 text-[11px] flex items-center gap-2.5"
                          title={`Tokens spent in this chat: ${(
                            activeChatSession.contextMetrics?.sessionTotalTokensSpent || 0
                          ).toLocaleString()}. Next context window: ~${
                            activeChatSession.contextMetrics?.estimatedPromptTokens || 0
                          } tokens (${activeChatSession.contextMetrics?.savedPercentage || 0}% saved).`}
                        >
                          <Zap className="w-3.5 h-3.5 text-amber-400 shrink-0" />
                          <span className="text-slate-300">
                            Chat Spent:{' '}
                            <strong className="text-amber-300">
                              {(activeChatSession.contextMetrics?.sessionTotalTokensSpent || 0).toLocaleString()} tok
                            </strong>
                          </span>
                          <span className="text-slate-700">|</span>
                          <span className="text-slate-400">
                            Next Window: <strong>~{activeChatSession.contextMetrics?.estimatedPromptTokens || 0}</strong> tok
                          </span>
                          {activeChatSession.contextMetrics?.savedPercentage > 0 && (
                            <span className="px-1.5 py-0.5 rounded bg-emerald-500/15 text-emerald-300 font-semibold">
                              -{activeChatSession.contextMetrics.savedPercentage}% saved
                            </span>
                          )}
                        </div>

                        <button
                          onClick={() => setShowMemoryInspector((prev) => !prev)}
                          className={`shrink-0 px-3 py-1.5 rounded-xl text-xs font-medium border flex items-center gap-1.5 transition ${
                            showMemoryInspector
                              ? 'bg-indigo-600/20 border-indigo-500/50 text-indigo-200'
                              : 'bg-slate-900 border-slate-800 text-slate-400 hover:text-slate-200'
                          }`}
                        >
                          <Brain className="w-3.5 h-3.5" />
                          Memory & Vaults
                        </button>
                      </div>
                    </div>

                    {/* Newly Learned Memory Notification Banner */}
                    {recentMemoryBanner.length > 0 && (
                      <div className="shrink-0 max-h-24 overflow-y-auto px-5 py-2 bg-indigo-950/60 border-b border-indigo-500/30 flex items-start justify-between gap-2 text-xs">
                        <div className="flex items-center gap-2 text-indigo-200 flex-wrap min-w-0">
                          <Brain className="w-3.5 h-3.5 text-indigo-400 shrink-0" />
                          <span className="font-semibold">New Persona Memory Stored:</span>
                          {recentMemoryBanner.map((fact) => (
                            <span
                              key={fact.id}
                              className={`inline-flex items-center gap-1 px-2 py-0.5 rounded-md text-[11px] ${
                                fact.isConfidential
                                  ? 'bg-amber-500/20 border border-amber-500/40 text-amber-200'
                                  : 'bg-emerald-500/15 border border-emerald-500/30 text-emerald-200'
                              }`}
                            >
                              {fact.isConfidential ? (
                                <Lock className="w-3 h-3 text-amber-300" />
                              ) : (
                                <Globe className="w-3 h-3 text-emerald-300" />
                              )}
                              {fact.fact}
                            </span>
                          ))}
                        </div>
                        <button
                          onClick={() => setRecentMemoryBanner([])}
                          className="text-slate-400 hover:text-white text-xs"
                        >
                          ×
                        </button>
                      </div>
                    )}

                    {/* Messages Scroll Stream */}
                    <div
                      ref={messagesContainerRef}
                      onScroll={handleMessagesScroll}
                      className="flex-1 overflow-y-auto p-5 max-sm:p-3 space-y-4 wrap-anywhere"
                    >
                      {/* Upward Pagination Loader / Older Messages Trigger */}
                      {activeChatSession.hasMoreMessages && (
                        <div className="flex justify-center">
                          <button
                            type="button"
                            onClick={loadOlderChatMessages}
                            disabled={loadingOlderMessages}
                            className="inline-flex items-center gap-2 px-3.5 py-1.5 rounded-full bg-slate-900/90 hover:bg-slate-800 border border-slate-700/80 text-[11px] text-slate-300 disabled:opacity-70 transition"
                          >
                            <RotateCw
                              className={`w-3.5 h-3.5 text-indigo-400 ${
                                loadingOlderMessages ? 'animate-spin' : ''
                              }`}
                            />
                            {loadingOlderMessages
                              ? 'Loading older messages...'
                              : `Load older messages (${activeChatSession.messagesStartIndex ?? 0} earlier)`}
                          </button>
                        </div>
                      )}

                      {/* Rolling Summary Banner at the top of the conversation when earlier turns were compacted */}
                      {!activeChatSession.hasMoreMessages && activeChatSession.rollingSummary && (
                        <div className="bg-slate-900/80 border border-indigo-500/30 rounded-2xl p-3.5 text-xs space-y-1.5">
                          <div className="flex items-center justify-between">
                            <span className="font-bold text-indigo-300 uppercase tracking-wider text-[10px] flex items-center gap-1.5">
                              <Archive className="w-3.5 h-3.5" />
                              Compressed Early Conversation Memory ({activeChatSession.summarizedUpToIndex} earlier messages compacted)
                            </span>
                            <span className="text-[10px] text-emerald-400">
                              Active in LLM Context
                            </span>
                          </div>
                          <p className="text-slate-300 leading-relaxed">
                            {activeChatSession.rollingSummary}
                          </p>
                        </div>
                      )}

                      {loadingChatSession && activeChatSession.messages.length === 0 ? (
                        <div className="text-center py-12 text-xs text-slate-400 flex items-center justify-center gap-2">
                          <RotateCw className="w-4 h-4 animate-spin text-indigo-400" />
                          <span>Loading latest messages...</span>
                        </div>
                      ) : activeChatSession.messages.length === 0 ? (
                        <div className="text-center py-12 text-xs text-slate-500 space-y-2">
                          <p className="text-sm text-slate-300 font-medium">
                            Say hello to {activeChatSession.participants.map((p) => p.name).join(' & ')}!
                          </p>
                          <p>
                            {activeChatSession.isGroupChat
                              ? 'In Group Chat mode, personas remember what they learned about you in past 1-on-1 chats, while keeping your 1-on-1 secrets confidential from the other personas. Everyone in your workspace can see stored memories.'
                              : 'Anything you share in this 1-on-1 chat will be remembered by this persona across future 1-on-1 and Group chats, for everyone in your workspace.'}
                          </p>
                        </div>
                      ) : (
                        activeChatSession.messages
                          .filter(
                            (m) =>
                              !m.hasError &&
                              !m.content?.startsWith('[LLM Connection Error')
                          )
                          .map((msg, idx) => {
                          const isUser = msg.role === 'user';
                          const globalMsgIndex = (activeChatSession.messagesStartIndex ?? 0) + idx;
                          const isCompacted = globalMsgIndex < activeChatSession.summarizedUpToIndex;
                          const fullPersona = personas.find((p) => p.id === msg.personaId);

                          if (isUser) {
                            const isSelectedTarget = replyToMessage?.id === msg.id;
                            return (
                              <div key={msg.id} className="flex justify-end">
                                <div
                                  className={`min-w-0 max-w-xl bg-indigo-600 text-white rounded-2xl rounded-br-sm px-4 py-3 shadow-md space-y-1.5 border ${
                                    isSelectedTarget ? 'border-amber-300 ring-2 ring-amber-400/40' : 'border-transparent'
                                  }`}
                                >
                                  {msg.replyToSenderName && (
                                    <div className="text-[11px] bg-indigo-900/60 border-l-2 border-indigo-300 rounded px-2.5 py-1 text-indigo-100">
                                      <span className="font-bold">↩ Replying to {msg.replyToSenderName}:</span>{' '}
                                      <span className="italic opacity-90">"{msg.replyToContentPreview}"</span>
                                    </div>
                                  )}
                                  <p className="text-sm leading-relaxed whitespace-pre-line">
                                    {msg.content}
                                  </p>
                                  <div className="flex items-center justify-between gap-3 pt-1 text-[10px] text-indigo-200/80">
                                    <button
                                      type="button"
                                      onClick={() => setReplyToMessage(msg)}
                                      className="hover:text-white underline"
                                      title="Select this message to have a specific persona reply to it"
                                    >
                                      ↩ Select to Reply
                                    </button>
                                    <div className="flex items-center gap-2">
                                      {isCompacted && (
                                        <span title="Folded into Rolling Summary to save tokens">
                                          📦 Summarized
                                        </span>
                                      )}
                                      <span>
                                        {msg.totalTokens || msg.estimatedTokens || 0} tok
                                      </span>
                                      <span>• You</span>
                                    </div>
                                  </div>
                                </div>
                              </div>
                            );
                          }

                          const msgTotalTok =
                            msg.totalTokens ||
                            (msg.promptTokens || 0) + (msg.completionTokens || msg.estimatedTokens || 0);
                          const msgPromptTok = msg.promptTokens || 0;
                          const msgCompletionTok = msg.completionTokens || msg.estimatedTokens || 0;
                          const isSelectedTarget = replyToMessage?.id === msg.id;
                          const otherRoomParticipants = activeChatSession.participants.filter(
                            (p) => p.personaId !== msg.personaId
                          );

                          return (
                            <div key={msg.id} className="flex items-start gap-3">
                              <button
                                type="button"
                                disabled={!canInspectPersonas}
                                onClick={() => fullPersona && setInspectedPersona(fullPersona)}
                                title={canInspectPersonas ? 'Click to inspect Persona DNA & System Prompt' : undefined}
                                className="w-9 h-9 rounded-xl bg-slate-900 border border-slate-800 flex items-center justify-center text-xl shrink-0 enabled:hover:border-indigo-500/50 transition"
                              >
                                {msg.avatarEmoji || '🧑'}
                              </button>
                              <div
                                className={`min-w-0 max-w-2xl bg-slate-900/90 border rounded-2xl rounded-tl-sm px-4 py-3 shadow-md space-y-2 ${
                                  isSelectedTarget
                                    ? 'border-purple-500 ring-2 ring-purple-500/30'
                                    : 'border-slate-800'
                                }`}
                              >
                                <div className="flex max-sm:flex-wrap items-center justify-between gap-x-4 gap-y-1">
                                  <span className="text-xs font-bold text-indigo-300">
                                    {msg.personaName || 'Persona'}
                                  </span>
                                  <div className="flex items-center gap-2 text-[10px] text-slate-400">
                                    {isCompacted && (
                                      <span
                                        className="text-indigo-400/80"
                                        title="Folded into Rolling Summary to save tokens"
                                      >
                                        📦 Summarized
                                      </span>
                                    )}
                                    {msgTotalTok > 0 && (
                                      <span
                                        className="px-1.5 py-0.5 rounded bg-slate-950 border border-slate-800 text-amber-300/90 font-medium"
                                        title={`Tokens spent for this message: ${msgPromptTok} prompt (in) + ${msgCompletionTok} completion (out) = ${msgTotalTok} total`}
                                      >
                                        ⚡ {msgTotalTok} tok ({msgPromptTok} in / {msgCompletionTok} out)
                                      </span>
                                    )}
                                    {msg.durationMs ? <span>{msg.durationMs} ms</span> : null}
                                  </div>
                                </div>

                                {msg.replyToSenderName && (
                                  <div className="text-[11px] bg-slate-950/90 border-l-2 border-purple-400 rounded px-2.5 py-1.5 text-slate-300">
                                    <span className="font-bold text-purple-300">
                                      ↩ Replying to {msg.replyToSenderName}:
                                    </span>{' '}
                                    <span className="italic text-slate-400">
                                      "{msg.replyToContentPreview}"
                                    </span>
                                  </div>
                                )}

                                <p className="text-sm text-slate-100 leading-relaxed whitespace-pre-line">
                                  {msg.content}
                                </p>

                                {msg.extractedMemoryFact && (
                                  <div
                                    className={`text-[11px] rounded-lg px-2.5 py-1.5 border flex items-center gap-1.5 ${
                                      msg.extractedMemoryFact.isConfidential
                                        ? 'bg-amber-950/30 border-amber-500/35 text-amber-200'
                                        : 'bg-emerald-950/30 border-emerald-500/30 text-emerald-200'
                                    }`}
                                  >
                                    {msg.extractedMemoryFact.isConfidential ? (
                                      <Lock className="w-3 h-3 text-amber-300 shrink-0" />
                                    ) : (
                                      <Globe className="w-3 h-3 text-emerald-300 shrink-0" />
                                    )}
                                    <span>
                                      <strong>
                                        {msg.extractedMemoryFact.isConfidential
                                          ? 'Confidential 1:1 Memory Saved:'
                                          : 'Memory Saved:'}
                                      </strong>{' '}
                                      {msg.extractedMemoryFact.fact}
                                    </span>
                                  </div>
                                )}

                                {msg.warningMessage && (
                                  <div className="text-[11px] text-amber-300 bg-amber-500/10 border border-amber-500/20 rounded-lg px-2.5 py-1.5">
                                    {msg.warningMessage}
                                  </div>
                                )}

                                {/* Direct Persona-to-Persona & Target Reply Action Bar */}
                                <div className="pt-2 border-t border-slate-800/80 flex flex-wrap items-center gap-1.5">
                                  <button
                                    type="button"
                                    onClick={() => {
                                      setReplyToMessage(msg);
                                      if (
                                        otherRoomParticipants.length > 0 &&
                                        targetResponderIds.length === 0
                                      ) {
                                        setTargetResponderIds([otherRoomParticipants[0].personaId]);
                                      }
                                    }}
                                    className="text-[11px] px-2 py-0.5 rounded-md bg-slate-950 hover:bg-slate-800 text-slate-300 border border-slate-800 transition"
                                    title="Quote/select this message in the composer below and choose who replies"
                                  >
                                    ↩ Select to Reply
                                  </button>

                                  {otherRoomParticipants.map((other) => (
                                    <button
                                      key={other.personaId}
                                      type="button"
                                      disabled={chatSending || chatUnavailable}
                                      onClick={() =>
                                        handleTriggerPersonaReplyToMessage(msg, [other.personaId])
                                      }
                                      className="text-[11px] px-2.5 py-0.5 rounded-md bg-purple-950/50 hover:bg-purple-900/70 disabled:opacity-40 text-purple-200 border border-purple-500/35 flex items-center gap-1 transition"
                                      title={`Have ${other.name} directly reply to ${msg.personaName}'s message`}
                                    >
                                      <span>↩ Have {other.avatarEmoji}</span>
                                      <strong>{other.name}</strong>
                                      <span>reply</span>
                                    </button>
                                  ))}
                                </div>
                              </div>
                            </div>
                          );
                        })
                      )}
                      <div ref={chatEndRef} />
                    </div>

                    {chatUnavailable && (
                      <div
                        role="status"
                        className="shrink-0 px-5 py-2.5 border-t border-amber-500/30 bg-amber-500/10 text-amber-200 text-xs flex items-start gap-2"
                      >
                        <Lock className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                        <p className="flex-1 min-w-0">
                          <span
                            className="line-clamp-2"
                            title={missingParticipants.map((p) => p.name).join(', ') || undefined}
                          >
                            {activeChatSession.isGroupChat
                              ? `No longer active in your workspace: ${
                                  missingParticipants.map((p) => p.name).join(', ') || 'a participant'
                                }.`
                              : "This persona's package is no longer active in your workspace."}
                          </span>
                          You can still read or delete this chat.{' '}
                          <button
                            type="button"
                            onClick={recheckPersonas}
                            className="underline hover:text-white"
                          >
                            Check again
                          </button>
                        </p>
                      </div>
                    )}

                    {/* Message Composer Footer */}
                    <form
                      onSubmit={handleSendChatMessage}
                      className="shrink-0 p-4 border-t border-slate-800 bg-slate-900/80 space-y-2.5"
                    >
                      {/* Selected Target Message Banner (Reply-To Selector) */}
                      {replyToMessage && (
                        <div className="flex items-center justify-between gap-2 px-3.5 py-2 rounded-xl bg-purple-950/50 border border-purple-500/40 text-xs">
                          <div className="flex items-center gap-2 min-w-0">
                            <span className="font-bold text-purple-300 shrink-0">
                              ↩ Replying to{' '}
                              {replyToMessage.role === 'user'
                                ? 'Your Message'
                                : replyToMessage.personaName}
                              :
                            </span>
                            <span className="text-slate-300 truncate italic">
                              "{replyToMessage.content}"
                            </span>
                          </div>
                          <button
                            type="button"
                            onClick={() => setReplyToMessage(null)}
                            className="text-slate-400 hover:text-white px-1.5 font-bold"
                            title="Cancel target message selection"
                          >
                            ×
                          </button>
                        </div>
                      )}

                      {/* Group Chat Target Responder Selector */}
                      {(activeChatSession.isGroupChat || replyToMessage) && (
                        <div className="flex flex-wrap items-center gap-1.5 text-xs max-h-24 overflow-y-auto">
                          <span className="text-[11px] text-slate-400 mr-1">
                            Who replies in this turn:
                          </span>
                          <button
                            type="button"
                            onClick={() => setTargetResponderIds([])}
                            className={`px-2.5 py-1 rounded-lg text-[11px] font-medium border transition ${
                              targetResponderIds.length === 0
                                ? 'bg-indigo-600 text-white border-indigo-500'
                                : 'bg-slate-950 text-slate-400 border-slate-800 hover:text-slate-200'
                            }`}
                          >
                            All Participants ({activeChatSession.participants.length})
                          </button>
                          {activeChatSession.participants.map((part) => {
                            const selected = targetResponderIds.includes(part.personaId);
                            return (
                              <button
                                key={part.personaId}
                                type="button"
                                onClick={() => toggleTargetResponder(part.personaId)}
                                className={`px-2.5 py-1 rounded-lg text-[11px] font-medium border flex items-center gap-1 transition ${
                                  selected
                                    ? 'bg-purple-600 text-white border-purple-500'
                                    : 'bg-slate-950 text-slate-300 border-slate-800 hover:border-slate-700'
                                }`}
                              >
                                <span>{part.avatarEmoji}</span>
                                <span>@{part.name}</span>
                              </button>
                            );
                          })}
                        </div>
                      )}

                      <div className="flex gap-2.5">
                        <input
                          type="text"
                          value={chatInput}
                          onChange={(e) => setChatInput(e.target.value)}
                          disabled={chatSending || chatUnavailable}
                          placeholder={
                            replyToMessage
                              ? `Add a comment, or leave blank & click button to let selected persona(s) reply directly to ${
                                  replyToMessage.role === 'user'
                                    ? 'you'
                                    : replyToMessage.personaName
                                }...`
                              : activeChatSession.isGroupChat
                              ? `Message ${activeChatSession.participants.map((p) => p.name).join(', ')}...`
                              : `Message ${activeChatSession.participants[0]?.name || 'Persona'}...`
                          }
                          className="flex-1 min-w-0 rounded-xl bg-slate-950 border border-slate-800 px-4 py-2.5 text-sm text-slate-100 focus:outline-none focus:border-indigo-500 disabled:opacity-50"
                        />
                        <button
                          type="submit"
                          disabled={chatSending || chatUnavailable || (!chatInput.trim() && !replyToMessage)}
                          className="px-5 py-2.5 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-sm font-semibold text-white flex items-center gap-2 shadow-lg shadow-indigo-600/20 transition max-w-[60%]"
                        >
                          <Send className="w-4 h-4 shrink-0" />
                          <span className="truncate">
                            {chatSending
                              ? 'Replying...'
                              : !chatInput.trim() && replyToMessage
                              ? `Let ${
                                  targetResponderIds.length > 0
                                    ? activeChatSession.participants
                                        .filter((p) => targetResponderIds.includes(p.personaId))
                                        .map((p) => p.name)
                                        .join(', ')
                                    : 'Persona(s)'
                                } Reply`
                              : 'Send'}
                          </span>
                        </button>
                      </div>
                    </form>
                  </>
                )}
              </div>

              {/* 3. RIGHT MEMORY, TOKEN OPTIMIZATION & PRIVACY INSPECTOR DRAWER */}
              {activeChatSession && showMemoryInspector && (
                <div className="w-80 xl:w-96 max-w-full max-xl:absolute max-xl:inset-y-0 max-xl:right-0 max-xl:z-10 border-l border-slate-800 bg-slate-900 xl:bg-slate-900/50 flex flex-col shrink-0 overflow-y-auto p-4 space-y-4 wrap-anywhere">
                  <div className="flex items-start justify-between border-b border-slate-800 pb-2.5">
                    <div>
                      <h3 className="text-xs font-bold uppercase tracking-wider text-indigo-300 flex items-center gap-1.5">
                        <Brain className="w-4 h-4" />
                        Memory & Privacy Vault
                      </h3>
                      <p className="text-[11px] text-slate-400">
                        Cross-Session Recall & Token Optimization
                      </p>
                      <p className="text-[11px] text-amber-300/90 mt-1">Shared with everyone in your workspace.</p>
                    </div>
                    <button
                      type="button"
                      onClick={() => setShowMemoryInspector(false)}
                      className="xl:hidden text-xs text-slate-400 hover:text-white p-1.5"
                    >
                      Close
                    </button>
                  </div>

                  {/* Card 1: Token Consumption & Sliding Window Telemetry */}
                  <div className="bg-slate-950 border border-slate-800 rounded-xl p-3.5 space-y-2.5 text-xs">
                    <div className="flex items-center justify-between">
                      <span className="font-bold text-emerald-400 flex items-center gap-1">
                        <Zap className="w-3.5 h-3.5" />
                        Token Usage & Optimization
                      </span>
                      {activeChatSession.contextMetrics?.savedPercentage > 0 && (
                        <span className="px-2 py-0.5 rounded-full bg-emerald-500/20 text-emerald-300 font-bold text-[11px]">
                          {activeChatSession.contextMetrics.savedPercentage}% Saved
                        </span>
                      )}
                    </div>

                    {/* Cumulative Token Expenditure in This Chat */}
                    <div className="bg-slate-900/90 p-2.5 rounded-lg border border-amber-500/25 space-y-1.5">
                      <div className="flex items-center justify-between text-[11px]">
                        <span className="text-slate-300 font-medium">Total Spent in This Chat</span>
                        <strong className="text-amber-300 text-sm">
                          {(activeChatSession.contextMetrics?.sessionTotalTokensSpent || 0).toLocaleString()} tok
                        </strong>
                      </div>
                      <div className="flex items-center justify-between text-[10px] text-slate-400">
                        <span>
                          Input (Prompt):{' '}
                          <strong className="text-slate-200">
                            {(activeChatSession.contextMetrics?.sessionPromptTokensSpent || 0).toLocaleString()}
                          </strong>
                        </span>
                        <span>
                          Output (Reply):{' '}
                          <strong className="text-slate-200">
                            {(activeChatSession.contextMetrics?.sessionCompletionTokensSpent || 0).toLocaleString()}
                          </strong>
                        </span>
                      </div>
                      {(activeChatSession.compactionTokensSpent || 0) > 0 && (
                        <div className="text-[10px] text-indigo-300/90 flex justify-between pt-0.5 border-t border-slate-800">
                          <span>Summary Compaction Overhead:</span>
                          <strong>{activeChatSession.compactionTokensSpent} tok</strong>
                        </div>
                      )}
                    </div>

                    <div className="grid grid-cols-2 gap-2 text-[11px]">
                      <div className="bg-slate-900 p-2 rounded-lg border border-slate-800/80">
                        <span className="text-slate-400 block">Active Window Prompt</span>
                        <strong className="text-slate-100 text-sm">
                          ~{activeChatSession.contextMetrics?.estimatedPromptTokens || 0} tok
                        </strong>
                      </div>
                      <div className="bg-slate-900 p-2 rounded-lg border border-slate-800/80">
                        <span className="text-slate-400 block">Uncompressed Raw</span>
                        <strong className="text-slate-400 line-through text-sm">
                          ~{activeChatSession.contextMetrics?.rawUncompressedTokens || 0} tok
                        </strong>
                      </div>
                    </div>

                    <div className="flex items-center justify-between text-[11px] text-slate-400 pt-1">
                      <span>
                        Sliding Window: <strong>{activeChatSession.contextMetrics?.activeWindowCount || 0}</strong>/8 msgs
                      </span>
                      <span>
                        Compacted: <strong>{activeChatSession.summarizedUpToIndex}</strong> msgs
                      </span>
                    </div>

                    <button
                      type="button"
                      onClick={handleCompactSession}
                      disabled={
                        compactingMemory ||
                        chatUnavailable ||
                        (activeChatSession.totalMessagesCount ??
                          activeChatSession.contextMetrics?.totalMessageCount ??
                          activeChatSession.messages.length) -
                          activeChatSession.summarizedUpToIndex <=
                          2
                      }
                      className="w-full py-1.5 px-3 rounded-lg bg-slate-800 hover:bg-slate-700 disabled:opacity-40 text-slate-200 font-medium text-[11px] flex items-center justify-center gap-1.5 transition"
                    >
                      <Archive className="w-3.5 h-3.5 text-indigo-400" />
                      {compactingMemory
                        ? 'Compacting Early Turns...'
                        : 'Compact Session Memory Now'}
                    </button>
                  </div>

                  {/* Card 2: Session Rolling Summary */}
                  <div className="bg-slate-950 border border-slate-800 rounded-xl p-3.5 space-y-2 text-xs">
                    <span className="font-bold text-indigo-300 block">
                      Session Rolling Summary (Early Turns)
                    </span>
                    {activeChatSession.rollingSummary ? (
                      <p className="text-slate-300 text-[11px] leading-relaxed">
                        {activeChatSession.rollingSummary}
                      </p>
                    ) : (
                      <p className="text-slate-500 text-[11px] leading-relaxed">
                        Older turns automatically compress into this rolling summary once the conversation exceeds 12 messages (or click "Compact Session Memory Now" above).
                      </p>
                    )}
                  </div>

                  {/* Card 3: Each Participating Persona's Cross-Session Memory Vault (comes with the persona list) */}
                  {canReadPersonas && (
                  <div className="space-y-3">
                    <div className="flex items-center justify-between">
                      <span className="text-xs font-bold text-slate-200">
                        Persona Memory Vaults (Cross-Session)
                      </span>
                    </div>

                    {activeChatSession.participants.map((part) => {
                      const fullPersona = personas.find((p) => p.id === part.personaId);
                      const facts = fullPersona?.memoryFacts || [];

                      return (
                        <div
                          key={part.personaId}
                          className="bg-slate-950 border border-slate-800 rounded-xl p-3.5 space-y-2.5 text-xs"
                        >
                          <div className="flex items-center justify-between border-b border-slate-800/80 pb-2">
                            <div className="flex items-center gap-2">
                              <span className="text-lg">{part.avatarEmoji}</span>
                              <div>
                                <h4 className="font-bold text-slate-100">{part.name}</h4>
                                <span className="text-[10px] text-slate-400">
                                  {facts.length} stored {facts.length === 1 ? 'memory' : 'memories'}
                                </span>
                              </div>
                            </div>
                            {activeChatSession.isGroupChat && (
                              <span
                                className="text-[10px] px-2 py-0.5 rounded bg-amber-500/15 text-amber-300 border border-amber-500/30"
                                title="Other personas in this group cannot see this vault"
                              >
                                Hidden from other personas
                              </span>
                            )}
                          </div>

                          {facts.length === 0 ? (
                            <p className="text-[11px] text-slate-500">
                              No persistent facts stored for {part.name} yet. Share a personal detail or secret in chat!
                            </p>
                          ) : (
                            <div className="space-y-2">
                              {facts.map((f) => (
                                <div
                                  key={f.id}
                                  className={`p-2.5 rounded-lg border text-[11px] space-y-1 ${
                                    f.isConfidential
                                      ? 'bg-amber-950/25 border-amber-500/40 text-amber-100'
                                      : 'bg-slate-900 border-slate-800 text-slate-200'
                                  }`}
                                >
                                  <div className="flex items-center justify-between gap-1">
                                    <span
                                      className={`inline-flex items-center gap-1 text-[10px] font-bold uppercase ${
                                        f.isConfidential ? 'text-amber-300' : 'text-emerald-300'
                                      }`}
                                    >
                                      {f.isConfidential ? (
                                        <>
                                          <Lock className="w-3 h-3" />
                                          Confidential 1:1 Secret
                                        </>
                                      ) : (
                                        <>
                                          <Globe className="w-3 h-3" />
                                          General Memory ({f.sourceContextLabel || f.sourceMode})
                                        </>
                                      )}
                                    </span>
                                    {canDeleteFact(hasPermission, user?.id ?? '', f) && (
                                      <button
                                        type="button"
                                        onClick={() =>
                                          handleDeletePersonaMemoryFact(part.personaId, f.id)
                                        }
                                        title={
                                          f.ownerUserId === user?.id
                                            ? 'Forget this memory'
                                            : 'Forget this memory (added by a teammate)'
                                        }
                                        className="text-slate-500 hover:text-red-400"
                                      >
                                        ×
                                      </button>
                                    )}
                                  </div>
                                  <p className="leading-relaxed">{f.fact}</p>
                                  {f.isConfidential && activeChatSession.isGroupChat && (
                                    <p className="text-[10px] text-amber-300/80 italic">
                                      Protected: {part.name} remembers this internally but will never reveal it to the other personas.
                                    </p>
                                  )}
                                </div>
                              ))}
                            </div>
                          )}
                        </div>
                      );
                    })}
                  </div>
                  )}
                </div>
              )}
            </div>
          ) : activeTab === 'tenant-admin' ? (
            <TenantAdminPanel onPersonasChanged={refreshPersonas} onNotice={setNotice} />
          ) : activeTab === 'platform-admin' ? (
            <PlatformAdminPanel onPersonasChanged={refreshPersonas} onNotice={setNotice} />
          ) : (
            /* ================= PERSONA STUDIO (BUILDER; JSON/MD FOR THE PLATFORM ONLY) ================= */
            <div
              className={`mx-auto p-6 grid grid-cols-1 gap-6 ${
                canInspectPersonas ? 'max-w-7xl lg:grid-cols-12' : 'max-w-4xl'
              }`}
            >
              {/* FACTOR BUILDER FORM */}
              <div className={`min-w-0 space-y-6 ${canInspectPersonas ? 'lg:col-span-7' : ''}`}>
                <div className="flex items-center justify-between gap-4 bg-slate-900/90 border border-slate-800 rounded-2xl p-4">
                  <div>
                    <h2 className="text-base font-bold text-slate-100 flex items-center gap-2">
                      Persona Factors & Developmental Tree
                      {!canEditCurrent && <ReadOnlyBadge canClone={canCloneCurrent} />}
                    </h2>
                    <p className="text-xs text-slate-400">
                      {canEditCurrent
                        ? canInspectPersonas
                          ? 'All demographic, financial, and psychological factors compile into the System Prompt on the right in real time.'
                          : 'Describe the demographic, financial, and psychological background of the persona.'
                        : `This persona comes with a package and cannot be changed here.${
                            canCloneCurrent ? ' Clone it to make an editable copy.' : ''
                          }`}
                    </p>
                    {isPlatformContext && editingPersona.scope !== 'tenant' && (
                      <p className="text-xs text-amber-300 mt-1">
                        Global persona: changes reach all tenants with this package.
                      </p>
                    )}
                  </div>
                  {canEditCurrent ? (
                    <button
                      onClick={handleSavePersona}
                      disabled={savingPersona}
                      className="shrink-0 flex items-center gap-2 px-5 py-2.5 rounded-xl bg-emerald-600 hover:bg-emerald-500 text-white text-sm font-semibold shadow-lg shadow-emerald-600/20 transition"
                    >
                      <CheckCircle2 className="w-4 h-4" />
                      {savingPersona ? 'Saving...' : 'Save Persona'}
                    </button>
                  ) : (
                    canCloneCurrent && (
                      <button
                        onClick={() => handleClonePersona(editingPersona.id!)}
                        disabled={cloningPersonaId !== null}
                        className="shrink-0 flex items-center gap-2 px-5 py-2.5 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-white text-sm font-semibold shadow-lg shadow-indigo-600/20 transition"
                      >
                        <CopyPlus className="w-4 h-4" />
                        {cloningPersonaId === editingPersona.id ? 'Cloning...' : 'Clone to Edit'}
                      </button>
                    )
                  )}
                </div>

                {saveMessage && (
                  <div className="bg-emerald-500/15 border border-emerald-500/40 text-emerald-200 px-4 py-3 rounded-xl text-xs font-medium">
                    {saveMessage}
                  </div>
                )}

                <fieldset disabled={!canEditCurrent} className="space-y-6 min-w-0 disabled:opacity-70">
                {/* 1. CORE DEMOGRAPHICS */}
                <section className="bg-slate-900/60 border border-slate-800 rounded-2xl p-5 space-y-4">
                  <h3 className="text-sm font-bold text-indigo-400 uppercase tracking-wider">
                    1. Core Demographics
                  </h3>

                  <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <div className="sm:col-span-2">
                      <label className="block text-xs text-slate-400 mb-1">Persona Name</label>
                      <input
                        type="text"
                        value={editingPersona.name}
                        onChange={(e) =>
                          setEditingPersona({ ...editingPersona, name: e.target.value })
                        }
                        placeholder="e.g., Ethan Carter"
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-sm"
                      />
                    </div>
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">Avatar Emoji</label>
                      <div className="flex flex-wrap gap-1 bg-slate-950 border border-slate-800 rounded-xl p-1.5">
                        {EMOJI_OPTIONS.map((em) => (
                          <button
                            key={em}
                            type="button"
                            onClick={() => setEditingPersona({ ...editingPersona, avatarEmoji: em })}
                            className={`text-lg p-1 rounded-lg ${
                              editingPersona.avatarEmoji === em
                                ? 'bg-indigo-600'
                                : 'hover:bg-slate-800'
                            }`}
                          >
                            {em}
                          </button>
                        ))}
                      </div>
                    </div>
                  </div>

                  <LabelsField
                    key={editingPersona.id ?? 'new'}
                    labels={editingPersona.labels ?? []}
                    onChange={(labels) => setEditingPersona({ ...editingPersona, labels })}
                    packages={picksPackages && editingPersona.scope !== 'tenant' ? packages : undefined}
                  />

                  <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <div>
                      <div className="flex justify-between text-xs mb-1">
                        <span className="text-slate-400">Age</span>
                        <strong className="text-indigo-300">
                          {editingPersona.demographics.age} years old
                        </strong>
                      </div>
                      <input
                        type="range"
                        min={4}
                        max={85}
                        value={editingPersona.demographics.age}
                        onChange={(e) => handleAgeChange(Number(e.target.value))}
                        className="w-full accent-indigo-500"
                      />
                      <div className="flex justify-between text-[10px] text-slate-500">
                        <span>4 (Child)</span>
                        <span>35 (Adult)</span>
                        <span>85 (Senior)</span>
                      </div>
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">Gender</label>
                      <select
                        value={editingPersona.demographics.gender}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            demographics: { ...editingPersona.demographics, gender: e.target.value },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.genders || ['Female', 'Male', 'Unspecified']).map((g) => (
                          <option key={g} value={g}>
                            {g}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">Marital Status</label>
                      <select
                        value={editingPersona.demographics.maritalStatus}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            demographics: {
                              ...editingPersona.demographics,
                              maritalStatus: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.maritalStatuses || ['Single', 'Married']).map((m) => (
                          <option key={m} value={m}>
                            {m}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">Country</label>
                      <input
                        type="text"
                        value={editingPersona.demographics.country}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            demographics: {
                              ...editingPersona.demographics,
                              country: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      />
                    </div>
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">City</label>
                      <input
                        type="text"
                        value={editingPersona.demographics.city}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            demographics: { ...editingPersona.demographics, city: e.target.value },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      />
                    </div>
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Growing Up Environment
                      </label>
                      <select
                        value={editingPersona.demographics.growingUpEnvironment}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            demographics: {
                              ...editingPersona.demographics,
                              growingUpEnvironment: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.growingUpEnvironments || ['Metropolitan / Urban Center']).map(
                          (env) => (
                            <option key={env} value={env}>
                              {env}
                            </option>
                          )
                        )}
                      </select>
                    </div>
                  </div>
                </section>

                {/* 2. SOCIO-ECONOMIC & FINANCIAL HISTORY */}
                <section className="bg-slate-900/60 border border-slate-800 rounded-2xl p-5 space-y-4">
                  <h3 className="text-sm font-bold text-indigo-400 uppercase tracking-wider">
                    2. Education, Occupation & Financial Trajectory
                  </h3>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Childhood / Pre-Adulthood Financial Status (Ages 0-18)
                      </label>
                      <select
                        value={editingPersona.socioEconomic.childhoodFinancialStatus}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              childhoodFinancialStatus: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.childhoodFinancialStatuses || []).map((st) => (
                          <option key={st} value={st}>
                            {st}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Adulthood / Current Financial Status
                      </label>
                      <select
                        value={editingPersona.socioEconomic.currentFinancialStatus}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              currentFinancialStatus: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.currentFinancialStatuses || []).map((st) => (
                          <option key={st} value={st}>
                            {st}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">Education Level</label>
                      <select
                        value={editingPersona.socioEconomic.educationLevel}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              educationLevel: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.educationLevels || []).map((ed) => (
                          <option key={ed} value={ed}>
                            {ed}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Field of Study / Specialization
                      </label>
                      <select
                        value={editingPersona.socioEconomic.educationField}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              educationField: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.educationFields || []).map((ef) => (
                          <option key={ef} value={ef}>
                            {ef}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Profession / Daily Occupation
                      </label>
                      <input
                        type="text"
                        value={editingPersona.socioEconomic.profession}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              profession: e.target.value,
                            },
                          })
                        }
                        placeholder="e.g., Senior Embedded Systems Engineer"
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-sm"
                      />
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Financial & Consumer Attitude
                      </label>
                      <select
                        value={editingPersona.socioEconomic.financialAttitude}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            socioEconomic: {
                              ...editingPersona.socioEconomic,
                              financialAttitude: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.financialAttitudes || []).map((fa) => (
                          <option key={fa} value={fa}>
                            {fa}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>
                </section>

                {/* 3. BIG-FIVE PERSONALITY SLIDERS */}
                <section className="bg-slate-900/60 border border-slate-800 rounded-2xl p-5 space-y-4">
                  <h3 className="text-sm font-bold text-indigo-400 uppercase tracking-wider">
                    3. Big-Five Personality Sliders (0-100)
                  </h3>

                  {[
                    {
                      key: 'openness' as const,
                      label: 'Openness to Experience',
                      low: 'Conventional / Routine-Oriented',
                      high: 'Curious / Innovative / Tech-Forward',
                    },
                    {
                      key: 'conscientiousness' as const,
                      label: 'Conscientiousness (Self-Discipline & Analytical Rigor)',
                      low: 'Spontaneous / Impulse-Driven',
                      high: 'Organized / Analytical / Detail-Oriented',
                    },
                    {
                      key: 'extraversion' as const,
                      label: 'Extraversion',
                      low: 'Introverted / Solitary Focus',
                      high: 'Sociable / Expressive / Energetic',
                    },
                    {
                      key: 'agreeableness' as const,
                      label: 'Agreeableness (Empathy & Cooperation)',
                      low: 'Competitive / Skeptical / Direct',
                      high: 'Cooperative / Warm / Empathetic',
                    },
                    {
                      key: 'neuroticism' as const,
                      label: 'Neuroticism (Emotional Sensitivity & Anxiety)',
                      low: 'Calm / Resilient Under Stress',
                      high: 'Anxious / Emotionally Reactive',
                    },
                  ].map((trait) => (
                    <div key={trait.key} className="space-y-1">
                      <div className="flex justify-between text-xs">
                        <span className="font-medium text-slate-200">{trait.label}</span>
                        <span className="font-bold text-indigo-400">
                          {editingPersona.bigFive[trait.key]} / 100
                        </span>
                      </div>
                      <input
                        type="range"
                        min={0}
                        max={100}
                        value={editingPersona.bigFive[trait.key]}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            bigFive: {
                              ...editingPersona.bigFive,
                              [trait.key]: Number(e.target.value),
                            },
                          })
                        }
                        className="w-full accent-indigo-500"
                      />
                      <div className="flex justify-between text-[10px] text-slate-500">
                        <span>0: {trait.low}</span>
                        <span>100: {trait.high}</span>
                      </div>
                    </div>
                  ))}
                </section>

                {/* 4. INTERESTS & DECISION STYLE */}
                <section className="bg-slate-900/60 border border-slate-800 rounded-2xl p-5 space-y-4">
                  <h3 className="text-sm font-bold text-indigo-400 uppercase tracking-wider">
                    4. Interests, Values & Speech Style
                  </h3>

                  <div>
                    <label className="block text-xs text-slate-400 mb-2">
                      Interests & Passions (Click Presets or Type Custom)
                    </label>
                    <div className="flex flex-wrap gap-1.5 mb-2">
                      {editingPersona.valuesAndInterests.interests.map((tag, i) => (
                        <span
                          key={i}
                          className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg bg-indigo-600/30 border border-indigo-500/40 text-xs text-indigo-200"
                        >
                          {tag}
                          <button
                            type="button"
                            onClick={() =>
                              setEditingPersona({
                                ...editingPersona,
                                valuesAndInterests: {
                                  ...editingPersona.valuesAndInterests,
                                  interests: editingPersona.valuesAndInterests.interests.filter(
                                    (_, idx) => idx !== i
                                  ),
                                },
                              })
                            }
                            className="hover:text-red-400"
                          >
                            ×
                          </button>
                        </span>
                      ))}
                    </div>

                    <div className="flex flex-wrap gap-1 mb-2">
                      {(catalog?.suggestedInterests || []).map((sug) => {
                        const active = editingPersona.valuesAndInterests.interests.includes(sug);
                        if (active) return null;
                        return (
                          <button
                            key={sug}
                            type="button"
                            onClick={() =>
                              setEditingPersona({
                                ...editingPersona,
                                valuesAndInterests: {
                                  ...editingPersona.valuesAndInterests,
                                  interests: [...editingPersona.valuesAndInterests.interests, sug],
                                },
                              })
                            }
                            className="text-[11px] px-2 py-0.5 rounded-md bg-slate-950 hover:bg-slate-800 text-slate-400 border border-slate-800"
                          >
                            + {sug}
                          </button>
                        );
                      })}
                    </div>

                    <div className="flex gap-2">
                      <input
                        type="text"
                        value={interestInput}
                        onChange={(e) => setInterestInput(e.target.value)}
                        placeholder="Add custom interest..."
                        className="flex-1 rounded-xl bg-slate-950 border border-slate-800 px-3 py-1.5 text-xs"
                      />
                      <button
                        type="button"
                        onClick={() => {
                          if (interestInput.trim()) {
                            setEditingPersona({
                              ...editingPersona,
                              valuesAndInterests: {
                                ...editingPersona.valuesAndInterests,
                                interests: [
                                  ...editingPersona.valuesAndInterests.interests,
                                  interestInput.trim(),
                                ],
                              },
                            });
                            setInterestInput('');
                          }
                        }}
                        className="px-3 py-1.5 rounded-xl bg-slate-800 text-xs"
                      >
                        Add
                      </button>
                    </div>
                  </div>

                  {/* Dislikes */}
                  <div>
                    <label className="block text-xs text-slate-400 mb-1.5">
                      Disliked / Avoided Topics
                    </label>
                    <div className="flex flex-wrap gap-1.5 mb-2">
                      {editingPersona.valuesAndInterests.dislikes.map((d, i) => (
                        <span
                          key={i}
                          className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg bg-red-950/50 border border-red-500/30 text-xs text-red-200"
                        >
                          {d}
                          <button
                            type="button"
                            onClick={() =>
                              setEditingPersona({
                                ...editingPersona,
                                valuesAndInterests: {
                                  ...editingPersona.valuesAndInterests,
                                  dislikes: editingPersona.valuesAndInterests.dislikes.filter(
                                    (_, idx) => idx !== i
                                  ),
                                },
                              })
                            }
                          >
                            ×
                          </button>
                        </span>
                      ))}
                    </div>
                    <div className="flex gap-2">
                      <input
                        type="text"
                        value={dislikeInput}
                        onChange={(e) => setDislikeInput(e.target.value)}
                        placeholder="e.g., Celebrity Gossip, Speculative Crypto..."
                        className="flex-1 rounded-xl bg-slate-950 border border-slate-800 px-3 py-1.5 text-xs"
                      />
                      <button
                        type="button"
                        onClick={() => {
                          if (dislikeInput.trim()) {
                            setEditingPersona({
                              ...editingPersona,
                              valuesAndInterests: {
                                ...editingPersona.valuesAndInterests,
                                dislikes: [
                                  ...editingPersona.valuesAndInterests.dislikes,
                                  dislikeInput.trim(),
                                ],
                              },
                            });
                            setDislikeInput('');
                          }
                        }}
                        className="px-3 py-1.5 rounded-xl bg-slate-800 text-xs"
                      >
                        Add
                      </button>
                    </div>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Core Life Motivation
                      </label>
                      <select
                        value={editingPersona.valuesAndInterests.coreMotivation}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            valuesAndInterests: {
                              ...editingPersona.valuesAndInterests,
                              coreMotivation: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.coreMotivations || []).map((cm) => (
                          <option key={cm} value={cm}>
                            {cm}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div>
                      <label className="block text-xs text-slate-400 mb-1">
                        Decision-Making Style
                      </label>
                      <select
                        value={editingPersona.valuesAndInterests.decisionStyle}
                        onChange={(e) =>
                          setEditingPersona({
                            ...editingPersona,
                            valuesAndInterests: {
                              ...editingPersona.valuesAndInterests,
                              decisionStyle: e.target.value,
                            },
                          })
                        }
                        className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
                      >
                        {(catalog?.decisionStyles || []).map((ds) => (
                          <option key={ds} value={ds}>
                            {ds}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>
                </section>

                {/* 5. EXTENSIBLE CUSTOM FACTORS */}
                <section className="bg-slate-900/60 border border-purple-500/30 rounded-2xl p-5 space-y-4">
                  <div className="flex items-center justify-between">
                    <div>
                      <h3 className="text-sm font-bold text-purple-300 uppercase tracking-wider flex items-center gap-2">
                        <Layers className="w-4 h-4" />
                        5. Extensible Dynamic Factors (Zero Schema Migration)
                      </h3>
                      <p className="text-xs text-slate-400">
                        Attach any additional developmental, cultural, or behavioral factors dynamically.
                      </p>
                    </div>
                    <button
                      type="button"
                      onClick={addBlankCustomFactor}
                      className="px-3 py-1.5 rounded-xl bg-purple-600 hover:bg-purple-500 text-xs font-semibold text-white shrink-0"
                    >
                      + Add Custom Factor
                    </button>
                  </div>

                  {catalog && catalog.extensibleFactorTemplates.length > 0 && (
                    <div className="flex flex-wrap gap-1.5">
                      <span className="text-xs text-slate-400 mr-1 self-center">
                        Preset Templates:
                      </span>
                      {catalog.extensibleFactorTemplates.map((tpl, idx) => (
                        <button
                          key={tpl.key}
                          type="button"
                          onClick={() => addCustomFactorFromTemplate(idx)}
                          className="text-xs px-2.5 py-1 rounded-lg bg-purple-950/50 hover:bg-purple-900/60 border border-purple-500/30 text-purple-200"
                        >
                          + {tpl.label}
                        </button>
                      ))}
                    </div>
                  )}

                  <div className="space-y-3">
                    {editingPersona.customFactors.map((cf, index) => (
                      <div
                        key={cf.id}
                        className="bg-slate-950 border border-slate-800 rounded-xl p-3.5 space-y-2.5"
                      >
                        <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                          <input
                            type="text"
                            value={cf.category}
                            onChange={(e) => {
                              const next = [...editingPersona.customFactors];
                              next[index] = { ...cf, category: e.target.value };
                              setEditingPersona({ ...editingPersona, customFactors: next });
                            }}
                            placeholder="Category (e.g., Media Diet)"
                            className="rounded-lg bg-slate-900 border border-slate-800 px-2.5 py-1.5 text-xs"
                          />
                          <input
                            type="text"
                            value={cf.label}
                            onChange={(e) => {
                              const next = [...editingPersona.customFactors];
                              next[index] = { ...cf, label: e.target.value };
                              setEditingPersona({ ...editingPersona, customFactors: next });
                            }}
                            placeholder="Factor Label (e.g., News Habit)"
                            className="sm:col-span-2 rounded-lg bg-slate-900 border border-slate-800 px-2.5 py-1.5 text-xs"
                          />
                        </div>
                        <div className="flex gap-2">
                          <input
                            type="text"
                            value={cf.value}
                            onChange={(e) => {
                              const next = [...editingPersona.customFactors];
                              next[index] = { ...cf, value: e.target.value };
                              setEditingPersona({ ...editingPersona, customFactors: next });
                            }}
                            placeholder="Factor Value"
                            className="flex-1 rounded-lg bg-slate-900 border border-slate-800 px-2.5 py-1.5 text-xs"
                          />
                          <button
                            type="button"
                            onClick={() =>
                              setEditingPersona({
                                ...editingPersona,
                                customFactors: editingPersona.customFactors.filter(
                                  (_, i) => i !== index
                                ),
                              })
                            }
                            className="px-2.5 py-1.5 rounded-lg bg-red-950/40 text-red-400 text-xs"
                          >
                            Remove
                          </button>
                        </div>
                        <input
                          type="text"
                          value={cf.influenceDescription}
                          onChange={(e) => {
                            const next = [...editingPersona.customFactors];
                            next[index] = { ...cf, influenceDescription: e.target.value };
                            setEditingPersona({ ...editingPersona, customFactors: next });
                          }}
                          placeholder="Influence on decisions (optional note)"
                          className="w-full rounded-lg bg-slate-900/60 border border-slate-800/80 px-2.5 py-1.5 text-[11px] text-slate-300"
                        />
                      </div>
                    ))}
                  </div>
                </section>
                </fieldset>
              </div>

              {/* RIGHT 5 COLUMNS: LIVE HYBRID OUTPUT (MARKDOWN SYSTEM PROMPT + JSON DNA) */}
              {canInspectPersonas && (
                <div className="lg:col-span-5">
                  <div className="sticky top-4 bg-slate-900 border border-slate-800 rounded-2xl overflow-hidden shadow-2xl flex flex-col max-h-[calc(100vh-7rem)]">
                    <div className="p-4 border-b border-slate-800 flex items-center justify-between">
                      <div className="flex items-center gap-2">
                        <span className="text-2xl">{editingPersona.avatarEmoji}</span>
                        <div>
                          <h3 className="text-sm font-bold text-slate-100">
                            {editingPersona.name || 'Unnamed Persona'} • Hybrid Output
                          </h3>
                          <p className="text-[11px] text-slate-400">
                            Live Compiled System Prompt (.md) & JSON Schema
                          </p>
                        </div>
                      </div>

                      <button
                        onClick={() => {
                          const textToCopy =
                            previewTab === 'md'
                              ? editingPersona.compiledSystemPromptMd || ''
                              : JSON.stringify(editingPersona, null, 2);
                          navigator.clipboard.writeText(textToCopy);
                        }}
                        className="flex items-center gap-1 text-xs px-2.5 py-1.5 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300"
                      >
                        <Copy className="w-3.5 h-3.5" />
                        Copy
                      </button>
                    </div>

                    {/* Output Sub-tabs */}
                    <div className="flex border-b border-slate-800 bg-slate-950/60 p-1.5 gap-1">
                      <button
                        onClick={() => setPreviewTab('md')}
                        className={`flex-1 flex items-center justify-center gap-1.5 py-1.5 rounded-lg text-xs font-medium ${
                          previewTab === 'md'
                            ? 'bg-indigo-600 text-white'
                            : 'text-slate-400 hover:text-slate-200'
                        }`}
                      >
                        <FileText className="w-3.5 h-3.5" />
                        Markdown Prompt (.md)
                      </button>
                      <button
                        onClick={() => setPreviewTab('psych')}
                        className={`flex-1 flex items-center justify-center gap-1.5 py-1.5 rounded-lg text-xs font-medium ${
                          previewTab === 'psych'
                            ? 'bg-indigo-600 text-white'
                            : 'text-slate-400 hover:text-slate-200'
                        }`}
                      >
                        <Brain className="w-3.5 h-3.5" />
                        Psychological Synthesis
                      </button>
                      <button
                        onClick={() => setPreviewTab('json')}
                        className={`flex-1 flex items-center justify-center gap-1.5 py-1.5 rounded-lg text-xs font-medium ${
                          previewTab === 'json'
                            ? 'bg-indigo-600 text-white'
                            : 'text-slate-400 hover:text-slate-200'
                        }`}
                      >
                        <FileJson className="w-3.5 h-3.5" />
                        JSON DNA (.json)
                      </button>
                    </div>

                    <div className="flex-1 overflow-y-auto p-4">
                      {previewTab === 'md' && (
                        <pre className="text-xs font-mono text-slate-200 whitespace-pre-wrap leading-relaxed bg-slate-950 p-4 rounded-xl border border-slate-800">
                          {editingPersona.compiledSystemPromptMd}
                        </pre>
                      )}

                      {previewTab === 'psych' && editingPersona.synthesizedProfile && (
                        <div className="space-y-3 text-xs">
                          <div className="bg-slate-950 p-3.5 rounded-xl border border-slate-800">
                            <span className="font-bold text-indigo-400 block mb-1">
                              Developmental & Age Summary
                            </span>
                            <p className="text-slate-300 leading-relaxed">
                              {editingPersona.synthesizedProfile.developmentalSummary}
                            </p>
                          </div>
                          <div className="bg-slate-950 p-3.5 rounded-xl border border-slate-800">
                            <span className="font-bold text-emerald-400 block mb-1">
                              Financial Trajectory Psychology
                            </span>
                            <p className="text-slate-300 leading-relaxed">
                              {editingPersona.synthesizedProfile.financialPsychology}
                            </p>
                          </div>
                          <div className="bg-slate-950 p-3.5 rounded-xl border border-slate-800">
                            <span className="font-bold text-purple-400 block mb-1">
                              Big-Five Cognitive Decision Filter
                            </span>
                            <p className="text-slate-300 leading-relaxed">
                              {editingPersona.synthesizedProfile.cognitiveAndDecisionFilter}
                            </p>
                          </div>
                          <div className="bg-slate-950 p-3.5 rounded-xl border border-slate-800">
                            <span className="font-bold text-amber-400 block mb-1">
                              Linguistic Tone & Voice
                            </span>
                            <p className="text-slate-300 leading-relaxed">
                              {editingPersona.synthesizedProfile.linguisticTone}
                            </p>
                          </div>
                        </div>
                      )}

                      {previewTab === 'json' && (
                        <pre className="text-xs font-mono text-emerald-300 whitespace-pre-wrap leading-relaxed bg-slate-950 p-4 rounded-xl border border-slate-800">
                          {JSON.stringify(editingPersona, null, 2)}
                        </pre>
                      )}
                    </div>
                  </div>
                </div>
              )}
            </div>
          )}
        </main>
      </div>

      {/* DELETE CONFIRMATION */}
      {personaToDelete && (
        <FormModal
          title={`Delete ${personaToDelete.name}?`}
          submitLabel="Delete"
          danger
          onClose={() => setPersonaToDelete(null)}
          onSubmit={() => handleDeletePersona(personaToDelete.id!)}
        >
          <p className="text-sm text-slate-300">
            {personaToDelete.scope === 'global'
              ? 'This is a global persona. It and its memories disappear for every tenant.'
              : 'The persona and its memories disappear for everyone in the workspace.'}{' '}
            Existing chats with it become read-only. This cannot be undone.
          </p>
        </FormModal>
      )}

      {/* PERSONA DNA / MD INSPECTION MODAL */}
      {canInspectPersonas && inspectedPersona && (
        <div
          className="fixed inset-0 bg-black/75 backdrop-blur-sm z-50 flex items-center justify-center p-4"
          onClick={() => setInspectedPersona(null)}
        >
          <div
            className="bg-slate-900 border border-slate-700 rounded-2xl max-w-3xl w-full max-h-[85vh] flex flex-col overflow-hidden"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="p-4 border-b border-slate-800 flex items-center justify-between">
              <div className="flex items-center gap-2.5">
                <span className="text-2xl">{inspectedPersona.avatarEmoji}</span>
                <div>
                  <h3 className="font-bold text-slate-100">
                    {inspectedPersona.name} — Compiled System Prompt (.MD) & JSON
                  </h3>
                  <p className="text-xs text-slate-400">{inspectedPersona.summaryTagline}</p>
                </div>
              </div>
              <button
                onClick={() => setInspectedPersona(null)}
                className="px-3 py-1 rounded-lg bg-slate-800 text-xs"
              >
                Close
              </button>
            </div>
            <div className="p-4 overflow-y-auto space-y-4">
              <div>
                <h4 className="text-xs font-bold uppercase text-indigo-400 mb-2">
                  Compiled Markdown System Prompt (LLM System Input)
                </h4>
                <pre className="text-xs font-mono bg-slate-950 p-4 rounded-xl border border-slate-800 whitespace-pre-wrap text-slate-200">
                  {inspectedPersona.compiledSystemPromptMd}
                </pre>
              </div>
              <div>
                <h4 className="text-xs font-bold uppercase text-emerald-400 mb-2">
                  MongoDB JSON Document (Persona DNA)
                </h4>
                <pre className="text-xs font-mono bg-slate-950 p-4 rounded-xl border border-slate-800 whitespace-pre-wrap text-emerald-300">
                  {JSON.stringify(inspectedPersona, null, 2)}
                </pre>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* LLM & CONNECTION SETTINGS MODAL */}
      {canConfigureLlm && showSettingsModal && (
        <div
          className="fixed inset-0 bg-black/75 backdrop-blur-sm z-50 flex items-center justify-center p-4"
          onClick={() => setShowSettingsModal(false)}
        >
          <div
            className="bg-slate-900 border border-slate-700 rounded-2xl max-w-lg w-full p-6 space-y-5"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-slate-800 pb-3">
              <h3 className="font-bold text-base">LLM Engine & Connection Settings</h3>
              <button
                onClick={() => setShowSettingsModal(false)}
                className="text-xs text-slate-400 hover:text-white"
              >
                Close
              </button>
            </div>

            <div className="space-y-4 text-xs">
              <div>
                <label className="block font-semibold text-slate-300 mb-1">
                  Google Gemini API Key Override (Optional)
                </label>
                <input
                  type="password"
                  value={apiKeyOverride}
                  onChange={(e) => setApiKeyOverride(e.target.value)}
                  placeholder="Enter API key here or configure in backend/appsettings.json"
                  className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-sm"
                />
                <p className="text-[11px] text-slate-500 mt-1">
                  Note: If left blank, the backend uses <code>LlmSettings:Gemini:ApiKey</code> from{' '}
                  <code>backend/appsettings.json</code>. An override is kept in memory only and is forgotten on reload.
                </p>
              </div>

              <div>
                <div className="flex items-center justify-between mb-2">
                  <label className="block font-semibold text-slate-300">
                    Google Gemini Model (Select 1 Tier)
                  </label>
                  <span className="text-[11px] text-slate-400">
                    Active: <code className="text-indigo-300">{geminiModel}</code>
                  </span>
                </div>

                <div className="space-y-2 mb-2.5">
                  {GEMINI_MODEL_TIERS.map((tier) => {
                    const isChecked = geminiModel === tier.id;
                    return (
                      <label
                        key={tier.id}
                        onClick={() => {
                          setGeminiModel(tier.id);
                          localStorage.setItem('personalab_gemini_model', tier.id);
                        }}
                        className={`flex items-start gap-3 p-3 rounded-xl border cursor-pointer transition ${
                          isChecked
                            ? 'bg-indigo-950/50 border-indigo-500 shadow-sm'
                            : 'bg-slate-950 border-slate-800 hover:border-slate-700'
                        }`}
                      >
                        <input
                          type="checkbox"
                          checked={isChecked}
                          onChange={() => {
                            setGeminiModel(tier.id);
                            localStorage.setItem('personalab_gemini_model', tier.id);
                          }}
                          className="mt-1 h-4 w-4 rounded border-slate-700 bg-slate-900 text-indigo-500 accent-indigo-500 cursor-pointer shrink-0"
                        />
                        <div className="flex-1 min-w-0">
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <span className="font-semibold text-slate-100 text-xs">
                              {tier.name}{' '}
                              <code className="text-[10px] text-slate-400 font-normal">
                                ({tier.id})
                              </code>
                            </span>
                            <span
                              className={`text-[10px] px-2 py-0.5 rounded-full border font-medium ${tier.badgeClass}`}
                            >
                              {tier.tierBadge}
                            </span>
                          </div>
                          <p className="text-[11px] text-slate-400 mt-1 leading-relaxed">
                            {tier.description}
                          </p>
                        </div>
                      </label>
                    );
                  })}
                </div>

                <input
                  type="text"
                  value={geminiModel}
                  onChange={(e) => {
                    setGeminiModel(e.target.value);
                    localStorage.setItem('personalab_gemini_model', e.target.value);
                  }}
                  placeholder="Or enter a custom Gemini model ID..."
                  className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-xs text-slate-300"
                />
              </div>

              <div>
                <label className="block font-semibold text-slate-300 mb-1">
                  Local Ollama Model
                </label>
                <input
                  type="text"
                  value={ollamaModel}
                  onChange={(e) => setOllamaModel(e.target.value)}
                  className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-sm"
                />
                <p className="text-[11px] text-slate-500 mt-1">
                  Default: <code>hf.co/inclusionAI/Ling-3.0-tiny-GGUF:Q4_K_M</code>
                </p>
              </div>
            </div>

            <div className="flex justify-end pt-2">
              <button
                onClick={() => setShowSettingsModal(false)}
                className="px-5 py-2 rounded-xl bg-indigo-600 hover:bg-indigo-500 text-xs font-semibold text-white"
              >
                Done
              </button>
            </div>
          </div>
        </div>
      )}

      {/* FLOATING TOASTS: ACTION FAILURES AND LLM API ERRORS / QUOTA LIMITS */}
      {(notice || chatToastWarnings.length > 0) && (
        <div className="fixed top-20 right-6 z-50 max-w-md w-[calc(100%-3rem)] space-y-2.5 pointer-events-auto">
          {notice && <NoticeToast notice={notice} onDismiss={() => setNotice(null)} />}
          {chatToastWarnings.map((warn, idx) => (
            <div
              key={`${warn.personaId}-${idx}`}
              className="bg-slate-900/95 backdrop-blur-md border border-amber-500/60 rounded-2xl p-4 shadow-2xl shadow-black/70 space-y-2.5 text-xs"
            >
              <div className="flex items-start justify-between gap-2.5">
                <div className="flex items-center gap-2">
                  <div className="w-7 h-7 rounded-lg bg-amber-500/20 border border-amber-500/40 flex items-center justify-center text-amber-300 shrink-0">
                    <AlertCircle className="w-4 h-4" />
                  </div>
                  <div>
                    <h4 className="font-bold text-amber-300 flex items-center gap-1.5">
                      <span>{warn.avatarEmoji}</span>
                      <span>
                        {warn.personaId === 'system'
                          ? warn.personaName
                          : canConfigureLlm
                          ? `${warn.personaName} • LLM Warning`
                          : `${warn.personaName} could not reply`}
                      </span>
                    </h4>
                    {canConfigureLlm && (
                      <span className="text-[10px] text-slate-400">
                        Provider: {warn.provider} ({warn.model})
                      </span>
                    )}
                  </div>
                </div>
                <button
                  type="button"
                  onClick={() =>
                    setChatToastWarnings((prev) => prev.filter((_, i) => i !== idx))
                  }
                  className="text-slate-400 hover:text-white px-1.5 py-0.5 text-sm font-bold"
                  title="Dismiss warning"
                >
                  ×
                </button>
              </div>

              <p className="text-slate-200 leading-relaxed bg-slate-950/90 border border-amber-500/25 rounded-xl p-2.5">
                {warn.errorMessage}
              </p>

              {canConfigureLlm && (
                <div className="flex flex-wrap items-center justify-end gap-2 pt-0.5">
                  {warn.provider === 'Gemini' && geminiModel !== 'gemini-3.1-flash-lite' && (
                    <button
                      type="button"
                      onClick={() => {
                        setGeminiModel('gemini-3.1-flash-lite');
                        localStorage.setItem('personalab_gemini_model', 'gemini-3.1-flash-lite');
                        setChatToastWarnings([]);
                      }}
                      className="px-2.5 py-1 rounded-lg bg-emerald-600/25 hover:bg-emerald-600/40 border border-emerald-500/40 text-emerald-200 font-semibold text-[11px] transition"
                    >
                      Switch to gemini-3.1-flash-lite
                    </button>
                  )}
                  {warn.provider === 'Gemini' && geminiModel !== 'gemini-3.5-flash-lite' && (
                    <button
                      type="button"
                      onClick={() => {
                        setGeminiModel('gemini-3.5-flash-lite');
                        localStorage.setItem('personalab_gemini_model', 'gemini-3.5-flash-lite');
                        setChatToastWarnings([]);
                      }}
                      className="px-2.5 py-1 rounded-lg bg-indigo-600/30 hover:bg-indigo-600/50 border border-indigo-500/40 text-indigo-200 font-semibold text-[11px] transition"
                    >
                      Switch to gemini-3.5-flash-lite
                    </button>
                  )}
                  {provider !== 'Ollama' && (
                    <button
                      type="button"
                      onClick={() => {
                        setProvider('Ollama');
                        setChatToastWarnings([]);
                      }}
                      className="px-2.5 py-1 rounded-lg bg-emerald-600/25 hover:bg-emerald-600/40 border border-emerald-500/40 text-emerald-200 font-semibold text-[11px] transition"
                    >
                      Switch to Local Ollama
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => setShowSettingsModal(true)}
                    className="px-2.5 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300 text-[11px] transition"
                  >
                    Model Settings
                  </button>
                </div>
              )}
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
export default App;
