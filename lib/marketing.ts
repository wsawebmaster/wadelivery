/**
 * Cálculos da aba Marketing do painel Dev (/admin/marketing). Funções puras sobre a lista da plataforma
 * (PlatformStore), a atividade do overview e o funil da landing — nada aqui chama a API.
 */
import { isPaying, monthlyEquivalent } from './billing'
import { findPlan } from './plans'
import { normalizeSegment, segmentLabel } from './segments'
import { HOW_FOUND_OPTIONS } from './attribution'
import type { PlatformStore, PlatformStoreActivity, LandingFunnelRow } from './admin-api'

export const DAY_MS = 86_400_000

/** Data em que a origem do cadastro passou a ser gravada: lojas anteriores ficam como "sem registro". */
export const ORIGIN_TRACKED_SINCE = '2026-12-02'

export interface Group {
  key: string
  label: string
  signups: number
  /** Dono entrou no painel. */
  loggedIn: number
  /** Recebeu ao menos um pedido. */
  withOrder: number
  /** Pagou ao menos uma mensalidade. */
  converted: number
  /** Pagantes hoje e receita mensal equivalente deles. */
  paying: number
  mrr: number
}

const created = (s: PlatformStore) => (s.createdAt ? new Date(s.createdAt).getTime() : 0)

/** Pagamentos válidos (sem os estornados), do mais antigo ao mais novo. */
export function validPayments(s: PlatformStore) {
  return (s.payments ?? [])
    .filter((p) => p && p.paidAt && !p.reversedAt && Number(p.amount) > 0)
    .sort((a, b) => new Date(a.paidAt).getTime() - new Date(b.paidAt).getTime())
}

export function hasPaid(s: PlatformStore): boolean {
  return validPayments(s).length > 0
}

/** Dias entre o cadastro e o primeiro pagamento (null = nunca pagou). */
export function daysToFirstPayment(s: PlatformStore): number | null {
  const first = validPayments(s)[0]
  if (!first || !created(s)) return null
  return Math.max(0, Math.round((new Date(first.paidAt).getTime() - created(s)) / DAY_MS))
}

/** Teste já terminou (cortesia encerrada ou vencida). */
export function trialEnded(s: PlatformStore, now = Date.now()): boolean {
  if (!s.courtesy) return true
  return !!s.courtesyUntil && new Date(s.courtesyUntil).getTime() < now
}

export function median(values: number[]): number | null {
  if (!values.length) return null
  const sorted = [...values].sort((a, b) => a - b)
  const mid = Math.floor(sorted.length / 2)
  return sorted.length % 2 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2
}

const SOURCE_LABELS: Record<string, string> = {
  instagram: 'Instagram', ig: 'Instagram',
  facebook: 'Facebook', fb: 'Facebook', meta: 'Facebook',
  google: 'Google', 'google-ads': 'Google', adwords: 'Google',
  whatsapp: 'WhatsApp', wa: 'WhatsApp',
  youtube: 'YouTube ou TikTok', tiktok: 'YouTube ou TikTok', 'youtube-tiktok': 'YouTube ou TikTok',
  indicacao: 'Indicação', email: 'E-mail',
  // Loja criada pelo Dev em /admin/lojas → "Criar loja" (DevStoreCreation.Source no catalog-api).
  'painel-dev': 'Criada pela equipe',
}

function hostChannel(host: string): string {
  if (/(^|\.)instagram\.com$/.test(host)) return 'Instagram'
  if (/(^|\.)(facebook\.com|fb\.com)$/.test(host)) return 'Facebook'
  if (/(^|\.)google\.[a-z.]+$/.test(host)) return 'Google'
  if (/(^|\.)(whatsapp\.com|wa\.me)$/.test(host)) return 'WhatsApp'
  if (/(^|\.)(youtube\.com|tiktok\.com)$/.test(host)) return 'YouTube ou TikTok'
  return host
}

/**
 * Canal do cadastro: campanha (utm_source) → "Como conheceu?" → site de origem → direto. Lojas de antes
 * de a origem ser gravada ficam em "Sem origem registrada".
 */
