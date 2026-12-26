import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  Activity,
  ArrowDownRight,
  Coins,
  Database,
  Layers,
  MessageSquare,
  PiggyBank,
  RotateCw,
  Tag,
  Users,
} from 'lucide-react';
import { apiFetch, isAbortError } from '@shared/client';
import {
  DashboardCacheInfo,
  PlatformDemographicsDashboard as DemographicsDashboard,
  PlatformTokenUsageDashboard as TokenUsageDashboard,
} from '@shared/types';

// Validated categorical slots (dark surface): colors follow the entity, never its rank.
const GENDER_COLORS: Record<string, string> = {
  male: '#338ced',
  female: '#e76624',
  unspecified: '#00a888',
};
const OTHER_GENDER_COLOR = '#64748b';

const TOKEN_COLORS = {
  input: '#338ced',
  output: '#00a888',
  compaction: '#d28e05',
};
const GOOD_COLOR = '#0aac23';

function genderColor(gender: string) {
  return GENDER_COLORS[gender.toLowerCase()] ?? OTHER_GENDER_COLOR;
}

const numberFormat = new Intl.NumberFormat('en-US');

function fmt(n: number) {
  return numberFormat.format(Math.round(n));
}


function timeOf(iso: string) {
  return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

interface TooltipState {
  x: number;
  y: number;
  title: string;
  rows: { label: string; value: string; color?: string }[];
}

interface DashboardProps {
  labelFilter: string;
  onLabelFilterChange: (label: string) => void;
}

export function Dashboard({ labelFilter, onLabelFilterChange }: DashboardProps) {
  const [demographics, setDemographics] = useState<DemographicsDashboard | null>(null);
  const [tokens, setTokens] = useState<TokenUsageDashboard | null>(null);
  const [loadingDemo, setLoadingDemo] = useState(true);
  const [loadingTokens, setLoadingTokens] = useState(true);
  // Two requests, so the success of one must not hide the failure of the other.
  const [demoError, setDemoError] = useState<string | null>(null);
  const [tokensError, setTokensError] = useState<string | null>(null);
  const [tooltip, setTooltip] = useState<TooltipState | null>(null);

  // Per-mount client memo: switching back to an already viewed label is instant (no request at all).
  // The backend keeps its own in-memory cache, so even first views of a label never hit MongoDB.
  const demoMemo = useRef(new Map<string, DemographicsDashboard>());
  const demoSeqRef = useRef(0);

  const loadDemographics = useCallback(async (label: string, refresh = false) => {
    // Only the latest request may update the view: a slow answer for a previous label would replace it.
    const seq = ++demoSeqRef.current;
    const memo = demoMemo.current.get(label);
    if (memo && !refresh) {
      setDemographics(memo);
      setDemoError(null);
      setLoadingDemo(false);
      return;
    }
    setLoadingDemo(true);
    try {
      const params = new URLSearchParams();
      if (label) params.set('label', label);
      if (refresh) params.set('refresh', 'true');
      const res = await apiFetch(`/api/dashboard/demographics?${params.toString()}`);
      if (!res.ok) throw new Error(`Demographics request failed (${res.status})`);
      const data: DemographicsDashboard = await res.json();
      demoMemo.current.set(label, data);
      if (seq !== demoSeqRef.current) return;
      setDemographics(data);
      setDemoError(null);
    } catch (e) {
      if (seq !== demoSeqRef.current || isAbortError(e)) return;
      setDemoError(e instanceof Error ? e.message : 'Could not load demographics.');
    } finally {
      if (seq === demoSeqRef.current) setLoadingDemo(false);
    }
  }, []);

  const loadTokens = useCallback(async (refresh = false) => {
    setLoadingTokens(true);
    try {
      const res = await apiFetch(`/api/dashboard/token-usage${refresh ? '?refresh=true' : ''}`);
      if (!res.ok) throw new Error(`Token usage request failed (${res.status})`);
      setTokens(await res.json());
      setTokensError(null);
    } catch (e) {
      if (isAbortError(e)) return;
      setTokensError(e instanceof Error ? e.message : 'Could not load token usage.');
    } finally {
      setLoadingTokens(false);
    }
  }, []);

  useEffect(() => {
    loadDemographics(labelFilter);
  }, [labelFilter, loadDemographics]);

  useEffect(() => {
    loadTokens();
  }, [loadTokens]);

  function refreshAll() {
    demoMemo.current.clear();
    loadDemographics(labelFilter, true);
    loadTokens(true);
  }

  // If the selected label no longer exists (e.g. its personas were deleted), fall back to "All".
  useEffect(() => {
    if (!demographics || !labelFilter) return;
    if (!demographics.availableLabels.some((l) => l.label === labelFilter)) {
      onLabelFilterChange('');
    }
  }, [demographics, labelFilter, onLabelFilterChange]);

  const showTip = (e: React.MouseEvent, title: string, rows: TooltipState['rows']) =>
    setTooltip({ x: e.clientX, y: e.clientY, title, rows });
  const hideTip = () => setTooltip(null);

  return (
    <div className="max-w-7xl mx-auto p-6 space-y-6">
      {/* HEADER + FILTERS (one row above the charts) */}
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-bold tracking-tight flex items-center gap-2">
            <Activity className="w-5 h-5 text-indigo-400" />
            Dashboard
          </h2>
          <p className="text-xs text-slate-400 mt-1">
            Persona demographics by group label and LLM token spend across all chat sessions.
          </p>
        </div>
        <div className="flex items-center gap-2">
          {demographics && <CacheBadge info={demographics.cache} name="Personas" />}
          {tokens && <CacheBadge info={tokens.cache} name="Tokens" />}
          <button
            onClick={refreshAll}
            disabled={loadingDemo || loadingTokens}
            title="Bypass the server cache and reload from storage"
            className="flex items-center gap-1.5 text-xs px-3 py-1.5 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 transition disabled:opacity-50"
          >
            <RotateCw className={`w-3.5 h-3.5 ${loadingDemo || loadingTokens ? 'animate-spin' : ''}`} />
            Refresh
          </button>
        </div>
      </div>

      {[...new Set([demoError, tokensError])].filter(Boolean).map((error) => (
        <div key={error} className="text-sm px-4 py-3 rounded-xl border border-red-500/40 bg-red-500/10 text-red-200">
          {error}
        </div>
      ))}

      {/* ================= DEMOGRAPHICS ================= */}
      <section className="space-y-3">
        <div className="flex flex-wrap items-center gap-2">
          <Tag className="w-4 h-4 text-slate-400" />
          <span className="text-xs text-slate-400 mr-1">Group label:</span>
          <LabelChip
            active={labelFilter === ''}
            onClick={() => onLabelFilterChange('')}
            text="All personas"
            count={demographics?.totalPersonas}
          />
          {demographics?.availableLabels.map((l) => (
            <LabelChip
              key={l.label}
              active={labelFilter === l.label}
              onClick={() => onLabelFilterChange(l.label)}
              text={`#${l.label}`}
              count={l.count}
            />
          ))}
        </div>

        <div className={`grid grid-cols-1 lg:grid-cols-5 gap-4 transition-opacity ${loadingDemo ? 'opacity-60' : ''}`}>
          <GenderCard data={demographics} loading={loadingDemo} />
          <AgeCard data={demographics} loading={loadingDemo} onTip={showTip} onHideTip={hideTip} />
        </div>
      </section>

      {/* ================= TOKEN USAGE ================= */}
      <section className={`space-y-4 transition-opacity ${loadingTokens ? 'opacity-60' : ''}`}>
        <h3 className="text-sm font-semibold text-slate-200 flex items-center gap-2 pt-2">
          <Coins className="w-4 h-4 text-indigo-400" />
          Token Usage
        </h3>

        {tokens ? (
          <>
            <TokenHeroRow data={tokens} />
            <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
              <SavingsCard data={tokens} />
              <ModelCard data={tokens} />
            </div>
            <SessionsTable data={tokens} onTip={showTip} onHideTip={hideTip} />
          </>
        ) : (
          <div className="text-sm text-slate-500 p-6 rounded-xl border border-slate-800 bg-slate-900/40">
            {loadingTokens ? 'Loading token usage…' : 'Token usage could not be loaded.'}
          </div>
        )}
      </section>

      {tooltip && (
        <div
          className="fixed z-50 pointer-events-none px-3 py-2 rounded-lg bg-slate-800 border border-slate-700 shadow-xl text-xs"
          style={{ left: tooltip.x + 14, top: tooltip.y + 14 }}
        >
          <div className="font-semibold text-slate-100 mb-1">{tooltip.title}</div>
          {tooltip.rows.map((r) => (
            <div key={r.label} className="flex items-center gap-2 text-slate-300">
              {r.color && <span className="w-2.5 h-2.5 rounded-sm" style={{ background: r.color }} />}
              <span className="flex-1">{r.label}</span>
              <span className="font-mono text-slate-100 ml-3">{r.value}</span>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

// ================= SMALL PIECES =================

function CacheBadge({ info, name }: { info: DashboardCacheInfo; name: string }) {
  return (
    <div
      title={`${name} snapshot read from storage at ${timeOf(info.snapshotTakenAtUtc)}; auto-expires at ${timeOf(
        info.expiresAtUtc
      )} (any write invalidates it earlier).`}
      className={`flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-[11px] border ${
        info.servedFromCache
          ? 'bg-slate-900 border-slate-700 text-slate-300'
          : 'bg-indigo-500/10 border-indigo-500/30 text-indigo-200'
      }`}
    >
      <Database className="w-3 h-3" />
      {name}: {info.servedFromCache ? 'cache' : 'storage'} · {timeOf(info.snapshotTakenAtUtc)}
    </div>
  );
}

function LabelChip({
  active,
  onClick,
  text,
  count,
}: {
  active: boolean;
  onClick: () => void;
  text: string;
  count?: number;
}) {
  return (
    <button
      onClick={onClick}
      className={`text-xs px-3 py-1.5 rounded-full border transition ${
        active
          ? 'bg-indigo-600 border-indigo-500 text-white'
          : 'bg-slate-900 border-slate-800 text-slate-300 hover:bg-slate-800'
      }`}
    >
      {text}
      {count !== undefined && <span className={`ml-1.5 ${active ? 'text-indigo-200' : 'text-slate-500'}`}>{count}</span>}
    </button>
  );
}

function Card({ title, icon, children, className = '' }: { title: string; icon: React.ReactNode; children: React.ReactNode; className?: string }) {
  return (
    <div className={`rounded-2xl border border-slate-800 bg-slate-900/50 p-5 ${className}`}>
      <div className="flex items-center gap-2 mb-4 text-sm font-semibold text-slate-200">
        {icon}
        {title}
      </div>
      {children}
    </div>
  );
}

function Legend({ items }: { items: { label: string; color: string }[] }) {
  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-[11px] text-slate-400">
      {items.map((i) => (
        <span key={i.label} className="flex items-center gap-1.5">
          <span className="w-2.5 h-2.5 rounded-sm" style={{ background: i.color }} />
          {i.label}
        </span>
      ))}
    </div>
  );
}

// ================= 1. GENDER =================

function GenderCard({ data, loading }: { data: DemographicsDashboard | null; loading: boolean }) {
  const total = data?.filteredPersonas ?? 0;
  return (
    <Card title="Gender Distribution" icon={<Users className="w-4 h-4 text-indigo-400" />} className="lg:col-span-2">
      {!data ? (
        <div className="text-sm text-slate-500">{loading ? 'Loading…' : 'Could not be loaded.'}</div>
      ) : total === 0 ? (
        <div className="text-sm text-slate-500">No personas in this group.</div>
      ) : (
        <div className="space-y-5">
          <div className="flex items-baseline gap-2">
            <span className="text-3xl font-bold text-slate-100">{fmt(total)}</span>
            <span className="text-xs text-slate-400">
              personas{data.label ? ` in #${data.label}` : ''} · of {fmt(data.totalPersonas)} total
            </span>
          </div>

          {/* Part-to-whole: one segmented bar with 2px surface gaps */}
          <div className="flex h-4 w-full gap-[2px] rounded overflow-hidden">
            {data.genders.map((g) => (
              <div
                key={g.gender}
                title={`${g.gender}: ${g.count} (${g.percentage}%)`}
                style={{ width: `${g.percentage}%`, background: genderColor(g.gender) }}
              />
            ))}
          </div>

          <div className="space-y-2.5">
            {data.genders.map((g) => (
              <div key={g.gender} className="flex items-center gap-3 text-sm">
                <span className="w-2.5 h-2.5 rounded-sm shrink-0" style={{ background: genderColor(g.gender) }} />
                <span className="flex-1 text-slate-300">{g.gender}</span>
                <span className="font-mono text-slate-100">{g.count}</span>
                <span className="w-14 text-right font-mono text-slate-400">{g.percentage}%</span>
              </div>
            ))}
          </div>
        </div>
      )}
    </Card>
  );
}

// ================= 2. AGE =================

function AgeCard({
  data,
  loading,
  onTip,
  onHideTip,
}: {
  data: DemographicsDashboard | null;
  loading: boolean;
  onTip: (e: React.MouseEvent, title: string, rows: TooltipState['rows']) => void;
  onHideTip: () => void;
}) {
  const buckets = data?.ageBuckets ?? [];
  const maxCount = Math.max(1, ...buckets.map((b) => b.count));
  const genderOrder = data?.genders.map((g) => g.gender) ?? [];
  const chartHeight = 180;

  // Y axis: a few round ticks
  const step = maxCount <= 5 ? 1 : Math.ceil(maxCount / 4);
  const yMax = Math.ceil(maxCount / step) * step;
  const ticks = Array.from({ length: yMax / step + 1 }, (_, i) => i * step);

  return (
    <Card title="Age Distribution" icon={<Activity className="w-4 h-4 text-indigo-400" />} className="lg:col-span-3">
      {!data ? (
        <div className="text-sm text-slate-500">{loading ? 'Loading…' : 'Could not be loaded.'}</div>
      ) : data.filteredPersonas === 0 ? (
        <div className="text-sm text-slate-500">No personas in this group.</div>
      ) : (
        <div className="space-y-4">
          <div className="flex flex-wrap gap-6 text-xs">
            <Stat label="Mean" value={data.ageSummary ? data.ageSummary.mean.toFixed(1) : '–'} />
            <Stat label="Median" value={data.ageSummary ? String(data.ageSummary.median) : '–'} />
            <Stat label="Range" value={data.ageSummary ? `${data.ageSummary.min}–${data.ageSummary.max}` : '–'} />
          </div>

          <div className="flex gap-2 pt-3">
            {/* Y axis */}
            <div className="relative w-6 shrink-0" style={{ height: chartHeight }}>
              {ticks.map((t) => (
                <span
                  key={t}
                  className="absolute right-0 text-[10px] text-slate-500"
                  style={{ bottom: `${(t / yMax) * 100}%`, transform: 'translateY(50%)' }}
                >
                  {t}
                </span>
              ))}
            </div>

            <div className="flex-1">
              <div className="relative" style={{ height: chartHeight }}>
                {/* recessive gridlines */}
                {ticks.map((t) => (
                  <div
                    key={t}
                    className="absolute left-0 right-0 border-t border-slate-800"
                    style={{ bottom: `${(t / yMax) * 100}%` }}
                  />
                ))}
                <div className="absolute inset-0 flex items-end gap-2 px-1">
                  {buckets.map((b) => (
                    <div
                      key={b.range}
                      className="flex-1 h-full flex flex-col justify-end items-center cursor-default"
                      onMouseMove={(e) =>
                        onTip(e, `Age ${b.range}`, [
                          { label: 'Total', value: String(b.count) },
                          ...genderOrder
                            .filter((g) => b.byGender[g])
                            .map((g) => ({ label: g, value: String(b.byGender[g]), color: genderColor(g) })),
                        ])
                      }
                      onMouseLeave={onHideTip}
                    >
                      <div
                        className="relative w-full max-w-12 flex flex-col-reverse gap-[2px] rounded-t"
                        style={{ height: `${(b.count / yMax) * 100}%` }}
                      >
                        {b.count > 0 && (
                          <span className="absolute -top-4 left-0 right-0 text-center text-[10px] text-slate-400">
                            {b.count}
                          </span>
                        )}
                        {genderOrder
                          .filter((g) => b.byGender[g])
                          .map((g) => (
                            <div
                              key={g}
                              className="last:rounded-t"
                              style={{ flexGrow: b.byGender[g], flexBasis: 0, background: genderColor(g) }}
                            />
                          ))}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
              <div className="flex gap-2 px-1 mt-1.5 border-t border-slate-700 pt-1.5">
                {buckets.map((b) => (
                  <span key={b.range} className="flex-1 text-center text-[10px] text-slate-400">
                    {b.range}
                  </span>
                ))}
              </div>
            </div>
          </div>

          <Legend items={genderOrder.map((g) => ({ label: g, color: genderColor(g) }))} />
        </div>
      )}
    </Card>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <div className="text-slate-500">{label}</div>
      <div className="text-lg font-semibold text-slate-100">{value}</div>
    </div>
  );
}

// ================= 3. TOKENS =================

function TokenHeroRow({ data }: { data: TokenUsageDashboard }) {
  const { totals, savings } = data;
  const parts = [
    { key: 'input', label: 'Input', value: totals.inputTokens, color: TOKEN_COLORS.input },
    { key: 'output', label: 'Output', value: totals.outputTokens, color: TOKEN_COLORS.output },
    { key: 'compaction', label: 'Compaction', value: totals.compactionTokens, color: TOKEN_COLORS.compaction },
  ];
  const denom = Math.max(1, totals.totalTokens);

  return (
    <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-4 gap-4">
      {/* Total spent + split */}
      <div className="md:col-span-2 rounded-2xl border border-slate-800 bg-slate-900/50 p-5">
        <div className="text-xs text-slate-400">Total tokens spent</div>
        <div className="text-4xl font-bold text-slate-100 mt-1">{fmt(totals.totalTokens)}</div>
        <div className="flex h-2.5 w-full gap-[2px] rounded overflow-hidden mt-4">
          {parts
            .filter((p) => p.value > 0)
            .map((p) => (
              <div
                key={p.key}
                title={`${p.label}: ${fmt(p.value)}`}
                style={{ width: `${(p.value / denom) * 100}%`, background: p.color }}
              />
            ))}
        </div>
        <div className="grid grid-cols-3 gap-3 mt-3">
          {parts.map((p) => (
            <div key={p.key}>
              <div className="flex items-center gap-1.5 text-[11px] text-slate-400">
                <span className="w-2.5 h-2.5 rounded-sm" style={{ background: p.color }} />
                {p.label}
              </div>
              <div className="text-sm font-mono text-slate-100 mt-0.5">{fmt(p.value)}</div>
              <div className="text-[10px] text-slate-500">{((p.value / denom) * 100).toFixed(1)}%</div>
            </div>
          ))}
        </div>
      </div>

      {/* Net savings */}
      <div className="rounded-2xl border border-slate-800 bg-slate-900/50 p-5">
        <div className="text-xs text-slate-400 flex items-center gap-1.5">
          <PiggyBank className="w-3.5 h-3.5" style={{ color: GOOD_COLOR }} />
          Net tokens saved by compaction
        </div>
        <div className="text-3xl font-bold text-slate-100 mt-1">{fmt(savings.netTokensSaved)}</div>
        <div className="text-xs mt-1 flex items-center gap-1" style={{ color: savings.netTokensSaved >= 0 ? GOOD_COLOR : '#eb6263' }}>
          <ArrowDownRight className="w-3.5 h-3.5" />
          {savings.netSavedPercentage}% less input than full-history prompts
        </div>
        <div className="text-[11px] text-slate-500 mt-3">
          Estimated · {savings.compactedSessionCount} compacted session(s), {fmt(savings.compactedMessageCount)} messages folded into
          summaries
        </div>
      </div>

      {/* Activity */}
      <div className="rounded-2xl border border-slate-800 bg-slate-900/50 p-5">
        <div className="text-xs text-slate-400 flex items-center gap-1.5">
          <MessageSquare className="w-3.5 h-3.5" />
          Activity
        </div>
        <div className="text-3xl font-bold text-slate-100 mt-1">{fmt(data.sessionCount)}</div>
        <div className="text-xs text-slate-400">chat sessions ({data.groupSessionCount} group)</div>
        <div className="grid grid-cols-2 gap-2 mt-3 text-[11px] text-slate-400">
          <div>
            <div className="font-mono text-sm text-slate-100">{fmt(data.messageCount)}</div>
            messages
          </div>
          <div>
            <div className="font-mono text-sm text-slate-100">{fmt(data.arenaSessionCount)}</div>
            arena runs
          </div>
        </div>
        <div
          className="text-[11px] text-slate-500 mt-2"
          title="Measured = token counts reported by the provider. Estimated = derived from text length (chars / 4)."
        >
          {data.measuredReplyCount} measured / {data.estimatedReplyCount} estimated replies
        </div>
      </div>
    </div>
  );
}

function SavingsCard({ data }: { data: TokenUsageDashboard }) {
  const s = data.savings;
  const actualInput = data.totals.inputTokens;
  const max = Math.max(1, s.uncompressedInputTokens, actualInput);

  const rows: { label: string; value: number; sign?: string; hint: string }[] = [
    {
      label: 'Tokens kept out of prompts',
      value: s.grossTokensAvoided,
      sign: '+',
      hint: 'History older than the 8-message sliding window that was not resent on each turn.',
    },
    {
      label: 'Rolling summary overhead',
      value: s.summaryOverheadTokens,
      sign: '−',
      hint: 'Summary text injected into those prompts instead of the full history.',
    },
    {
      label: 'Compaction LLM calls',
      value: s.compactionCostTokens,
      sign: '−',
      hint: 'Tokens spent generating the rolling summaries.',
    },
  ];

  return (
    <Card title="Compaction Savings" icon={<Layers className="w-4 h-4 text-indigo-400" />}>
      <div className="space-y-4">
        {/* Same-unit comparison on one axis */}
        <div className="space-y-2">
          <CompareBar label="Input without compaction" value={s.uncompressedInputTokens} max={max} color="#475569" />
          <CompareBar label="Actual input" value={actualInput} max={max} color={TOKEN_COLORS.input} />
        </div>

        <div className="divide-y divide-slate-800 border-t border-slate-800">
          {rows.map((r) => (
            <div key={r.label} className="flex items-center justify-between py-2 text-sm" title={r.hint}>
              <span className="text-slate-300">{r.label}</span>
              <span className="font-mono text-slate-200">
                {r.sign}
                {fmt(r.value)}
              </span>
            </div>
          ))}
          <div className="flex items-center justify-between py-2 text-sm font-semibold">
            <span className="text-slate-100">Net saved</span>
            <span className="font-mono text-slate-100">{fmt(s.netTokensSaved)}</span>
          </div>
        </div>

        <div className="rounded-xl bg-slate-950/60 border border-slate-800 p-3 text-xs text-slate-400">
          <div className="flex items-center justify-between">
            <span>Next-turn context (all sessions, stored metrics)</span>
            <span className="font-mono text-slate-200">
              {fmt(s.currentContextTokens)} / {fmt(s.currentRawContextTokens)}
            </span>
          </div>
          <div className="mt-1 text-slate-500">
            Each session's next prompt is {s.currentContextSavedPercentage}% smaller than sending its raw history.
          </div>
        </div>
      </div>
    </Card>
  );
}

function CompareBar({ label, value, max, color }: { label: string; value: number; max: number; color: string }) {
  return (
    <div>
      <div className="flex items-center justify-between text-[11px] text-slate-400 mb-1">
        <span>{label}</span>
        <span className="font-mono text-slate-200">{fmt(value)}</span>
      </div>
      <div className="h-2.5 w-full rounded bg-slate-800/60">
        <div className="h-full rounded" style={{ width: `${(value / max) * 100}%`, background: color }} />
      </div>
    </div>
  );
}

function ModelCard({ data }: { data: TokenUsageDashboard }) {
  const max = Math.max(1, ...data.byModel.map((m) => m.totalTokens));
  return (
    <Card title="By Model" icon={<Coins className="w-4 h-4 text-indigo-400" />}>
      {data.byModel.length === 0 ? (
        <div className="text-sm text-slate-500">No assistant replies yet.</div>
      ) : (
        <div className="space-y-3">
          {data.byModel.map((m) => (
            <div key={`${m.provider}:${m.model}`}>
              <div className="flex items-center justify-between gap-3 text-xs">
                <div className="min-w-0">
                  <div className="text-slate-200 truncate" title={m.model}>
                    {m.model}
                  </div>
                  <div className="text-[10px] text-slate-500">
                    {m.provider} · {fmt(m.calls)} calls
                  </div>
                </div>
                <span className="font-mono text-slate-100 shrink-0">{fmt(m.totalTokens)}</span>
              </div>
              <div className="flex h-2 gap-[2px] mt-1.5" style={{ width: `${(m.totalTokens / max) * 100}%` }}>
                {m.inputTokens > 0 && (
                  <div
                    className="h-full rounded-l"
                    title={`Input: ${fmt(m.inputTokens)}`}
                    style={{ flexGrow: m.inputTokens, flexBasis: 0, background: TOKEN_COLORS.input }}
                  />
                )}
                {m.outputTokens > 0 && (
                  <div
                    className="h-full rounded-r"
                    title={`Output: ${fmt(m.outputTokens)}`}
                    style={{ flexGrow: m.outputTokens, flexBasis: 0, background: TOKEN_COLORS.output }}
                  />
                )}
              </div>
            </div>
          ))}
          <Legend
            items={[
              { label: 'Input', color: TOKEN_COLORS.input },
              { label: 'Output', color: TOKEN_COLORS.output },
            ]}
          />
        </div>
      )}
    </Card>
  );
}

function SessionsTable({
  data,
  onTip,
  onHideTip,
}: {
  data: TokenUsageDashboard;
  onTip: (e: React.MouseEvent, title: string, rows: TooltipState['rows']) => void;
  onHideTip: () => void;
}) {
  const [showAll, setShowAll] = useState(false);
  const max = Math.max(1, ...data.sessions.map((s) => s.totalTokens));
  const rows = showAll ? data.sessions : data.sessions.slice(0, 10);

  return (
    <Card title="Per-Chat Breakdown" icon={<MessageSquare className="w-4 h-4 text-indigo-400" />}>
      {data.sessions.length === 0 ? (
        <div className="text-sm text-slate-500">No chat sessions yet.</div>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead>
              <tr className="text-slate-500 text-left border-b border-slate-800">
                <th className="py-2 pr-3 font-medium">Chat</th>
                <th className="py-2 px-3 font-medium text-right">Msgs</th>
                <th className="py-2 px-3 font-medium text-right">Input</th>
                <th className="py-2 px-3 font-medium text-right">Output</th>
                <th className="py-2 px-3 font-medium text-right">Compaction</th>
                <th className="py-2 px-3 font-medium text-right">Total</th>
                <th className="py-2 px-3 font-medium w-40">Split</th>
                <th className="py-2 pl-3 font-medium text-right">Net saved</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((s) => (
                <tr key={s.sessionId} className="border-b border-slate-800/60 hover:bg-slate-800/30">
                  <td className="py-2 pr-3">
                    <div className="flex items-center gap-2 min-w-0">
                      <span className="shrink-0">{s.participants.map((p) => p.avatarEmoji).join('')}</span>
                      <span className="truncate text-slate-200 max-w-[260px]" title={s.title}>
                        {s.title}
                      </span>
                      {s.isGroupChat && (
                        <span className="text-[10px] px-1.5 py-0.5 rounded bg-slate-800 text-slate-400 shrink-0">group</span>
                      )}
                    </div>
                  </td>
                  <td className="py-2 px-3 text-right font-mono text-slate-400">{s.messageCount}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200">{fmt(s.inputTokens)}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200">{fmt(s.outputTokens)}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-400">{fmt(s.compactionTokens)}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-100 font-semibold">{fmt(s.totalTokens)}</td>
                  <td className="py-2 px-3">
                    <div
                      className="flex h-2 gap-[2px] py-2 -my-2 cursor-default"
                      style={{ width: `${(s.totalTokens / max) * 100}%`, minWidth: s.totalTokens > 0 ? 4 : 0 }}
                      onMouseMove={(e) =>
                        onTip(e, s.title, [
                          { label: 'Input', value: fmt(s.inputTokens), color: TOKEN_COLORS.input },
                          { label: 'Output', value: fmt(s.outputTokens), color: TOKEN_COLORS.output },
                          { label: 'Compaction', value: fmt(s.compactionTokens), color: TOKEN_COLORS.compaction },
                          { label: 'Replies', value: String(s.assistantReplies) },
                        ])
                      }
                      onMouseLeave={onHideTip}
                    >
                      {[
                        { v: s.inputTokens, c: TOKEN_COLORS.input },
                        { v: s.outputTokens, c: TOKEN_COLORS.output },
                        { v: s.compactionTokens, c: TOKEN_COLORS.compaction },
                      ]
                        .filter((p) => p.v > 0)
                        .map((p, i) => (
                          <div key={i} className="h-2 rounded-sm" style={{ flexGrow: p.v, flexBasis: 0, background: p.c }} />
                        ))}
                    </div>
                  </td>
                  <td className="py-2 pl-3 text-right font-mono text-slate-200">
                    {s.netTokensSaved !== 0 ? fmt(s.netTokensSaved) : '–'}
                    {s.compactedMessageCount > 0 && (
                      <div className="text-[10px] text-slate-500">{s.compactedMessageCount} msgs summarized</div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between mt-3">
            <Legend
              items={[
                { label: 'Input', color: TOKEN_COLORS.input },
                { label: 'Output', color: TOKEN_COLORS.output },
                { label: 'Compaction', color: TOKEN_COLORS.compaction },
              ]}
            />
            {data.sessions.length > 10 && (
              <button onClick={() => setShowAll((v) => !v)} className="text-xs text-indigo-300 hover:text-indigo-200">
                {showAll ? 'Show top 10' : `Show all ${data.sessions.length}`}
              </button>
            )}
          </div>
        </div>
      )}
    </Card>
  );
}
