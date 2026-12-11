'use client'

import Link from 'next/link'
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import AdminShell from './AdminShell'
import AuditTimeline from './AuditTimeline'
import { CountUp, formatInt, fxOrder } from './motion'
import { monthlyEquivalent } from '@/lib/billing'
import { ONBOARDING_STEPS } from '@/lib/onboarding-steps'
import { ReminderButton, billingPillClass, billingSummary, daysUntil } from './BillingDialog'
import { storeFlags, wantsUpgrade } from './LojasClient'
import { findPlan } from '@/lib/plans'
import { referralSummary } from '@/lib/marketing'
import { MONTH_GOAL, daysLeftInMonth, isActiveStore } from '@/lib/prospeccao'
import {
  fetchPlatformAudit,
  fetchPlatformOverview,
  fetchPlatformStores,
  fetchPlatformTraffic,
  probeServiceHealth,
  type AuditEntry,
  type HealthProbe,
  type PlatformStore,
  type PlatformStoreActivity,
  type TrafficSummary,
} from '@/lib/admin-api'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
const number = new Intl.NumberFormat('pt-BR')
const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 0 })
const HIDDEN_KEY = 'wa-admin-hidden-stores'
const DAY_MS = 86_400_000
/** Mesmo prazo do catalog-api (Signup:AbandonAfterDays) para avisar antes da desativação. */
const ABANDON_AFTER_DAYS = 7

interface DashboardData {
  stores: PlatformStore[]
  activity: Map<string, PlatformStoreActivity>
  audit: AuditEntry[] | null
  traffic: TrafficSummary | null
  health: HealthProbe[]
}

const formatMoney = (n: number) => currency.format(n)

function Kpi({ icon, label, value, format = formatInt, hint, tone = 'brand' }: {
  icon: string
  label: string
  value: number
  format?: (n: number) => string
  hint?: string
  tone?: 'brand' | 'success' | 'accent' | 'error'
}) {
  return (
    <div className={`wa-card wa-panel wa-kpi tone-${tone}`}>
      <div className="wa-kpi-top">
        <span className="wa-kpi-label">{label}</span>
        <span className="wa-kpi-icon" aria-hidden>{icon}</span>
      </div>
      <span className="wa-kpi-value"><CountUp value={value} format={format} /></span>
      {hint && <span className="wa-kpi-hint">{hint}</span>}
    </div>
  )
}

function Panel({ title, note, children, className = '' }: { title: string; note?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`wa-card wa-panel ${className}`}>
      <div className="wa-panel-head">
        <h2 className="wa-panel-title">{title}</h2>
        {note && <span className="wa-panel-note">{note}</span>}
      </div>
      {children}
    </section>
  )
}

function readHidden(): Set<string> {
  try {
    return new Set(JSON.parse(localStorage.getItem(HIDDEN_KEY) || '[]') as string[])
  } catch {
    return new Set()
  }
}

/** Início da semana (segunda-feira, horário local) de uma data. */
function weekStart(d: Date) {
  const day = new Date(d.getFullYear(), d.getMonth(), d.getDate())
  const dow = (day.getDay() + 6) % 7
  day.setDate(day.getDate() - dow)
  return day
}