export function storeChannel(s: PlatformStore): string {
  const utm = String(s.signupUtmSource ?? '').trim().toLowerCase()
  if (utm) return SOURCE_LABELS[utm] ?? utm
  const how = String(s.signupHowFound ?? '').trim().toLowerCase()
  if (how) {
    if (how === 'indicacao') return 'Indicação'
    return HOW_FOUND_OPTIONS.find((o) => o.value === how)?.label ?? how
  }
  const site = String(s.signupReferrer ?? '').trim().toLowerCase()
  if (site) return hostChannel(site)
  if (s.createdAt && s.createdAt.slice(0, 10) < ORIGIN_TRACKED_SINCE) return 'Sem origem registrada'
  return 'Direto / sem origem'
}

/** Campanha (utm_campaign) com a fonte; null quando o cadastro não veio de campanha. */
export function storeCampaign(s: PlatformStore): string | null {
  const campaign = String(s.signupUtmCampaign ?? '').trim()
  if (!campaign) return null
  const medium = String(s.signupUtmMedium ?? '').trim()
  return `${campaign} · ${storeChannel(s)}${medium ? ` (${medium})` : ''}`
}

export function groupStores(
  stores: PlatformStore[],
  activity: Map<string, PlatformStoreActivity>,
  keyOf: (s: PlatformStore) => string | null,
  labelOf: (key: string) => string = (k) => k,
): Group[] {
  const map = new Map<string, Group>()
  for (const s of stores) {
    const key = keyOf(s)
    if (key === null) continue
    const g = map.get(key) ?? { key, label: labelOf(key), signups: 0, loggedIn: 0, withOrder: 0, converted: 0, paying: 0, mrr: 0 }
    g.signups++
    if (s.lastAccessAt) g.loggedIn++
    if ((activity.get(s.id)?.ordersTotal ?? 0) > 0) g.withOrder++
    if (hasPaid(s)) g.converted++
    if (isPaying(s)) {
      g.paying++
      g.mrr += monthlyEquivalent(s)
    }
    map.set(key, g)
  }
  return [...map.values()].sort((a, b) => b.signups - a.signups || b.mrr - a.mrr || a.label.localeCompare(b.label))
}

/** Início da semana (segunda) no horário local. */
export function weekStart(d: Date): Date {
  const day = new Date(d.getFullYear(), d.getMonth(), d.getDate())
  day.setDate(day.getDate() - ((day.getDay() + 6) % 7))
  return day
}

export interface MarketingSummary {
  periodLabel: string
  signups: number
  previousSignups: number | null
  /** Conversão teste → pago entre as lojas do período cujo teste já terminou. */
  conversion: { converted: number; eligible: number }
  medianDaysToPay: number | null
  lost: number
  byPlan: { key: string; label: string; stores: number; mrr: number }[]
  totalMrr: number
  bySegment: Group[]
  byCity: Group[]
  byChannel: Group[]
  byCampaign: Group[]
  cohorts: (Group & { start: number })[]
  menu: { store: PlatformStore; views: number; orders: number }[]
  menuNoOrders: { store: PlatformStore; views: number }[]
}

