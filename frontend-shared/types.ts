// Where a type exists as X and PlatformX, X is what a tenant gets and PlatformX adds what only platform admins get.
// The backend tests compare every answer with these types, in both directions.

// ================= AUTH & TENANCY =================

export type UserRole = 'god' | 'manager' | 'user';

export interface AuthUser {
  id: string;
  email: string;
  displayName: string;
  role: UserRole;
  tenantId: string | null;
  tenantName: string | null;
  permissions: string[];
}

export interface AuthSession {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthUser;
}

export interface Tenant {
  id: string;
  name: string;
  slug: string;
  status: 'Active' | 'Suspended';
  plan: string;
  allowedPackageKeys: string[];
  enabledPackageKeys: string[];
  maxUsers: number;
  maxCustomPersonas: number;
  isSystem: boolean;
  userCount: number;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface TenantUser {
  id: string;
  email: string;
  displayName: string;
  role: 'manager' | 'user';
  isActive: boolean;
  extraPermissions: string[];
  revokedPermissions: string[];
  lastLoginAtUtc: string | null;
  createdAtUtc: string;
}

/** The key equals the persona label that puts a global persona into the package. */
export interface PersonaPackage {
  key: string;
  displayName: string;
  description: string;
  category: string;
  isPublished: boolean;
  isDefaultIncluded: boolean;
  personaCount: number;
  updatedAtUtc: string;
}

export interface TenantPackage extends PersonaPackage {
  isEnabled: boolean;
}

// ================= PERSONAS =================

export interface DemographicsSection {
  age: number;
  gender: string;
  country: string;
  city: string;
  growingUpEnvironment: string;
  maritalStatus: string;
}

export interface SocioEconomicSection {
  childhoodFinancialStatus: string;
  currentFinancialStatus: string;
  educationLevel: string;
  educationField: string;
  profession: string;
  financialAttitude: string;
}

export interface BigFiveSection {
  openness: number;
  conscientiousness: number;
  extraversion: number;
  agreeableness: number;
  neuroticism: number;
}

export interface ValuesAndInterestsSection {
  interests: string[];
  dislikes: string[];
  coreMotivation: string;
  decisionStyle: string;
  speechStyleNote: string;
}

export interface CustomFactor {
  id: string;
  category: string;
  key: string;
  label: string;
  value: string;
  influenceDescription: string;
}

export interface SynthesizedPsychology {
  developmentalSummary: string;
  financialPsychology: string;
  cognitiveAndDecisionFilter: string;
  linguisticTone: string;
  behavioralRules: string[];
}

export interface PersonaMemoryFact {
  id: string;
  fact: string;
  isConfidential: boolean;
  createdAtUtc: string;
  ownerUserId?: string | null;
}

export interface PlatformPersonaMemoryFact extends PersonaMemoryFact {
  personaId?: string;
  personaName?: string;
  sourceMode: '1on1' | 'group' | string;
  sourceContextLabel?: string;
  sourceSessionId: string;
}

export interface PersonaCharacter {
  id?: string;
  name: string;
  avatarEmoji: string;
  summaryTagline: string;
  labels?: string[];
  demographics: DemographicsSection;
  socioEconomic: SocioEconomicSection;
  bigFive: BigFiveSection;
  valuesAndInterests: ValuesAndInterestsSection;
  customFactors: CustomFactor[];
  /** Tenants get it only when they ask for a single persona. */
  memoryFacts?: PersonaMemoryFact[];
  scope?: 'global' | 'tenant';
  sourceTemplatePersonaId?: string | null;
  isReadOnly?: boolean;
  updatedAtUtc?: string;
}

export interface PlatformPersonaCharacter extends PersonaCharacter {
  memoryFacts?: PlatformPersonaMemoryFact[];
  synthesizedProfile?: SynthesizedPsychology;
  compiledSystemPromptMd?: string;
  createdAtUtc?: string;
}

export interface FactorPresetTemplate {
  category: string;
  key: string;
  label: string;
  suggestedOptions: string[];
  defaultInfluenceHint: string;
}

export interface FactorCatalog {
  genders: string[];
  growingUpEnvironments: string[];
  maritalStatuses: string[];
  childhoodFinancialStatuses: string[];
  currentFinancialStatuses: string[];
  educationLevels: string[];
  educationFields: string[];
  financialAttitudes: string[];
  coreMotivations: string[];
  decisionStyles: string[];
  suggestedInterests: string[];
  extensibleFactorTemplates: FactorPresetTemplate[];
}

export interface PersonaAnswerResult {
  personaId: string;
  personaName: string;
  avatarEmoji: string;
  summaryTagline: string;
  answer: string;
  preferenceRanking: string[];
  innerMonologue: string;
  triggeredFactors: string[];
  hasError?: boolean;
}

export interface PlatformPersonaAnswerResult extends PersonaAnswerResult {
  providerUsed: string;
  modelUsed: string;
  durationMs: number;
  isFallbackSimulation: boolean;
  warningMessage?: string;
}

export interface ArenaAskResponse {
  results: PersonaAnswerResult[];
}

export interface PlatformArenaAskResponse extends ArenaAskResponse {
  sessionId: string;
  question: string;
  options: string[];
  results: PlatformPersonaAnswerResult[];
  createdAtUtc: string;
}

export interface SystemStatus {
  mongoConnected: boolean;
  personaCount: number;
  databaseName?: string;
  defaultProvider?: string;
  geminiConfigured?: boolean;
  geminiDefaultModel?: string;
  ollamaBaseUrl?: string;
  ollamaDefaultModel?: string;
  ollamaAvailableModels?: string[];
}

export interface ChatParticipant {
  personaId: string;
  name: string;
  avatarEmoji: string;
  summaryTagline: string;
}

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant';
  personaId?: string;
  personaName?: string;
  avatarEmoji?: string;
  replyToMessageId?: string;
  replyToSenderName?: string;
  replyToContentPreview?: string;
  content: string;
}