export default function DashboardClient() {
  const [data, setData] = useState<DashboardData>({ stores: [], activity: new Map(), audit: null, traffic: null, health: [] })
  const [hidden, setHidden] = useState<Set<string>>(new Set())
  const [loading, setLoading] = useState(true)
  const [updatedAt, setUpdatedAt] = useState<Date | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    setHidden(readHidden())
    const [stores, overview, audit, traffic, health] = await Promise.allSettled([
      fetchPlatformStores(),
      fetchPlatformOverview(),
      fetchPlatformAudit(12),
      fetchPlatformTraffic(7),
      probeServiceHealth(),
    ])
    setData({
      stores: stores.status === 'fulfilled' ? stores.value : [],
      activity: new Map((overview.status === 'fulfilled' ? overview.value : []).map((a) => [a.platformStoreId, a])),
      audit: audit.status === 'fulfilled' ? audit.value : [],
      traffic: traffic.status === 'fulfilled' ? traffic.value : null,
      health: health.status === 'fulfilled' ? health.value : [],
    })
    setUpdatedAt(new Date())
    setLoading(false)
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const m = useMemo(() => {
    const now = Date.now()
    const stores = data.stores.filter((s) => !hidden.has(s.id))
    const act = (s: PlatformStore) => data.activity.get(s.id)
    const paying = stores.filter((s) => s.active && !s.courtesy && Number(s.monthlyFee) > 0)
    const trial = stores.filter((s) => s.active && s.courtesy)
    const flags = stores.map((s) => ({ s, f: storeFlags(s) }))
    const created = (s: PlatformStore) => (s.createdAt ? new Date(s.createdAt).getTime() : 0)

    // Lojas que serão desativadas por abandono em breve (dono nunca entrou).
    const nearAbandon = stores
      .filter((s) => s.active && !s.lastAccessAt && (s.plan === 'teste' || s.plan === 'starter') && created(s) > 0)
      .map((s) => ({ s, left: ABANDON_AFTER_DAYS - Math.floor((now - created(s)) / DAY_MS) }))
      .filter((x) => x.left >= 0 && x.left <= 2)

    // Cadastros por semana (8 semanas).
    const thisWeek = weekStart(new Date())
    const weeks = Array.from({ length: 8 }, (_, i) => {
      const start = new Date(thisWeek)
      start.setDate(start.getDate() - (7 - i) * 7)
      const end = new Date(start)
      end.setDate(end.getDate() + 7)
      return {
        label: start.toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit' }),
        count: stores.filter((s) => created(s) >= start.getTime() && created(s) < end.getTime()).length,
      }
    })

    const funnel = [
      { label: 'Cadastradas', value: stores.length },
      { label: 'Dono entrou no painel', value: stores.filter((s) => s.lastAccessAt).length },
      { label: 'Cadastrou produto próprio', value: stores.filter((s) => (act(s)?.ownProducts ?? 0) > 0).length },
      { label: 'Recebeu pedido', value: stores.filter((s) => (act(s)?.ordersTotal ?? 0) > 0).length },
    ]

    // Checklist "Complete sua loja": em que etapa os lojistas (lojas ativas) estão parados.
    const activeStores = stores.filter((s) => s.active)
    const tracked = activeStores.filter((s) => act(s)?.onboardingTotal != null)
    const onboardingDone = tracked.filter((s) => !act(s)?.onboardingFirstPending)
    const onboardingSteps = ONBOARDING_STEPS.map((step) => ({
      ...step,
      stores: tracked.filter((s) => act(s)?.onboardingFirstPending === step.id),
    }))
    const onboarding = {
      tracked: tracked.length,
      completed: onboardingDone.length,
      untracked: activeStores.length - tracked.length,
      steps: onboardingSteps,
      maxStuck: Math.max(1, ...onboardingSteps.map((x) => x.stores.length)),
    }

    const ranking = stores
      .map((s) => ({ s, orders: act(s)?.orders30d ?? 0, views: act(s)?.menuViews30d ?? 0 }))
      .filter((x) => x.orders > 0 || x.views > 0)
      .sort((a, b) => b.orders - a.orders || b.views - a.views)
      .slice(0, 10)

    return {
      total: stores.length,
      hiddenCount: data.stores.length - stores.length,
      paying,
      trial,
      blocked: flags.filter((x) => x.f.blocked || x.f.abandoned).map((x) => x.s),
      overdue: flags.filter((x) => x.f.overdue).map((x) => x.s),
      trialEnding: flags.filter((x) => x.f.trial).map((x) => x.s),
      nearAbandon,
      // Plano por volume: lojista pediu outro plano ou passou do limite do mês.
      upgrades: stores.filter((s) => wantsUpgrade(s, act(s))).map((s) => ({ s, a: act(s) })),
      // "Indique e ganhe": indicada pagou e o crédito de quem indicou ainda não foi aplicado.
      referralCredits: referralSummary(data.stores).pending,
      mrr: paying.reduce((sum, s) => sum + monthlyEquivalent(s), 0),
      signups30: stores.filter((s) => now - created(s) <= 30 * DAY_MS).length,
      signups7: stores.filter((s) => now - created(s) <= 7 * DAY_MS).length,
      orders30: stores.reduce((sum, s) => sum + (act(s)?.orders30d ?? 0), 0),
      storesWithOrders: stores.filter((s) => (act(s)?.orders30d ?? 0) > 0).length,
      weeks,
      funnel,
      ranking,
      onboarding,
    }
  }, [data, hidden])

  const offline = data.health.filter((h) => !h.ok)
  const actionCount = m.overdue.length + m.trialEnding.length + m.blocked.length + m.nearAbandon.length + m.upgrades.length + m.referralCredits.length + offline.length
  const maxWeek = Math.max(1, ...m.weeks.map((w) => w.count))
  const daily = data.traffic?.daily ?? []
  const maxDaily = daily.reduce((max, d) => Math.max(max, d.pageviews), 1)
  const funnelBase = Math.max(1, m.funnel[0].value)

  const activeForGoal = data.stores.filter((s) => isActiveStore(s, data.activity.get(s.id))).length

  const storeLink = (s: PlatformStore) => (
    <Link href={`/admin/lojas/${s.id}`} className="truncate font-semibold hover:underline">{s.name}</Link>
  )

  return (
    <AdminShell
      title="Dashboard"
      subtitle="Visão geral do negócio"
      actions={
        <button type="button" onClick={() => void load()} disabled={loading} className="wa-btn wa-btn-ghost">
          <span className={`wa-dash-refresh${loading ? ' is-spinning' : ''}`} aria-hidden>↻</span>
          {loading ? 'Atualizando…' : 'Atualizar'}
        </button>
      }
      contentClassName={`wa-fx${loading ? ' is-loading' : ''}`}
    >
      <Link href="/admin/prospeccao" className="wa-card wa-panel wa-pp-goal wa-dash-goal mb-6 block hover:border-[var(--brand-light)]">
        <div className="wa-pp-goal-head">
          <p className="wa-pp-goal-value">
            🎯 Meta do mês: <strong>{loading && !updatedAt ? '…' : <CountUp value={activeForGoal} format={formatInt} />}</strong> de {MONTH_GOAL} lojas ativas
          </p>
          <span className="wa-pp-goal-sub">{daysLeftInMonth()} dia(s) restantes · abrir Prospecção →</span>
        </div>
        <div className="wa-pp-goal-bar" aria-hidden><i style={{ width: `${Math.min(100, (activeForGoal / MONTH_GOAL) * 100)}%` }} /></div>
      </Link>

      <div className="wa-grid wa-kpis mb-8">
        <Kpi icon="💰" label="Receita recorrente" value={m.mrr} format={formatMoney} hint={`${m.paying.length} loja(s) pagante(s)`} tone={m.overdue.length ? 'accent' : 'success'} />
        <Kpi icon="🏪" label="Lojas" value={m.total} hint={`${m.paying.length} pagantes · ${m.trial.length} em teste · ${m.blocked.length} fora do ar`} />
        <Kpi icon="✨" label="Cadastros (30 dias)" value={m.signups30} hint={`${m.signups7} nos últimos 7 dias`} />
        <Kpi icon="🧾" label="Pedidos (30 dias)" value={m.orders30} hint={`em ${m.storesWithOrders} loja(s)`} />
      </div>

      <div className="wa-grid wa-cols-2 mb-8">
        <Panel title="Ações do dia" note={<span className={`wa-dash-badge${actionCount > 0 ? ' is-alert' : ''}`}>{actionCount}</span>}>
          {actionCount === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nada pendente. Tudo em dia.</p>
          ) : (
            <ul className="wa-actions-list wa-dash-stagger">
              {offline.map((h) => (
                <li key={h.label} className="is-error">
                  <span>Serviço {h.label} indisponível{h.status ? ` (HTTP ${h.status})` : ''}</span>
                </li>
              ))}
              {m.overdue.map((s) => (
                <li key={`o-${s.id}`}>
                  <span className="min-w-0">{storeLink(s)} <span className={billingPillClass('error')}>{billingSummary(s).label}</span></span>
                  <ReminderButton store={s} className="wa-btn wa-btn-ghost wa-btn-sm" />
                </li>
              ))}
              {m.trialEnding.map((s) => (
                <li key={`t-${s.id}`}>
                  <span className="min-w-0">{storeLink(s)} <span className={billingPillClass('warn')}>{billingSummary(s).label}</span></span>
                  <ReminderButton store={s} className="wa-btn wa-btn-ghost wa-btn-sm" />
                </li>
              ))}
              {m.blocked.map((s) => (
                <li key={`b-${s.id}`}>
                  <span className="min-w-0">{storeLink(s)} <span className={billingPillClass('error')}>{billingSummary(s).label}</span></span>
                  <Link href={`/admin/lojas/${s.id}#cobranca`} className="wa-btn wa-btn-ghost wa-btn-sm">Resolver</Link>
                </li>
              ))}
              {m.upgrades.map(({ s, a }) => {
                const requested = findPlan(s.requestedPlan)
                const plan = findPlan(s.plan)
                return (
                  <li key={`u-${s.id}`}>
                    <span className="min-w-0">
                      {storeLink(s)}{' '}
                      <span className={billingPillClass(requested ? 'ok' : 'warn')}>
                        {requested ? `Pediu o ${requested.name}` : 'Passou do limite'}
                        {a?.orderLimit != null ? ` · ${a.planOrders ?? a.ordersThisMonth ?? 0}/${a.orderLimit} pedidos no ${plan?.name ?? 'plano'}` : ''}
                      </span>
                    </span>
                    <Link href={`/admin/lojas/${s.id}#cobranca`} className="wa-btn wa-btn-ghost wa-btn-sm">
                      {requested ? 'Aplicar plano' : 'Oferecer plano'}
                    </Link>
                  </li>
                )
              })}
              {m.referralCredits.map(({ referrer, referred }) => (
                <li key={`r-${referred.id}`}>
                  <span className="min-w-0">
                    {storeLink(referrer)}{' '}
                    <span className={billingPillClass('ok')}>Ganhou 1 mês grátis · {referred.name} pagou</span>
                  </span>
                  <Link href={`/admin/lojas/${referrer.id}#indicacoes`} className="wa-btn wa-btn-ghost wa-btn-sm">Aplicar crédito</Link>
                </li>
              ))}
              {m.nearAbandon.map(({ s, left }) => (
                <li key={`a-${s.id}`}>
                  <span className="min-w-0">
                    {storeLink(s)}{' '}
                    <span className={billingPillClass('warn')}>
                      {left === 0 ? 'Desativa hoje' : `Desativa em ${left} dia(s)`} · dono nunca entrou
                    </span>
                  </span>
                  <Link href={`/admin/lojas/${s.id}#usuarios`} className="wa-btn wa-btn-ghost wa-btn-sm">Contatar</Link>
                </li>
              ))}
            </ul>
          )}
        </Panel>

        <Panel title="Ativação dos lojistas" note="funil">
          <ol className="wa-funnel">
            {m.funnel.map((step) => (
              <li key={step.label}>
                <div className="wa-funnel-row">
                  <span>{step.label}</span>
                  <span>
                    <strong>{number.format(step.value)}</strong>{' '}
                    <span className="text-[var(--text-faint)]">{percent.format(step.value / funnelBase)}</span>
                  </span>
                </div>
                <div className="wa-funnel-bar"><i style={{ width: `${(step.value / funnelBase) * 100}%` }} /></div>
              </li>
            ))}
          </ol>
        </Panel>
      </div>

      <div className="wa-grid mb-8">
        <Panel
          title="Configuração das lojas"
          note={`${number.format(m.onboarding.completed)} de ${number.format(m.onboarding.tracked)} concluíram o checklist`}
        >
          {m.onboarding.tracked === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">
              Nenhuma loja enviou progresso ainda. O progresso é registrado quando o dono abre o painel da loja.
            </p>
          ) : (
            <>
              <p className="mb-3 text-sm text-[var(--text-muted)]">
                Etapa em que cada loja ativa está parada (a primeira pendente, na ordem do checklist).
                {m.onboarding.untracked > 0 && ` ${number.format(m.onboarding.untracked)} loja(s) ativa(s) ainda sem progresso registrado.`}
              </p>
              <ol className="wa-funnel">
                {m.onboarding.steps.map((step) => (
                  <li key={step.id}>
                    <div className="wa-funnel-row">
                      <span>{step.label}</span>
                      <span>
                        <strong>{number.format(step.stores.length)}</strong>{' '}
                        {step.stores.length > 0 && (
                          <span className="text-xs text-[var(--text-faint)]">
                            {step.stores.slice(0, 3).map((s) => s.name).join(', ')}
                            {step.stores.length > 3 ? '…' : ''}
                          </span>
                        )}
                      </span>
                    </div>
                    <div className="wa-funnel-bar"><i style={{ width: `${(step.stores.length / m.onboarding.maxStuck) * 100}%` }} /></div>
                  </li>
                ))}
              </ol>
            </>
          )}
        </Panel>
      </div>

      <div className="wa-grid wa-cols-2 mb-8">
        <Panel title="Pedidos por loja (30 dias)" note={<Link href="/admin/lojas" className="text-[var(--brand-light)]">ver lojas →</Link>}>
          {m.ranking.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nenhum pedido ou acesso nos últimos 30 dias.</p>
          ) : (
            <ol className="wa-ranking wa-dash-stagger">
              {m.ranking.map(({ s, orders, views }, i) => (
                <li key={s.id} className="wa-row">
                  <span className="min-w-0">
                    <span className={`wa-rank${i < 3 ? ` is-top${i + 1}` : ''}`}>{i + 1}</span>
                    {storeLink(s)}
                  </span>
                  <span className="shrink-0 text-sm">
                    <strong>{number.format(orders)}</strong> pedidos
                    <span className="ml-2 text-xs text-[var(--text-faint)]">{number.format(views)} acessos</span>
                  </span>
                </li>
              ))}
            </ol>
          )}
        </Panel>

        <Panel title="Cadastros por semana" note="8 semanas">
          <div className="wa-chart">
            {m.weeks.map((w, wi) => (
              <div key={w.label} className="wa-chart-col" style={fxOrder(wi)}>
                <div className="wa-bar" style={{ height: `${Math.max(4, (w.count / maxWeek) * 100)}%` }} title={`Semana de ${w.label}: ${w.count} cadastro(s)`} />
                <span className="wa-chart-label">{w.label}</span>
              </div>
            ))}
          </div>
        </Panel>
      </div>

      <div className="wa-grid wa-cols-3">
        <Panel title="Atividade recente" className="wa-span-2">
          <AuditTimeline entries={data.audit} showStore empty="Nenhuma ação registrada ainda." />
        </Panel>

        <div className="grid gap-4">
          <Panel title="Saúde dos serviços" note="gateway · catalog · orders">
            <ul className="space-y-2">
              {data.health.map((h) => (
                <li key={h.label} className="wa-row">
                  <span className="text-sm">{h.label}</span>
                  <span className={`text-sm ${h.ok ? 'text-[var(--success)]' : 'text-[var(--error)]'}`}>
                    <span className={`wa-dash-dot${h.ok ? ' is-ok' : ''}`} aria-hidden />
                    {h.ok ? 'online' : `offline${h.status ? ` (${h.status})` : ''}`}
                  </span>
                </li>
              ))}
            </ul>
          </Panel>

          <Panel title="Acessos aos cardápios" note="7 dias">
            {daily.length === 0 ? (
              <p className="text-sm text-[var(--text-muted)]">Sem dados de tráfego.</p>
            ) : (
              <div className="wa-chart">
                {daily.map((d, di) => (
                  <div key={d.date} className="wa-chart-col" style={fxOrder(di)}>
                    <div className="wa-bar" style={{ height: `${Math.max(4, (d.pageviews / maxDaily) * 100)}%` }} title={`${d.date}: ${number.format(d.pageviews)} acessos`} />
                    <span className="wa-chart-label">{d.date.slice(5)}</span>
                  </div>
                ))}
              </div>
            )}
          </Panel>
        </div>
      </div>

      <p className="mt-4 text-right text-[11px] text-[var(--text-faint)]">
        {m.hiddenCount > 0 && `${m.hiddenCount} loja(s) oculta(s) na lista não entram nos números · `}
        {updatedAt ? `Atualizado às ${updatedAt.toLocaleTimeString('pt-BR')}` : 'Carregando…'}
      </p>
    </AdminShell>
  )
}