/** days = 0 → todo o histórico. */
export function summarize(
  allStores: PlatformStore[],
  activity: Map<string, PlatformStoreActivity>,
  days: number,
  now = Date.now(),
): MarketingSummary {
  const from = days > 0 ? now - days * DAY_MS : 0
  const inPeriod = allStores.filter((s) => created(s) >= from && created(s) <= now)
  const previousSignups = days > 0
    ? allStores.filter((s) => created(s) >= from - days * DAY_MS && created(s) < from).length
    : null

  const eligible = inPeriod.filter((s) => trialEnded(s, now))
  const converted = eligible.filter(hasPaid)
  const toPay = inPeriod.map(daysToFirstPayment).filter((d): d is number => d !== null)

  const lost = allStores.filter((s) => {
    if (s.abandonedAt) {
      const abandoned = new Date(s.abandonedAt).getTime()
      return abandoned >= from && abandoned <= now
    }
    // Excluída ou desativada à mão (bloqueio por atraso não é perda: ainda pode pagar).
    if (s.active || s.billingBlocked) return false
    const updated = s.updatedAt ? new Date(s.updatedAt).getTime() : 0
    return updated > 0 && updated >= from && updated <= now
  }).length

  const plans = new Map<string, { key: string; label: string; stores: number; mrr: number }>()
  for (const s of allStores.filter(isPaying)) {
    const plan = findPlan(s.plan)
    const key = plan && plan.monthlyFee > 0 ? plan.id : 'antigo'
    const entry = plans.get(key) ?? { key, label: plan && plan.monthlyFee > 0 ? plan.name : 'Planos antigos', stores: 0, mrr: 0 }
    entry.stores++
    entry.mrr += monthlyEquivalent(s)
    plans.set(key, entry)
  }
  const planOrder = ['essencial', 'crescimento', 'pro', 'antigo']
  const byPlan = [...plans.values()].sort((a, b) => planOrder.indexOf(a.key) - planOrder.indexOf(b.key))

  const cityKey = (s: PlatformStore) => {
    const city = String(s.city ?? '').trim()
    const uf = String(s.state ?? '').trim().toUpperCase()
    return city ? `${city}${uf ? `/${uf}` : ''}` : uf || 'Sem cidade'
  }

  const thisWeek = weekStart(new Date(now)).getTime()
  const cohorts = Array.from({ length: 8 }, (_, i) => {
    const start = thisWeek - (7 - i) * 7 * DAY_MS
    const end = start + 7 * DAY_MS
    const group = groupStores(allStores.filter((s) => created(s) >= start && created(s) < end), activity, () => 'w')[0]
    const label = new Date(start).toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit' })
    return { ...(group ?? { key: 'w', signups: 0, loggedIn: 0, withOrder: 0, converted: 0, paying: 0, mrr: 0 }), label, start }
  })

  const withViews = allStores
    .map((store) => ({ store, views: activity.get(store.id)?.menuViews30d ?? 0, orders: activity.get(store.id)?.orders30d ?? 0 }))
    .filter((x) => x.views > 0)

  return {
    periodLabel: days > 0 ? `últimos ${days} dias` : 'todo o período',
    signups: inPeriod.length,
    previousSignups,
    conversion: { converted: converted.length, eligible: eligible.length },
    medianDaysToPay: median(toPay),
    lost,
    byPlan,
    totalMrr: byPlan.reduce((sum, p) => sum + p.mrr, 0),
    bySegment: groupStores(inPeriod, activity, (s) => normalizeSegment(s.segment) || 'sem', (k) => (k === 'sem' ? 'Sem segmento' : segmentLabel(k))),
    byCity: groupStores(inPeriod, activity, cityKey).slice(0, 10),
    byChannel: groupStores(inPeriod, activity, storeChannel),
    byCampaign: groupStores(inPeriod, activity, storeCampaign),
    cohorts,
    menu: [...withViews].sort((a, b) => b.views - a.views).slice(0, 10),
    menuNoOrders: withViews.filter((x) => x.orders === 0 && x.views >= 10).sort((a, b) => b.views - a.views).slice(0, 10),
  }
}

// ── Funil da landing ──

export interface LandingFunnel {
  enabled: boolean
  steps: { label: string; value: number }[]
  /** Etapas 2–4 só existem na configuração completa. */
  completeSteps: { label: string; value: number }[]
  ctas: { label: string; value: number }[]
  daily: { day: string; visits: number; signups: number }[]
}