export interface PlatformChatMessage extends ChatMessage {
  providerUsed?: string;
  modelUsed?: string;
  durationMs?: number;
  estimatedTokens?: number;
  promptTokens?: number;
  completionTokens?: number;
  totalTokens?: number;
  extractedMemoryFact?: PlatformPersonaMemoryFact;
  hasError?: boolean;
  warningMessage?: string;
  createdAtUtc: string;
}

export interface ChatContextMetrics {
  totalMessageCount: number;
  activeWindowCount: number;
  compactedMessageCount: number;
  estimatedPromptTokens: number;
  rawUncompressedTokens: number;
  savedPercentage: number;
  sessionPromptTokensSpent?: number;
  sessionCompletionTokensSpent?: number;
  sessionTotalTokensSpent?: number;
}

export interface ChatSession {
  id: string;
  title: string;
  isGroupChat: boolean;
  participants: ChatParticipant[];
  messages: ChatMessage[];
  updatedAtUtc: string;
  messagesStartIndex?: number;
  hasMoreMessages?: boolean;
  totalMessagesCount?: number;
}

export interface PlatformChatSession extends ChatSession {
  participantPersonaIds: string[];
  rollingSummary: string;
  summarizedUpToIndex: number;
  compactionTokensSpent?: number;
  memoryFacts?: PlatformPersonaMemoryFact[];
  messages: PlatformChatMessage[];
  contextMetrics: ChatContextMetrics;
  createdAtUtc: string;
}

export interface ChatTurnError {
  personaId: string;
  personaName: string;
}

export interface PlatformChatTurnError extends ChatTurnError {
  avatarEmoji: string;
  provider: string;
  model: string;
  errorMessage: string;
}

export interface ChatMessageTurnResponse {
  session: ChatSession;
  newMessages: ChatMessage[];
  errors?: ChatTurnError[];
}

export interface PlatformChatMessageTurnResponse extends ChatMessageTurnResponse {
  session: PlatformChatSession;
  newMessages: PlatformChatMessage[];
  newlyLearnedFacts: PlatformPersonaMemoryFact[];
  errors?: PlatformChatTurnError[];
}

export interface ChatMessagesPageResponse {
  messages: ChatMessage[];
  startIndex: number;
  totalCount: number;
  hasMore: boolean;
}

export interface PlatformChatMessagesPageResponse extends ChatMessagesPageResponse {
  sessionId: string;
  messages: PlatformChatMessage[];
}

// ================= DASHBOARD (served from the backend in-memory cache) =================

export interface DashboardCacheInfo {
  snapshotTakenAtUtc: string;
  expiresAtUtc: string;
  servedFromCache: boolean;
}

export interface LabelCount {
  label: string;
  count: number;
}

export interface GenderCount {
  gender: string;
  count: number;
  percentage: number;
}

export interface AgeBucket {
  range: string;
  count: number;
}

export interface PlatformAgeBucket extends AgeBucket {
  minAge: number;
  maxAge: number | null;
  byGender: Record<string, number>;
}

export interface AgeSummary {
  min: number;
  max: number;
  mean: number;
}

export interface PlatformAgeSummary extends AgeSummary {
  median: number;
}

export interface DemographicsDashboard {
  label: string;
  totalPersonas: number;
  filteredPersonas: number;
  availableLabels: LabelCount[];
  genders: GenderCount[];
  ageBuckets: AgeBucket[];
  ageSummary: AgeSummary | null;
}

export interface PlatformDemographicsDashboard extends DemographicsDashboard {
  unlabeledCount: number;
  ageBuckets: PlatformAgeBucket[];
  ageSummary: PlatformAgeSummary | null;
  cache: DashboardCacheInfo;
}

export interface TokenTotals {
  inputTokens: number;
  outputTokens: number;
  compactionTokens: number;
  totalTokens: number;
}

export interface TokenSavingsSummary {
  grossTokensAvoided: number;
  summaryOverheadTokens: number;
  compactionCostTokens: number;
  netTokensSaved: number;
  uncompressedInputTokens: number;
  netSavedPercentage: number;
  currentContextTokens: number;
  currentRawContextTokens: number;
  currentContextSavedPercentage: number;
  compactedSessionCount: number;
  compactedMessageCount: number;
}

export interface ModelTokenUsage {
  provider: string;
  model: string;
  calls: number;
  inputTokens: number;
  outputTokens: number;
  totalTokens: number;
}

export interface SessionTokenUsage {
  sessionId: string;
  title: string;
  isGroupChat: boolean;
  participants: ChatParticipant[];
  messageCount: number;
  assistantReplies: number;
  inputTokens: number;
  outputTokens: number;
  compactionTokens: number;
  totalTokens: number;
  netTokensSaved: number;
  compactedMessageCount: number;
  currentContextSavedPercentage: number;
  updatedAtUtc: string;
}

export interface TokenUsageDashboard {
  sessionCount: number;
  messageCount: number;
  arenaSessionCount: number;
}

export interface PlatformTokenUsageDashboard extends TokenUsageDashboard {
  groupSessionCount: number;
  assistantReplyCount: number;
  measuredReplyCount: number;
  estimatedReplyCount: number;
  totals: TokenTotals;
  savings: TokenSavingsSummary;
  byModel: ModelTokenUsage[];
  sessions: SessionTokenUsage[];
  cache: DashboardCacheInfo;
}
