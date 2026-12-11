'use client'

import Link from 'next/link'
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import AdminShell from './AdminShell'
import { CountUp } from './motion'
import {
  fetchLandingFunnel,
  fetchPlatformOverview,
  fetchPlatformStores,
  type LandingFunnelResponse,
  type PlatformStore,
  type PlatformStoreActivity,
} from '@/lib/admin-api'
import { landingFunnel, referralSummary, summarize, visitorProfile, type Group, type ProfileBar } from '@/lib/marketing'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
const number = new Intl.NumberFormat('pt-BR')
const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 0 })
const PERIODS = [
  { days: 30, label: '30 dias' },
  { days: 90, label: '90 dias' },
  { days: 365, label: '12 meses' },
  { days: 0, label: 'Tudo' },
]
const PERIOD_KEY = 'wa-admin-marketing-days'

function Kpi({ icon, label, value, hint, tone = 'brand' }: { icon: string; label: string; value: ReactNode; hint?: string; tone?: 'brand' | 'success' | 'accent' | 'error' }) {
  return (
    <div className={`wa-card wa-panel wa-kpi tone-${tone}`}>
      <div className="wa-kpi-top">
        <span className="wa-kpi-label">{label}</span>
        <span className="wa-kpi-icon" aria-hidden>{icon}</span>
      </div>
      <span className="wa-kpi-value">{value}</span>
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

const rate = (part: number, total: number) => (total > 0 ? percent.format(part / total) : '—')

type SortKey = 'label' | 'signups' | 'loggedIn' | 'withOrder' | 'converted' | 'paying' | 'mrr'

/** Tabela de grupos (segmento, canal, cidade…) com ordenação pelo cabeçalho. */
function GroupTable({ groups, firstColumn, empty, compact = false }: { groups: Group[]; firstColumn: string; empty: string; compact?: boolean }) {
  const [sort, setSort] = useState<{ key: SortKey; desc: boolean }>({ key: 'signups', desc: true })
  const rows = useMemo(() => {
    const list = [...groups]
    list.sort((a, b) => {
      const cmp = sort.key === 'label' ? a.label.localeCompare(b.label) : (a[sort.key] as number) - (b[sort.key] as number)
      return sort.desc ? -cmp : cmp
    })
    return list
  }, [groups, sort])
  if (!groups.length) return <p className="text-sm text-[var(--text-muted)]">{empty}</p>
  const head = (key: SortKey, label: string, num = true) => (
    <th className={num ? 'is-num' : ''} aria-sort={sort.key === key ? (sort.desc ? 'descending' : 'ascending') : undefined}>
      <button type="button" onClick={() => setSort((s) => ({ key, desc: s.key === key ? !s.desc : key !== 'label' }))}>
        {label}<span className="wa-sort" aria-hidden>{sort.key === key ? (sort.desc ? '▼' : '▲') : '↕'}</span>
      </button>
    </th>
  )
  return (
    <div className="wa-mk-table">
      <table className={`wa-table${compact ? " is-compact" : ""}`}>
        <thead>
          <tr>
            {head('label', firstColumn, false)}
            {head('signups', 'Cadastros')}
            {!compact && head('withOrder', 'Com pedido')}
            {head('converted', 'Pagaram')}
            {head('mrr', 'Receita/mês')}
          </tr>
        </thead>
        <tbody>
          {rows.map((g) => (
            <tr key={g.key}>
              <td>{g.label}</td>
              <td className="is-num">{number.format(g.signups)}</td>
              {!compact && <td className="is-num">{number.format(g.withOrder)} <span className="wa-mk-rate">{rate(g.withOrder, g.signups)}</span></td>}
              <td className="is-num">{number.format(g.converted)} <span className="wa-mk-rate">{rate(g.converted, g.signups)}</span></td>
              <td className="is-num">{g.mrr > 0 ? currency.format(g.mrr) : '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function Funnel({ steps }: { steps: { label: string; value: number }[] }) {
  const base = Math.max(1, steps[0]?.value ?? 0)
  return (
    <ol className="wa-funnel">
      {steps.map((step, i) => {
        const prev = i > 0 ? steps[i - 1].value : 0
        return (
          <li key={step.label}>
            <div className="wa-funnel-row">
              <span>{step.label}</span>
              <span>
                <strong>{number.format(step.value)}</strong>{' '}
                <span className="text-[var(--text-faint)]">
                  {i === 0 ? '' : prev > 0 ? `${percent.format(step.value / prev)} do passo anterior` : ''}
                </span>
              </span>
            </div>
            <div className="wa-funnel-bar"><i style={{ width: `${Math.min(100, (step.value / base) * 100)}%` }} /></div>
          </li>
        )
      })}
    </ol>
  )
}

/** Lista de barras do perfil dos visitantes (parte do total e, quando houver, cadastros). */
function ProfileList({ title, bars, total, empty = 'Sem dados ainda.' }: { title: string; bars: ProfileBar[]; total: number; empty?: string }) {
  const max = Math.max(1, ...bars.map((b) => b.value))
  return (
    <div>
      <h3 className="wa-mk-subtitle">{title}</h3>
      {bars.length === 0 ? (
        <p className="text-sm text-[var(--text-muted)]">{empty}</p>
      ) : (
        <ul className="wa-bars wa-mk-bars">
          {bars.map((b) => (
            <li key={b.key} title={b.signups !== undefined ? `${number.format(b.signups)} cadastro(s) · ${rate(b.signups, b.value)} das visitas` : undefined}>
              <span className="wa-bars-label">{b.label}</span>
              <span className="wa-bars-track"><span className="wa-bars-fill" style={{ width: `${(b.value / max) * 100}%` }} /></span>
              <span className="wa-bars-value">
                {number.format(b.value)} <span className="wa-mk-rate">{rate(b.value, total)}</span>
                {b.signups !== undefined && b.signups > 0 && <span className="wa-mk-rate">· {number.format(b.signups)} cad.</span>}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function readPeriod(): number {
  try {
    const raw = localStorage.getItem(PERIOD_KEY)
    const v = raw === null || raw === '' ? NaN : Number(raw)
    return PERIODS.some((p) => p.days === v) ? v : 30
  } catch {
    return 30
  }
}

export default function MarketingClient() {
  const [days, setDays] = useState(30)
  const [stores, setStores] = useState<PlatformStore[]>([])
  const [activity, setActivity] = useState<Map<string, PlatformStoreActivity>>(new Map())
  const [landing, setLanding] = useState<LandingFunnelResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [updatedAt, setUpdatedAt] = useState<Date | null>(null)

  useEffect(() => setDays(readPeriod()), [])

  const load = useCallback(async (period: number) => {
    setLoading(true)
    const [st, ov, ld] = await Promise.allSettled([
      fetchPlatformStores(),
      fetchPlatformOverview(),
      fetchLandingFunnel(period > 0 ? period : 365),
    ])
    setStores(st.status === 'fulfilled' ? st.value : [])
    setActivity(new Map((ov.status === 'fulfilled' ? ov.value : []).map((a) => [a.platformStoreId, a])))
    setLanding(ld.status === 'fulfilled' ? ld.value : null)
    setError(st.status === 'rejected' ? 'Não foi possível carregar as lojas.' : '')
    setUpdatedAt(new Date())
    setLoading(false)
  }, [])

  useEffect(() => {
    void load(days)
  }, [load, days])

  const choosePeriod = (value: number) => {
    setDays(value)
    try { localStorage.setItem(PERIOD_KEY, String(value)) } catch { /* ignora */ }
  }

  const m = useMemo(() => summarize(stores, activity, days), [stores, activity, days])
  const funnel = useMemo(
    () => landingFunnel(landing?.rows ?? [], landing?.enabled ?? false, days > 0 ? days : 365),
    [landing, days],
  )
  const signupDelta = m.previousSignups !== null && m.previousSignups > 0
    ? (m.signups - m.previousSignups) / m.previousSignups
    : null
  const maxVisits = Math.max(1, ...funnel.daily.map((d) => d.visits))
  const maxPlanMrr = Math.max(1, ...m.byPlan.map((p) => p.mrr))
  const hasLandingData = funnel.steps.some((s) => s.value > 0)
  const profile = useMemo(() => visitorProfile(landing?.rows ?? []), [landing])
  const referrals = useMemo(() => referralSummary(stores), [stores])
  const maxHour = Math.max(1, ...profile.hours)
  const storeLink = (s: PlatformStore) => (
    <Link href={`/admin/lojas/${s.id}`} className="font-semibold hover:underline">{s.name}</Link>
  )

  return (
    <AdminShell
      title="Marketing"
      subtitle="De onde vêm os lojistas, quem vira pagante e onde a landing perde gente"
      actions={
        <button type="button" onClick={() => void load(days)} disabled={loading} className="wa-btn wa-btn-ghost">
          <span className={`wa-dash-refresh${loading ? ' is-spinning' : ''}`} aria-hidden>↻</span>
          {loading ? 'Atualizando…' : 'Atualizar'}
        </button>
      }
      contentClassName={`wa-fx${loading ? ' is-loading' : ''}`}
    >
      <div className="wa-tabs wa-mk-period" role="tablist" aria-label="Período">
        {PERIODS.map((p) => (
          <button key={p.days} type="button" role="tab" aria-selected={days === p.days} className={`wa-tab${days === p.days ? ' is-active' : ''}`} onClick={() => choosePeriod(p.days)}>
            {p.label}
          </button>
        ))}
      </div>

      {error && <p className="wa-alert mb-4" role="alert">{error}</p>}

      <div className="wa-grid wa-kpis wa-mk-kpis mb-8">
        <Kpi
          icon="✨"
          label="Cadastros"
          value={<CountUp value={m.signups} />}
          hint={m.previousSignups === null
            ? m.periodLabel
            : `${m.periodLabel} · ${signupDelta === null ? `${number.format(m.previousSignups)} no período anterior` : `${signupDelta >= 0 ? '+' : ''}${percent.format(signupDelta)} vs. período anterior`}`}
        />
        <Kpi
          icon="🎯"
          label="Teste → pago"
          value={m.conversion.eligible ? <CountUp value={m.conversion.converted / m.conversion.eligible} format={(n) => percent.format(n)} /> : '—'}
          hint={m.conversion.eligible
            ? `${number.format(m.conversion.converted)} de ${number.format(m.conversion.eligible)} com o teste encerrado`
            : 'nenhum teste encerrado no período'}
          tone="success"
        />
        <Kpi
          icon="⏱️"
          label="Dias até pagar"
          value={m.medianDaysToPay === null ? '—' : <CountUp value={Math.round(m.medianDaysToPay)} />}
          hint="mediana do cadastro ao 1º pagamento"
        />
        <Kpi icon="💰" label="Receita recorrente" value={<CountUp value={m.totalMrr} format={(n) => currency.format(n)} />} hint={`${number.format(m.byPlan.reduce((t, p) => t + p.stores, 0))} loja(s) pagante(s) hoje`} tone="success" />
        <Kpi icon="📉" label="Perdas" value={<CountUp value={m.lost} />} hint="abandonadas, excluídas ou desativadas" tone={m.lost ? 'accent' : 'brand'} />
      </div>

      <div className="wa-grid wa-cols-2 mb-8">
        <Panel title="Funil da landing" note={days > 0 ? `${days} dias` : '12 meses'}>
          {!funnel.enabled ? (
            <p className="text-sm text-[var(--text-muted)]">Contagem indisponível neste ambiente (precisa do banco PostgreSQL).</p>
          ) : !hasLandingData ? (
            <p className="text-sm text-[var(--text-muted)]">Ainda sem visitas registradas. A contagem começa a partir da publicação desta versão.</p>
          ) : (
            <>
              <Funnel steps={funnel.steps} />
              <p className="mt-4 mb-2 text-xs font-semibold uppercase tracking-wide text-[var(--text-faint)]">Configuração completa (opcional no cadastro)</p>
              <ul className="space-y-1 text-sm">
                {funnel.completeSteps.map((s) => (
                  <li key={s.label} className="wa-row"><span>{s.label}</span><strong>{number.format(s.value)}</strong></li>
                ))}
              </ul>
            </>
          )}
        </Panel>

        <Panel title="Visitas e cadastros por dia" note="últimos 30 dias">
          {!hasLandingData ? (
            <p className="text-sm text-[var(--text-muted)]">Sem dados ainda.</p>
          ) : (
            <>
              <div className="wa-chart">
                {funnel.daily.map((d) => (
                  <div key={d.day} className="wa-chart-col">
                    <div className="wa-bar" style={{ height: `${Math.max(4, (d.visits / maxVisits) * 100)}%` }} title={`${d.day}: ${number.format(d.visits)} visita(s), ${number.format(d.signups)} cadastro(s)`} />
                    <span className="wa-chart-label">{funnel.daily.length <= 14 || Number(d.day.slice(8)) % 5 === 0 ? d.day.slice(8) : ''}</span>
                  </div>
                ))}
              </div>
              <p className="mt-4 mb-2 text-xs font-semibold uppercase tracking-wide text-[var(--text-faint)]">Cliques</p>
              <ul className="space-y-1 text-sm">
                {funnel.ctas.map((c) => (
                  <li key={c.label} className="wa-row"><span>{c.label}</span><strong>{number.format(c.value)}</strong></li>
                ))}
              </ul>
            </>
          )}
        </Panel>
      </div>

      <div className="wa-grid mb-8">
        <Panel title="Quem visita a landing" note={days > 0 ? `${days} dias` : '12 meses'}>
          {!funnel.enabled ? (
            <p className="text-sm text-[var(--text-muted)]">Contagem indisponível neste ambiente (precisa do banco PostgreSQL).</p>
          ) : profile.visitors === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Ainda sem perfil registrado. A contagem começa a partir da publicação desta versão.</p>
          ) : (
            <>
              <p className="mb-4 text-xs text-[var(--text-faint)]">
                {number.format(profile.visitors)} visita(s) · {number.format(profile.newVisitors)} primeira vez
                {' · '}{number.format(profile.returningVisitors)} voltaram
                {profile.peakHour !== null && <> · pico às {profile.peakHour}h</>}.
                {' '}Sem pedir nada ao visitante: dispositivo e navegador vêm do próprio acesso e a localização é a aproximada
                pelo provedor de internet (pode indicar a cidade da operadora). Só contagens, sem IP nem identificador.
              </p>
              <div className="wa-mk-profile">
                <ProfileList title="Dispositivo" bars={profile.device} total={profile.visitors} />
                <ProfileList title="Origem da visita" bars={profile.source} total={profile.visitors} />
                <ProfileList title="Estado" bars={profile.uf} total={profile.visitors} />
                <ProfileList title="Cidade" bars={profile.city} total={profile.visitors} empty="Cidade não identificada (só no site publicado)." />
                <ProfileList title="Sistema" bars={profile.os} total={profile.visitors} />
                <ProfileList title="Navegador" bars={profile.browser} total={profile.visitors} />
                {profile.country.length > 0 && <ProfileList title="Fora do Brasil" bars={profile.country} total={profile.visitors} />}
              </div>
              <h3 className="wa-mk-subtitle mt-6">Horário das visitas (Brasília)</h3>
              <div className="wa-chart wa-mk-hours">
                {profile.hours.map((v, h) => (
                  <div key={h} className="wa-chart-col">
                    <div className="wa-bar" style={{ height: `${Math.max(4, (v / maxHour) * 100)}%` }} title={`${h}h: ${number.format(v)} visita(s)`} />
                    <span className="wa-chart-label">{h % 3 === 0 ? `${h}h` : ''}</span>
                  </div>
                ))}
              </div>
            </>
          )}
        </Panel>
      </div>

      <div className="wa-grid wa-cols-2 mb-8">
        <Panel title="Origem dos cadastros" note="canal">
          <p className="mb-3 text-xs text-[var(--text-faint)]">
            Campanha (link com <code>utm_source</code>) → “Como conheceu?” → site de onde veio. Use links como{' '}
            <code>wadelivery.com.br/?utm_source=instagram&amp;utm_campaign=natal</code> nos anúncios e na bio.
          </p>
          <GroupTable groups={m.byChannel} firstColumn="Canal" empty="Nenhum cadastro no período." compact />
        </Panel>
        <Panel title="Campanhas" note="utm_campaign">
          <GroupTable groups={m.byCampaign} firstColumn="Campanha" empty="Nenhum cadastro veio de link de campanha no período." compact />
        </Panel>
      </div>

      <div className="wa-grid mb-8">
        <Panel title="Indicações" note="indique e ganhe · desde o início">
          {referrals.total === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">
              Nenhuma loja chegou por indicação ainda. Cada lojista tem o link na aba Assinatura do painel dele; quando a indicada
              paga a 1ª mensalidade, quem indicou ganha 1 mês grátis (aplicado na página da loja).
            </p>
          ) : (
            <>
              <p className="mb-3 text-xs text-[var(--text-faint)]">
                {number.format(referrals.total)} loja(s) por indicação · {number.format(referrals.paid)} pagaram ({rate(referrals.paid, referrals.total)})
                {referrals.pending.length > 0 && <> · <strong>{number.format(referrals.pending.length)} crédito(s) a aplicar</strong></>}
              </p>
              <div className="wa-mk-table">
                <table className="wa-table">
                  <thead>
                    <tr><th>Quem indicou</th><th className="is-num">Indicadas</th><th className="is-num">Pagaram</th><th className="is-num">Créditos a aplicar</th><th className="is-num">Créditos dados</th></tr>
                  </thead>
                  <tbody>
                    {referrals.ranking.map((r) => (
                      <tr key={r.referrer.id}>
                        <td>{storeLink(r.referrer)}</td>
                        <td className="is-num">{number.format(r.referred)}</td>
                        <td className="is-num">{number.format(r.paid)} <span className="wa-mk-rate">{rate(r.paid, r.referred)}</span></td>
                        <td className="is-num">{r.creditsPending > 0 ? <Link href={`/admin/lojas/${r.referrer.id}#indicacoes`} className="font-semibold hover:underline">{number.format(r.creditsPending)}</Link> : '—'}</td>
                        <td className="is-num">{r.creditsApplied > 0 ? number.format(r.creditsApplied) : '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}
        </Panel>
      </div>

      <div className="wa-grid mb-8">
        <Panel title="Por segmento" note={m.periodLabel}>
          <GroupTable groups={m.bySegment} firstColumn="Segmento" empty="Nenhum cadastro no período." />
        </Panel>
      </div>

      <div className="wa-grid wa-cols-2 mb-8">
        <Panel title="Por cidade" note="10 primeiras">
          <GroupTable groups={m.byCity} firstColumn="Cidade" empty="Nenhum cadastro no período." compact />
        </Panel>
        <Panel title="Receita por plano" note="pagantes hoje">
          {m.byPlan.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nenhuma loja pagante ainda.</p>
          ) : (
            <ul className="wa-bars wa-mk-bars">
              {m.byPlan.map((p) => (
                <li key={p.key}>
                  <span className="wa-bars-label">{p.label}</span>
                  <span className="wa-bars-track"><span className="wa-bars-fill" style={{ width: `${(p.mrr / maxPlanMrr) * 100}%` }} /></span>
                  <span className="wa-bars-value">{currency.format(p.mrr)} <span className="wa-mk-rate">{number.format(p.stores)} loja(s)</span></span>
                </li>
              ))}
            </ul>
          )}
        </Panel>
      </div>

      <div className="wa-grid mb-8">
        <Panel title="Coortes semanais" note="lojas cadastradas em cada semana">
          <div className="wa-mk-table">
            <table className="wa-table">
              <thead>
                <tr>
                  <th>Semana de</th>
                  <th className="is-num">Cadastros</th>
                  <th className="is-num">Entraram no painel</th>
                  <th className="is-num">Receberam pedido</th>
                  <th className="is-num">Pagaram</th>
                </tr>
              </thead>
              <tbody>
                {m.cohorts.map((c) => (
                  <tr key={c.start}>
                    <td>{c.label}</td>
                    <td className="is-num">{number.format(c.signups)}</td>
                    <td className="is-num">{number.format(c.loggedIn)} <span className="wa-mk-rate">{rate(c.loggedIn, c.signups)}</span></td>
                    <td className="is-num">{number.format(c.withOrder)} <span className="wa-mk-rate">{rate(c.withOrder, c.signups)}</span></td>
                    <td className="is-num">{number.format(c.converted)} <span className="wa-mk-rate">{rate(c.converted, c.signups)}</span></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Panel>
      </div>

      <div className="wa-grid wa-cols-2">
        <Panel title="Cardápio × pedidos" note="30 dias">
          {m.menu.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nenhum acesso aos cardápios nos últimos 30 dias.</p>
          ) : (
            <div className="wa-mk-table">
              <table className="wa-table">
                <thead>
                  <tr><th>Loja</th><th className="is-num">Acessos</th><th className="is-num">Pedidos</th><th className="is-num">Conversão</th></tr>
                </thead>
                <tbody>
                  {m.menu.map(({ store, views, orders }) => (
                    <tr key={store.id}>
                      <td>{storeLink(store)}</td>
                      <td className="is-num">{number.format(views)}</td>
                      <td className="is-num">{number.format(orders)}</td>
                      <td className="is-num">{rate(orders, views)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
        <Panel title="Acessos sem pedido" note="10+ acessos, 0 pedidos">
          {m.menuNoOrders.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nenhuma loja com acessos e sem pedidos. 👍</p>
          ) : (
            <>
              <p className="mb-3 text-xs text-[var(--text-faint)]">Cardápio sendo visto, mas sem pedido: vale revisar preços, fotos, horário e área de entrega com o lojista.</p>
              <ul className="space-y-2">
                {m.menuNoOrders.map(({ store, views }) => (
                  <li key={store.id} className="wa-row">
                    <span className="min-w-0 truncate">{storeLink(store)}</span>
                    <span className="shrink-0 text-sm">{number.format(views)} acessos</span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </Panel>
      </div>

      <p className="mt-4 text-right text-[11px] text-[var(--text-faint)]">
        Origem gravada nos cadastros a partir de 02/12/2026 · {updatedAt ? `Atualizado às ${updatedAt.toLocaleTimeString('pt-BR')}` : 'Carregando…'}
      </p>
    </AdminShell>
  )
}