export function landingFunnel(rows: LandingFunnelRow[], enabled: boolean, days: number, now = new Date()): LandingFunnel {
  const sum = (event: string, key?: string) =>
    rows.filter((r) => r.event === event && (key === undefined || r.key === key)).reduce((t, r) => t + Number(r.count || 0), 0)
  const ctaCreate = sum('cta', 'criar-loja') + sum('cta', 'plano')
  const span = Math.min(Math.max(days, 1), 30) // gráfico diário: últimos 30 dias (cabe no cartão)
  const daily = Array.from({ length: span }, (_, i) => {
    const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() - (span - 1 - i))
    const day = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
    const at = rows.filter((r) => String(r.day).slice(0, 10) === day)
    return {
      day,
      visits: at.filter((r) => r.event === 'visit' && r.key === 'home').reduce((t, r) => t + Number(r.count || 0), 0),
      signups: at.filter((r) => r.event === 'signup_done').reduce((t, r) => t + Number(r.count || 0), 0),
    }
  })
  return {
    enabled,
    steps: [
      { label: 'Visitaram a landing', value: sum('visit', 'home') },
      { label: 'Viram os planos', value: sum('visit', 'planos') },
      { label: 'Clicaram para criar loja', value: ctaCreate },
      { label: 'Abriram o cadastro', value: sum('visit', 'criar-loja') },
      { label: 'Loja criada', value: sum('signup_done') },
    ],
    completeSteps: [
      { label: 'Etapa 2 · Visual', value: sum('signup_step', '2') },
      { label: 'Etapa 3 · Imagens', value: sum('signup_step', '3') },
      { label: 'Etapa 4 · Revisão', value: sum('signup_step', '4') },
    ],
    ctas: [
      { label: '"Experimentar grátis" / criar loja', value: sum('cta', 'criar-loja') },
      { label: 'Escolheu um plano', value: sum('cta', 'plano') },
      { label: '"Ver planos"', value: sum('cta', 'ver-planos') },
      { label: 'WhatsApp', value: sum('cta', 'whatsapp') },
    ],
    daily,
  }
}

// ── Perfil dos visitantes da landing (linhas v_*/s_* de marketing_daily; LandingVisitor no catalog-api) ──

export interface ProfileBar {
  key: string
  label: string
  value: number
  /** Cadastros concluídos com essa característica (só dispositivo, origem e estado). */
  signups?: number
}

export interface VisitorProfile {
  /** Visitas (sessões) com perfil registrado. */
  visitors: number
  newVisitors: number
  returningVisitors: number
  device: ProfileBar[]
  os: ProfileBar[]
  browser: ProfileBar[]
  source: ProfileBar[]
  uf: ProfileBar[]
  city: ProfileBar[]
  country: ProfileBar[]
  hours: number[]
  peakHour: number | null
}

const DEVICE_LABELS: Record<string, string> = { celular: 'Celular', tablet: 'Tablet', computador: 'Computador' }
const OS_LABELS: Record<string, string> = {
  android: 'Android', ios: 'iPhone/iPad (iOS)', windows: 'Windows', macos: 'macOS', chromeos: 'ChromeOS', linux: 'Linux', outro: 'Outro',
}
const BROWSER_LABELS: Record<string, string> = {
  chrome: 'Chrome', safari: 'Safari', samsung: 'Samsung Internet', edge: 'Edge', firefox: 'Firefox', opera: 'Opera',
  instagram: 'Dentro do Instagram', facebook: 'Dentro do Facebook', outro: 'Outro',
}
const VISIT_SOURCE_LABELS: Record<string, string> = {
  direto: 'Direto (digitou ou favorito)', google: 'Google', instagram: 'Instagram', facebook: 'Facebook', whatsapp: 'WhatsApp',
  youtube: 'YouTube', tiktok: 'TikTok', bing: 'Bing', linkedin: 'LinkedIn', ia: 'Assistentes de IA (ChatGPT etc.)',
  'outra-campanha': 'Outra campanha (utm)', 'outro-site': 'Outro site',
}
const COUNTRY_NAMES = (() => {
  try { return new Intl.DisplayNames(['pt-BR'], { type: 'region' }) } catch { return null }
})()

export function visitorProfile(rows: LandingFunnelRow[]): VisitorProfile {
  const totals = (event: string) => {
    const map = new Map<string, number>()
    for (const r of rows) if (r.event === event) map.set(r.key, (map.get(r.key) ?? 0) + Number(r.count || 0))
    return map
  }
  const bars = (event: string, label: (key: string) => string, signupEvent?: string, limit = 0): ProfileBar[] => {
    const signups = signupEvent ? totals(signupEvent) : null
    const list = [...totals(event)]
      .map(([key, value]) => ({ key, label: label(key), value, ...(signups ? { signups: signups.get(key) ?? 0 } : {}) }))
      .sort((a, b) => b.value - a.value || a.label.localeCompare(b.label))
    return limit > 0 ? list.slice(0, limit) : list
  }
  const from = (labels: Record<string, string>) => (key: string) => labels[key] ?? key
  const hours = Array.from({ length: 24 }, () => 0)
  for (const [key, value] of totals('v_hour')) {
    const h = Number(key)
    if (Number.isInteger(h) && h >= 0 && h < 24) hours[h] += value
  }
  const peak = hours.reduce((best, v, h) => (v > (best === null ? 0 : hours[best]) ? h : best), null as number | null)
  const returning = totals('v_return')
  const device = bars('v_device', from(DEVICE_LABELS), 's_device')
  return {
    visitors: device.reduce((t, d) => t + d.value, 0),
    newVisitors: returning.get('novo') ?? 0,
    returningVisitors: returning.get('voltou') ?? 0,
    device,
    os: bars('v_os', from(OS_LABELS)),
    browser: bars('v_browser', from(BROWSER_LABELS)),
    source: bars('v_source', from(VISIT_SOURCE_LABELS), 's_source'),
    uf: bars('v_uf', (k) => (k === '-' ? 'Não identificado' : k === 'exterior' ? 'Fora do Brasil' : k), 's_uf', 10),
    city: bars('v_city', (k) => { const [uf, name] = k.split('|'); return name ? `${name} (${uf})` : k }, undefined, 10),
    country: bars('v_country', (k) => COUNTRY_NAMES?.of(k) ?? k).filter((c) => c.key !== 'BR'),
    hours,
    peakHour: peak,
  }
}

// ── "Indique e ganhe" (Services/Referrals.cs: mesmas regras de qualificação e crédito) ──

export interface ReferralRow {
  referrer: PlatformStore
  referred: number
  paid: number
  creditsPending: number
  creditsApplied: number
}

export interface ReferralSummary {
  /** Lojas cadastradas por indicação (todas, sem filtro de período). */
  total: number
  paid: number
  /** Créditos a aplicar: indicada pagou e o crédito ainda não foi dado (ou foi estornado). */
  pending: { referrer: PlatformStore; referred: PlatformStore }[]
  ranking: ReferralRow[]
}

const paidForReal = (s: PlatformStore) => (s.payments ?? []).some((p) => !p.reversedAt && Number(p.amount) > 0)

function rewardValid(referred: PlatformStore, referrer: PlatformStore): boolean {
  if (!referred.referralRewardedAt) return false
  if (!referred.referralRewardPaymentId) return true
  const payment = (referrer.payments ?? []).find((p) => p.id === referred.referralRewardPaymentId)
  return !payment || !payment.reversedAt
}

export function referralSummary(stores: PlatformStore[]): ReferralSummary {
  const byId = new Map(stores.map((s) => [s.id, s]))
  const rows = new Map<string, ReferralRow>()
  const pending: ReferralSummary['pending'] = []
  let total = 0
  let paid = 0
  for (const s of stores) {
    const referrer = s.referredByStoreId ? byId.get(s.referredByStoreId) : undefined
    if (!s.referredByStoreId) continue
    total += 1
    const isPaid = paidForReal(s)
    if (isPaid) paid += 1
    if (!referrer) continue
    const row = rows.get(referrer.id) ?? { referrer, referred: 0, paid: 0, creditsPending: 0, creditsApplied: 0 }
    row.referred += 1
    if (isPaid) row.paid += 1
    if (rewardValid(s, referrer)) row.creditsApplied += 1
    else if (isPaid) {
      row.creditsPending += 1
      pending.push({ referrer, referred: s })
    }
    rows.set(referrer.id, row)
  }
  const ranking = [...rows.values()].sort((a, b) => b.paid - a.paid || b.referred - a.referred || a.referrer.name.localeCompare(b.referrer.name))
  return { total, paid, pending, ranking }
}
