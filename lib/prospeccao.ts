// Prospecção de lojas (painel Dev, /admin/prospeccao): meta do mês, fila do dia, mensagens e playbook.
// Funções puras (sem chamadas à API). A cadência espelha ProspectRules no catalog-api.
import type { PlatformStore, PlatformStoreActivity, Prospect, ProspectHistoryEntry, ProspectStatus } from './admin-api'
import { PRIMARY_DOMAIN } from './tenant-hosts'
import { segmentLabel } from './segments'
import { COMPETITORS } from './comparativo'
import { AFTER_TRIAL_PLAN } from './plans'

/** Meta de lojas ativas no mês. */
export const MONTH_GOAL = 10

/** Loja ativa = recebeu pedido nos últimos N dias (em teste ou paga). */
export const ACTIVE_ORDER_DAYS = 7

/**
 * Taxas usadas enquanto não há dados próprios suficientes (referência de mercado para abordagem
 * direta por WhatsApp a pequenos restaurantes — estimativa, não medição).
 */
export const ESTIMATED_RATES = { reply: 0.25, trial: 0.4, activate: 0.5 } as const

/** Com menos contatos que isso, as taxas próprias ainda não dizem muito. */
export const MIN_SAMPLE = 20

export const STATUS_LABELS: Record<ProspectStatus, string> = {
  novo: 'Novo',
  contatado: 'Contatado',
  respondeu: 'Respondeu',
  agendado: 'Chamada marcada',
  teste: 'Em teste',
  ativo: 'Ativo',
  outro_sistema: 'Usa outro sistema',
  perdido: 'Perdido',
  nao_contatar: 'Não contatar',
}

export const STATUS_ORDER: ProspectStatus[] = ['novo', 'contatado', 'respondeu', 'agendado', 'teste', 'ativo', 'outro_sistema', 'perdido', 'nao_contatar']

export const CLOSED_STATUSES: ProspectStatus[] = ['ativo', 'outro_sistema', 'perdido', 'nao_contatar']

/** Situações em que o lead pode ir para "Usa outro sistema" ao informar o sistema (quem já está conversando fica). */
export const PARKABLE_STATUSES: ProspectStatus[] = ['novo', 'contatado', 'perdido']

/** Retomada padrão de quem já usa outro sistema (renovação/insatisfação costumam aparecer em meses). */
export const OTHER_SYSTEM_RECONTACT_DAYS = 90

/** Onde o lead foi encontrado ("busca" = aba Buscar lojas; os demais, achados à mão). Igual a ProspectRules.FoundViaOptions. */
export const FOUND_VIA_OPTIONS: { value: string; label: string }[] = [
  { value: 'busca', label: 'Busca do painel (mapa)' },
  { value: 'instagram', label: 'Instagram' },
  { value: 'google_maps', label: 'Google Maps' },
  { value: 'app_delivery', label: 'App de delivery (iFood etc.)' },
  { value: 'indicacao', label: 'Indicação' },
  { value: 'presencial', label: 'Passei na loja / conheço' },
  { value: 'outro', label: 'Outro' },
]

/** Canais de contato. Igual a ProspectRules.Channels. */
export const CONTACT_CHANNELS: { value: string; label: string }[] = [
  { value: 'whatsapp', label: 'WhatsApp' },
  { value: 'instagram', label: 'Instagram (direct)' },
  { value: 'ligacao', label: 'Ligação' },
  { value: 'presencial', label: 'Pessoalmente' },
  { value: 'email', label: 'E-mail' },
]

export function optionLabel(options: { value: string; label: string }[], value: string | null | undefined): string {
  return options.find((o) => o.value === value)?.label ?? (value || '')
}

/** Motivo de perda que pede o nome do sistema que o cliente já usa. */
export const LOST_REASON_OTHER_SYSTEM = 'Já usa outro sistema'

export const LOST_REASONS = [
  'Não respondeu (4 toques)',
  LOST_REASON_OTHER_SYSTEM,
  'Só quer iFood',
  'Achou caro',
  'Sem tempo agora',
  'Fechou / não faz delivery',
  'Outro',
]

/**
 * Retomada sugerida (dias) por motivo de perda: "agora não" costuma virar "sim" depois.
 * 0 = não retomar. O perdido com data de retomada volta à fila de hoje na data.
 */
export const RECONTACT_BY_REASON: Record<string, number> = {
  'Não respondeu (4 toques)': 90,
  [LOST_REASON_OTHER_SYSTEM]: 90,
  'Só quer iFood': 90,
  'Achou caro': 60,
  'Sem tempo agora': 30,
  'Fechou / não faz delivery': 0,
  Outro: 0,
}

export const RECONTACT_OPTIONS = [0, 30, 60, 90, 180] as const

/** Passos da cadência (D0 → D2 → D5 → D10), na ordem dos toques. */
export const CADENCE = [
  { day: 0, channel: 'whatsapp', label: 'WhatsApp: apresentação' },
  { day: 2, channel: 'instagram', label: 'Instagram: direct' },
  { day: 5, channel: 'whatsapp', label: 'WhatsApp: vídeo de demonstração' },
  { day: 10, channel: 'whatsapp', label: 'WhatsApp: última mensagem' },
] as const

const DAY = 86_400_000

/* ---------- Meta do mês ---------- */

/** Data no fuso de São Paulo (UTC-3, sem horário de verão). */
function saoPaulo(now: Date) {
  return new Date(now.getTime() - 3 * 3_600_000)
}

export function daysLeftInMonth(now = new Date()): number {
  const sp = saoPaulo(now)
  const last = new Date(Date.UTC(sp.getUTCFullYear(), sp.getUTCMonth() + 1, 0)).getUTCDate()
  return last - sp.getUTCDate() + 1 // conta hoje
}

export function isProtectedStore(store: Pick<PlatformStore, 'storeId'>): boolean {
  return store.storeId === 1
}

/** Loja ativa: não excluída/abandonada/bloqueada, fora as protegidas, com pedido nos últimos 7 dias. */
export function isActiveStore(store: PlatformStore, activity: PlatformStoreActivity | undefined, now = new Date()): boolean {
  if (isProtectedStore(store) || !store.active || store.status === 'inactive' || store.abandonedAt || store.billingBlocked) return false
  const last = activity?.lastOrderAt ? Date.parse(activity.lastOrderAt) : NaN
  return Number.isFinite(last) && now.getTime() - last <= ACTIVE_ORDER_DAYS * DAY
}

/** Loja em teste que ainda não virou ativa (pipeline mais próximo da meta). */
export function isTrialPending(store: PlatformStore, activity: PlatformStoreActivity | undefined, now = new Date()): boolean {
  if (isProtectedStore(store) || !store.active || store.abandonedAt || isActiveStore(store, activity, now)) return false
  const end = activity?.trialEndsAt ? Date.parse(activity.trialEndsAt) : NaN
  return Number.isFinite(end) && end > now.getTime()
}

export interface FunnelCounts {
  total: number
  contacted: number
  replied: number
  trial: number
  active: number
  lost: number
}

export function funnelCounts(prospects: Prospect[]): FunnelCounts {
  const reached = (p: Prospect, set: ProspectStatus[]) => set.includes(p.status)
  return {
    total: prospects.length,
    contacted: prospects.filter((p) => p.touches > 0 || reached(p, ['contatado', 'respondeu', 'agendado', 'teste', 'ativo'])).length,
    replied: prospects.filter((p) => reached(p, ['respondeu', 'agendado', 'teste', 'ativo'])).length,
    trial: prospects.filter((p) => reached(p, ['teste', 'ativo']) || p.platformStoreId).length,
    active: prospects.filter((p) => p.status === 'ativo').length,
    lost: prospects.filter((p) => p.status === 'perdido' || p.status === 'nao_contatar' || p.status === 'outro_sistema').length,
  }
}

export interface Rates {
  reply: number
  trial: number
  activate: number
  /** true = taxas dos próprios leads; false = estimativa. */
  measured: boolean
}

/** Taxas reais quando há amostra; senão a estimativa (cada taxa cai para a estimativa se a base for pequena). */
export function funnelRates(f: FunnelCounts): Rates {
  const measured = f.contacted >= MIN_SAMPLE
  const pick = (part: number, base: number, fallback: number) => (base >= MIN_SAMPLE / 2 && part > 0 ? part / base : fallback)
  if (!measured) return { ...ESTIMATED_RATES, measured: false }
  return {
    reply: pick(f.replied, f.contacted, ESTIMATED_RATES.reply),
    trial: pick(f.trial, f.replied, ESTIMATED_RATES.trial),
    activate: pick(f.active, f.trial, ESTIMATED_RATES.activate),
    measured: true,
  }
}

export interface GoalPlan {
  goal: number
  active: number
  trialsPending: number
  /** Ativas que ainda faltam, descontando os testes em andamento que devem ativar. */
  missing: number
  daysLeft: number
  /** Contatos novos necessários no mês e por dia. */
  contactsNeeded: number
  contactsPerDay: number
  rates: Rates
}

export function goalPlan(active: number, trialsPending: number, f: FunnelCounts, now = new Date(), goal = MONTH_GOAL): GoalPlan {
  const rates = funnelRates(f)
  const expectedFromTrials = Math.floor(trialsPending * rates.activate)
  const missing = Math.max(0, goal - active - expectedFromTrials)
  const perContact = rates.reply * rates.trial * rates.activate
  const contactsNeeded = missing > 0 ? Math.ceil(missing / perContact) : 0
  const daysLeft = daysLeftInMonth(now)
  return {
    goal,
    active,
    trialsPending,
    missing,
    daysLeft,
    contactsNeeded,
    contactsPerDay: contactsNeeded > 0 ? Math.ceil(contactsNeeded / Math.max(1, daysLeft)) : 0,
    rates,
  }
}

/* ---------- Ritmo seguro no WhatsApp ---------- */

/**
 * Primeiras mensagens no WhatsApp por dia. Muitas mensagens para quem não tem o seu número salvo,
 * em pouco tempo, levam a denúncias e restrição da conta: comece baixo e suba aos poucos.
 */
export const DEFAULT_DAILY_FIRST_CONTACTS = 20
export const DAILY_CAP_KEY = 'wa-prospect-daily-cap'
/** Intervalo mínimo sugerido entre duas mensagens no WhatsApp. */
export const MIN_GAP_MINUTES = 2

export function readDailyCap(raw: string | null | undefined): number {
  const n = Number(raw)
  return Number.isFinite(n) && n >= 1 && n <= 200 ? Math.round(n) : DEFAULT_DAILY_FIRST_CONTACTS
}

function startOfToday(now: Date): number {
  return endOfToday(now) + 1 - DAY
}

/** Primeiros contatos feitos hoje pelo WhatsApp (o 2º toque só vem 2 dias depois, então o 1º toque de hoje ainda é o último). */
export function firstContactsToday(prospects: Prospect[], now = new Date()): number {
  const start = startOfToday(now)
  return prospects.filter((p) => p.touches === 1 && p.lastContactAt && Date.parse(p.lastContactAt) >= start && (p.lastChannel ?? 'whatsapp') === 'whatsapp').length
}

/** Último contato pelo WhatsApp (qualquer lead). */
export function lastWhatsAppAt(prospects: Prospect[]): number | null {
  let last: number | null = null
  for (const p of prospects) {
    if (!p.lastContactAt || (p.lastChannel ?? 'whatsapp') !== 'whatsapp') continue
    const t = Date.parse(p.lastContactAt)
    if (last === null || t > last) last = t
  }
  return last
}

/* ---------- Duplicados ---------- */

function nameKey(value: string | null | undefined): string {
  return String(value ?? '').trim().toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/\s+/g, ' ')
}

/** Celular digitado → "55" + DDD + 9 dígitos (igual a ProspectRules.NormalizeWhatsApp); senão null. */
export function normalizeWhatsAppInput(value: string | null | undefined): string | null {
  let digits = String(value ?? '').replace(/\D/g, '')
  if (digits.startsWith('55') && (digits.length === 12 || digits.length === 13)) digits = digits.slice(2)
  digits = digits.replace(/^0+/, '')
  if (digits.length !== 11 || digits[2] !== '9' || digits[0] === '0' || digits[1] === '0') return null
  return `55${digits}`
}

/** "@Loja" ou URL do perfil → "loja" (igual a ProspectRules.NormalizeInstagram); senão null. */
export function normalizeInstagramInput(value: string | null | undefined): string | null {
  let v = String(value ?? '').trim()
  if (!v) return null
  const idx = v.toLowerCase().indexOf('instagram.com/')
  if (idx >= 0) v = v.slice(idx + 'instagram.com/'.length)
  v = v.split(/[/?#]/)[0].replace(/^@/, '').toLowerCase()
  return /^[a-z0-9._]{1,30}$/.test(v) ? v : null
}

export interface DuplicateMatch {
  prospect: Prospect
  reason: string
}

/** Leads que parecem a mesma loja (mesmas regras de ProspectRules.DuplicateReason). */
export function findDuplicates(
  prospects: Prospect[],
  candidate: { name: string; city?: string | null; whatsApp?: string | null; phone?: string | null; instagram?: string | null },
  excludeId?: string,
): DuplicateMatch[] {
  const wa = normalizeWhatsAppInput(candidate.whatsApp) ?? normalizeWhatsAppInput(candidate.phone)
  const ig = normalizeInstagramInput(candidate.instagram)
  const name = nameKey(candidate.name)
  const city = nameKey(candidate.city)
  const out: DuplicateMatch[] = []
  for (const p of prospects) {
    if (p.id === excludeId) continue
    let reason: string | null = null
    if (wa && p.whatsApp === wa) reason = 'mesmo WhatsApp'
    else if (ig && p.instagram?.toLowerCase() === ig) reason = 'mesmo Instagram'
    else if (name.length >= 3 && nameKey(p.name) === name) {
      const other = nameKey(p.city)
      if (!city || !other || city === other) reason = 'mesmo nome e cidade'
    }
    if (reason) out.push({ prospect: p, reason })
  }
  return out
}

/* ---------- Tempo na etapa ---------- */

/** Dias na etapa a partir dos quais o cartão é "parado" (Contatado segue a cadência; Ativo e fechados não têm limite). */
export const STAGE_LIMIT_DAYS: Partial<Record<ProspectStatus, number>> = {
  novo: 7,
  contatado: 16,
  respondeu: 3,
  agendado: 7,
  teste: 10,
}

export interface StageAge {
  days: number
  stale: boolean
  /** Motivo do alerta, quando parado. */
  hint: string | null
}

const STALE_HINT: Partial<Record<ProspectStatus, string>> = {
  novo: 'ainda sem contato',
  contatado: 'cadência acabou: decidir',
  respondeu: 'respondeu e ainda sem chamada',
  agendado: 'chamada não virou teste',
  teste: 'teste sem virar ativo',
}

export function stageAge(p: Prospect, now = new Date()): StageAge | null {
  const since = Date.parse(p.statusChangedAt ?? p.createdAt)
  if (!Number.isFinite(since)) return null
  const days = Math.max(0, Math.floor((now.getTime() - since) / DAY))
  const limit = STAGE_LIMIT_DAYS[p.status]
  let stale = limit !== undefined && days >= limit
  // Chamada marcada: parada só depois que o dia da chamada passou sem atualizar.
  if (p.status === 'agendado') stale = Boolean(p.nextActionAt) && now.getTime() - Date.parse(p.nextActionAt!) > DAY
  return { days, stale, hint: stale ? STALE_HINT[p.status] ?? null : null }
}

/* ---------- Fila do dia ---------- */

function endOfToday(now: Date): number {
  const sp = saoPaulo(now)
  return Date.UTC(sp.getUTCFullYear(), sp.getUTCMonth(), sp.getUTCDate() + 1) + 3 * 3_600_000 - 1
}

/** Perdido ou "usa outro sistema" com data de retomada: volta à fila na data. */
export function isRecontact(p: Prospect): boolean {
  return (p.status === 'perdido' || p.status === 'outro_sistema') && Boolean(p.nextActionAt)
}

export function isDue(p: Prospect, now = new Date()): boolean {
  if (!p.nextActionAt || (CLOSED_STATUSES.includes(p.status) && !isRecontact(p))) return false
  return Date.parse(p.nextActionAt) <= endOfToday(now)
}

/** Fila de hoje: próximos passos vencidos (mais antigos primeiro) + novos com maior pontuação. */
/** Como escolher os novos da fila: só alguns (ex.: segmentos de lanches) e em que ordem (ex.: mais perto primeiro). */
export interface FreshOptions {
  filter?: (p: Prospect) => boolean
  compare?: (a: Prospect, b: Prospect) => number
}

export function todayQueue(prospects: Prospect[], now = new Date(), limit = 15, newPerDay = 12, fresh: FreshOptions = {}): Prospect[] {
  const due = prospects
    .filter((p) => isDue(p, now))
    .sort((a, b) => Date.parse(a.nextActionAt!) - Date.parse(b.nextActionAt!))
  const freshList = prospects
    .filter((p) => p.status === 'novo' && p.touches === 0 && (p.whatsApp || p.instagram || p.phone))
    .filter((p) => !fresh.filter || fresh.filter(p))
    .sort((a, b) => (fresh.compare ? fresh.compare(a, b) : 0) || b.score - a.score)
    .slice(0, newPerDay)
  return [...due, ...freshList].slice(0, limit)
}

/** Igual a ProspectRules.ImportSegment: o segmento indicado pelo mapa vence o da busca, exceto o genérico "lanchonete". */
export function importSegment(chosen: string | null | undefined, hint: string | null | undefined): string | null {
  const c = chosen || null
  const h = hint || null
  return h !== null && (h !== 'lanchonete' || c === null) ? h : c ?? h
}

/* ---------- Idade do cadastro no mapa ---------- */

/** A partir de quantos anos sem edição o cadastro do OpenStreetMap pede conferência antes do contato. */
export const MAP_STALE_YEARS = 3

export interface MapAge {
  /** "05/2014" (mês/ano da última edição, fuso de São Paulo). */
  label: string
  years: number
  /** Antigo: o lugar pode ter fechado ou mudado de telefone. */
  stale: boolean
}

/** Idade da última edição do lugar no OpenStreetMap (null = sem data). */
export function mapAge(editedAt: string | null | undefined, now = new Date()): MapAge | null {
  if (!editedAt) return null
  const at = new Date(editedAt)
  if (Number.isNaN(at.getTime())) return null
  const years = Math.max(0, (now.getTime() - at.getTime()) / (365.25 * 24 * 3600 * 1000))
  const label = new Intl.DateTimeFormat('pt-BR', { month: '2-digit', year: 'numeric', timeZone: 'America/Sao_Paulo' }).format(at)
  return { label, years, stale: years >= MAP_STALE_YEARS }
}

/* ---------- Distância (leads perto de você) ---------- */

/** Ponto de partida do Dev (CEP/endereço já localizado), só no navegador. */
export const ORIGIN_KEY = 'wa-prospect-origin'
/** Foco dos novos da fila de hoje (segmento ou grupo, como no filtro da aba Leads). */
export const FOCUS_KEY = 'wa-prospect-focus'
/** "Mais perto primeiro" na fila de hoje e na aba Leads. */
export const NEAR_FIRST_KEY = 'wa-prospect-near-first'

export interface GeoPoint { lat: number; lon: number }
export interface ProspectOrigin extends GeoPoint { label: string }

/** Grupos de segmento usados nos filtros (além de cada segmento sozinho). */
export const SEGMENT_GROUPS: { value: string; label: string; segments: string[] }[] = [
  { value: '__lanches', label: 'Lanches (lanchonete + hamburgueria)', segments: ['lanchonete', 'hamburgueria'] },
]

/** Segmento escolhido no filtro ('' = todos; grupo começa com "__"). */
export function matchesSegment(p: Prospect, value: string): boolean {
  if (!value) return true
  const group = SEGMENT_GROUPS.find((g) => g.value === value)
  return group ? group.segments.includes(p.segment ?? '') : p.segment === value
}

export function readOrigin(raw: string): ProspectOrigin | null {
  try {
    const o = JSON.parse(raw) as Partial<ProspectOrigin>
    if (typeof o.lat === 'number' && typeof o.lon === 'number' && Number.isFinite(o.lat) && Number.isFinite(o.lon)) {
      return { lat: o.lat, lon: o.lon, label: typeof o.label === 'string' ? o.label.slice(0, 120) : '' }
    }
  } catch { /* vazio ou valor antigo */ }
  return null
}

export function prospectPoint(p: Prospect): GeoPoint | null {
  return typeof p.latitude === 'number' && typeof p.longitude === 'number' ? { lat: p.latitude, lon: p.longitude } : null
}

/** Distância em linha reta (km), fórmula de Haversine. */
export function distanceKm(a: GeoPoint, b: GeoPoint): number {
  const rad = (d: number) => (d * Math.PI) / 180
  const dLat = rad(b.lat - a.lat)
  const dLon = rad(b.lon - a.lon)
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a.lat)) * Math.cos(rad(b.lat)) * Math.sin(dLon / 2) ** 2
  return 6371 * 2 * Math.asin(Math.min(1, Math.sqrt(h)))
}

/** Distância do lead até o ponto de partida (null = lead sem posição ou sem ponto definido). */
export function prospectDistance(p: Prospect, origin: GeoPoint | null): number | null {
  const point = prospectPoint(p)
  return origin && point ? distanceKm(origin, point) : null
}

/** "350 m", "1,2 km", "18 km"; posição só pela cidade leva "~" (aproximada). */
export function formatDistance(km: number, approximate = false): string {
  const text = km < 1
    ? `${Math.max(50, Math.round((km * 1000) / 50) * 50)} m`
    : km < 10
      ? `${km.toLocaleString('pt-BR', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} km`
      : `${Math.round(km)} km`
  return approximate ? `~${text}` : text
}

/** Ordem "mais perto primeiro"; lead sem posição vai para o fim. */
export function compareByDistance(origin: GeoPoint | null) {
  return (a: Prospect, b: Prospect): number => {
    const da = prospectDistance(a, origin)
    const db = prospectDistance(b, origin)
    if (da === null && db === null) return 0
    if (da === null) return 1
    if (db === null) return -1
    return da - db
  }
}

export interface NextStep {
  day: number
  /** decide = sem mensagem: escolher entre "Perdido" (com retomada) e "Respondeu". */
  channel: 'whatsapp' | 'instagram' | 'decide'
  label: string
}

/** Próximo passo do lead (null quando ele está fechado sem retomada). */
export function nextStep(p: Prospect): NextStep | null {
  if (isRecontact(p)) return { day: 0, channel: 'whatsapp', label: p.status === 'outro_sistema' ? 'Retomar: comparar com o sistema atual' : 'Retomar contato' }
  if (CLOSED_STATUSES.includes(p.status)) return null
  if (p.status === 'respondeu') return { day: 0, channel: 'whatsapp', label: 'Marcar a chamada de 15 min' }
  if (p.status === 'agendado') return { day: 0, channel: 'whatsapp', label: 'Fazer a chamada de implantação' }
  if (p.status === 'teste') return { day: 0, channel: 'whatsapp', label: 'Acompanhar o 1º pedido' }
  // 1º contato já foi pelo Instagram: o 2º vai pelo WhatsApp (quando houver).
  if (p.touches === 1 && p.lastChannel === 'instagram') return { day: 2, channel: 'whatsapp', label: 'WhatsApp: segue o direct' }
  return CADENCE[p.touches] ?? { day: 13, channel: 'decide', label: 'Sem resposta: marcar como perdido' }
}

/* ---------- Horário de funcionamento e melhor hora para o contato ---------- */

/** Intervalo em minutos desde 00:00; `end` pode passar de 1440 (atravessa a meia-noite). */
export interface HoursInterval { start: number; end: number }
/** Segunda (0) a domingo (6). */
export type HoursWeek = HoursInterval[][]

const OSM_DAYS = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'] as const
export const WEEKDAY_SHORT = ['seg', 'ter', 'qua', 'qui', 'sex', 'sáb', 'dom'] as const
export const WEEKDAY_LONG = ['Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado', 'Domingo'] as const
export const MAX_SHIFTS_PER_DAY = 3

function emptyWeek(): HoursWeek {
  return Array.from({ length: 7 }, () => [])
}

function dayIndex(value: string): number {
  return OSM_DAYS.findIndex((d) => d.toLowerCase() === value.trim().toLowerCase())
}

function parseDays(value: string): number[] | null {
  const out: number[] = []
  for (const part of value.split(',')) {
    const range = part.trim().split('-')
    if (range.length > 2) return null
    const from = dayIndex(range[0])
    const to = range.length === 2 ? dayIndex(range[1]) : from
    if (from < 0 || to < 0) return null
    for (let d = from; ; d = (d + 1) % 7) {
      if (!out.includes(d)) out.push(d)
      if (d === to) break
    }
  }
  return out.length ? out : null
}

function minutesOf(h: string, m: string): number | null {
  const hours = Number(h)
  const minutes = Number(m)
  if (minutes > 59 || hours > 24 || (hours === 24 && minutes > 0)) return null
  return hours * 60 + minutes
}

/**
 * Lê o horário (subconjunto do opening_hours do OSM, igual a OpeningHours.Parse no catalog-api):
 * "Mo-Fr 11:00-15:00,18:00-23:00; Sa 18:00-23:00", "24/7", "Mo off". Null quando não é aceito.
 */
export function parseOpeningHours(value: string | null | undefined): HoursWeek | null {
  const text = (value ?? '').trim()
  if (!text || text.length > 200) return null
  const week = emptyWeek()
  if (text === '24/7') return week.map(() => [{ start: 0, end: 1440 }])
  let any = false
  for (const raw of text.split(';')) {
    const rule = raw.trim()
    if (!rule) continue
    let daysPart: string | null = null
    let timesPart = rule
    if (!/^\d/.test(rule)) {
      const space = rule.indexOf(' ')
      if (space < 0) return null
      daysPart = rule.slice(0, space)
      timesPart = rule.slice(space + 1).trim()
    }
    const days = daysPart === null ? [0, 1, 2, 3, 4, 5, 6] : parseDays(daysPart)
    if (!days) return null
    const intervals: HoursInterval[] = []
    if (timesPart !== 'off' && timesPart !== 'closed') {
      for (const piece of timesPart.split(',')) {
        const m = /^(\d{1,2}):(\d{2})-(\d{1,2}):(\d{2})$/.exec(piece.trim())
        if (!m) return null
        const start = minutesOf(m[1], m[2])
        const end = minutesOf(m[3], m[4])
        if (start === null || start === 1440 || end === null || start === end) return null
        intervals.push({ start, end: end < start ? end + 1440 : end })
      }
      if (intervals.length === 0 || intervals.length > MAX_SHIFTS_PER_DAY) return null
      intervals.sort((a, b) => a.start - b.start)
      for (let i = 1; i < intervals.length; i++) if (intervals[i].start < intervals[i - 1].end) return null
    }
    for (const d of days) week[d] = intervals.map((x) => ({ ...x }))
    any = true
  }
  return any ? week : null
}

export function hhmm(minutes: number): string {
  const m = ((minutes % 1440) + 1440) % 1440
  const v = minutes === 1440 ? 1440 : m
  return `${String(Math.floor(v / 60)).padStart(2, '0')}:${String(v % 60).padStart(2, '0')}`
}

function osmInterval(it: HoursInterval): string {
  return `${hhmm(it.start)}-${hhmm(it.end > 1440 ? it.end - 1440 : it.end)}`
}

/** Agrupa dias seguidos com o mesmo horário: [[0, 4, chave], …]. */
function groupDays(week: HoursWeek, keyOf: (day: HoursInterval[]) => string): [number, number, string][] {
  const keys = week.map(keyOf)
  const groups: [number, number, string][] = []
  for (let i = 0; i < 7; i++) {
    if (!week[i].length) continue
    let j = i
    while (j + 1 < 7 && week[j + 1].length && keys[j + 1] === keys[i]) j++
    groups.push([i, j, keys[i]])
    i = j
  }
  return groups
}

function isAlwaysOpen(week: HoursWeek): boolean {
  return week.every((d) => d.length === 1 && d[0].start === 0 && d[0].end === 1440)
}

/** Semana → texto canônico (igual a OpeningHours.Format). '' quando tudo fechado (= não sei). */
export function formatOpeningHours(week: HoursWeek): string {
  if (isAlwaysOpen(week)) return '24/7'
  return groupDays(week, (d) => d.map(osmInterval).join(','))
    .map(([i, j, key]) => `${i === j ? OSM_DAYS[i] : `${OSM_DAYS[i]}-${OSM_DAYS[j]}`} ${key}`)
    .join('; ')
}

function intervalsLabel(day: HoursInterval[]): string {
  return day.map((it) => `${hhmm(it.start)}–${hhmm(it.end > 1440 ? it.end - 1440 : it.end)}`).join(' e ')
}

/** "seg–sex 11:00–15:00 e 18:00–23:00 · sáb 18:00–23:00 · dom fechado". Texto fora do formato volta como está. */
export function openingHoursLabel(value: string | null | undefined): string | null {
  if (!value) return null
  const week = parseOpeningHours(value)
  if (!week) return value
  if (isAlwaysOpen(week)) return 'aberto 24 horas'
  const parts = groupDays(week, (d) => intervalsLabel(d))
    .map(([i, j, label]) => `${i === j ? WEEKDAY_SHORT[i] : `${WEEKDAY_SHORT[i]}–${WEEKDAY_SHORT[j]}`} ${label}`)
  const closed = week.map((d, i) => (d.length ? null : WEEKDAY_SHORT[i])).filter(Boolean)
  if (closed.length) parts.push(`${closed.join(', ')} fechado`)
  return parts.join(' · ')
}

/**
 * Horas de movimento (almoço e jantar): quem está atendendo não lê mensagem de venda.
 * O bom horário é com a loja aberta fora delas ou até 1 h antes de abrir (preparando), entre 8h e 22h.
 */
export const PEAK_WINDOWS: HoursInterval[] = [{ start: 11 * 60 + 30, end: 14 * 60 }, { start: 18 * 60 + 30, end: 21 * 60 + 30 }]
export const PRE_OPEN_MINUTES = 60
const CONTACT_DAY: HoursInterval = { start: 8 * 60, end: 22 * 60 }
const MIN_WINDOW = 15

/** Aberto no relógio do dia (0–1440), incluindo o que sobrou da madrugada do dia anterior. */
function openOnDay(week: HoursWeek, day: number): HoursInterval[] {
  const own = week[day].map((it) => ({ start: it.start, end: Math.min(it.end, 1440) }))
  const spill = week[(day + 6) % 7].filter((it) => it.end > 1440).map((it) => ({ start: 0, end: it.end - 1440 }))
  return [...spill, ...own]
}

function mergeIntervals(list: HoursInterval[]): HoursInterval[] {
  const sorted = [...list].sort((a, b) => a.start - b.start)
  const out: HoursInterval[] = []
  for (const it of sorted) {
    const last = out[out.length - 1]
    if (last && it.start <= last.end) last.end = Math.max(last.end, it.end)
    else out.push({ ...it })
  }
  return out
}

function subtract(list: HoursInterval[], cut: HoursInterval): HoursInterval[] {
  return list.flatMap((it) => {
    if (cut.end <= it.start || cut.start >= it.end) return [it]
    const parts: HoursInterval[] = []
    if (cut.start > it.start) parts.push({ start: it.start, end: cut.start })
    if (cut.end < it.end) parts.push({ start: cut.end, end: it.end })
    return parts
  })
}

/** Janelas boas para falar com a loja num dia da semana (0 = segunda). */
export function contactWindows(week: HoursWeek, day: number): HoursInterval[] {
  const open = openOnDay(week, day)
  const pre = week[day].map((it) => ({ start: Math.max(0, it.start - PRE_OPEN_MINUTES), end: it.start }))
  let list = mergeIntervals([...open, ...pre])
  for (const peak of PEAK_WINDOWS) list = subtract(list, peak)
  return list
    .map((it) => ({ start: Math.max(it.start, CONTACT_DAY.start), end: Math.min(it.end, CONTACT_DAY.end) }))
    .filter((it) => it.end - it.start >= MIN_WINDOW)
}

export interface ContactTiming {
  /** good = bom agora; busy = aberto em horário de movimento; later = fechado, melhor mais tarde hoje; next = só em outro dia. */
  kind: 'good' | 'busy' | 'later' | 'next'
  label: string
  /** Quando é melhor ("até 17:00", "às 15:00", "amanhã às 10:00"). */
  detail: string
  /** Horário de hoje, para o título. */
  today: string
}

function spClock(now: Date): { day: number; minutes: number } {
  const sp = saoPaulo(now)
  return { day: (sp.getUTCDay() + 6) % 7, minutes: sp.getUTCHours() * 60 + sp.getUTCMinutes() }
}

/** Situação de agora para contato (null sem horário informado ou fora do formato). */
export function contactTiming(value: string | null | undefined, now = new Date()): ContactTiming | null {
  const week = parseOpeningHours(value)
  if (!week) return null
  const { day, minutes } = spClock(now)
  const openToday = openOnDay(week, day)
  const today = openToday.length ? intervalsLabel(week[day].length ? week[day] : openToday) : 'fechado'
  const isOpen = openToday.some((it) => minutes >= it.start && minutes < it.end)
  const windows = contactWindows(week, day)
  const current = windows.find((w) => minutes >= w.start && minutes < w.end)
  if (current) return { kind: 'good', label: 'Bom horário agora', detail: `até ${hhmm(current.end)}`, today }
  const later = windows.find((w) => w.start > minutes)
  if (later) return { kind: isOpen ? 'busy' : 'later', label: isOpen ? 'Em horário de movimento' : 'Fechado agora', detail: `melhor às ${hhmm(later.start)}`, today }
  for (let i = 1; i <= 7; i++) {
    const d = (day + i) % 7
    const first = contactWindows(week, d)[0]
    if (!first) continue
    const when = i === 1 ? 'amanhã' : WEEKDAY_SHORT[d]
    const label = isOpen ? 'Em horário de movimento' : openToday.length ? 'Já fechou hoje' : 'Fechado hoje'
    return { kind: isOpen ? 'busy' : 'next', label, detail: `melhor ${when} às ${hhmm(first.start)}`, today }
  }
  return { kind: isOpen ? 'busy' : 'next', label: isOpen ? 'Aberto agora' : 'Fechado agora', detail: 'sem horário calmo conhecido', today }
}

/** Para marcar uma chamada num dia (AAAA-MM-DD): horário daquele dia, janelas boas e uma sugestão de hora. */
export function dayContactPlan(value: string | null | undefined, dayIso: string): { hours: string; windows: string; suggestion: string | null } | null {
  const week = parseOpeningHours(value)
  const date = new Date(`${dayIso}T12:00:00Z`)
  if (!week || Number.isNaN(date.getTime())) return null
  const day = (date.getUTCDay() + 6) % 7
  const open = openOnDay(week, day)
  const windows = contactWindows(week, day)
  return {
    hours: open.length ? intervalsLabel(week[day].length ? week[day] : open) : 'fechado',
    windows: windows.map((w) => `${hhmm(w.start)}–${hhmm(w.end)}`).join(', '),
    suggestion: windows[0] ? hhmm(Math.ceil(windows[0].start / 15) * 15) : null,
  }
}

/* ---------- Cardápio digital que o lead já usa (comparações) ---------- */

/** Sistemas mais comuns. Os do comparativo (lib/comparativo.ts) usam a mesma chave; "outro" abre campo de texto. */
export const DIGITAL_MENU_OPTIONS: { value: string; label: string }[] = [
  ...COMPETITORS.map((c) => ({ value: c.key, label: c.name })),
  { value: 'aiqfome', label: 'aiqfome' },
  { value: '99food', label: '99Food' },
  { value: 'saipos', label: 'Saipos' },
  { value: 'proprio', label: 'Site ou sistema próprio' },
  { value: 'outro', label: 'Outro' },
]

export const DIGITAL_MENU_ANSWERS = [
  { value: '', label: 'Não sei' },
  { value: 'sim', label: 'Sim' },
  { value: 'nao', label: 'Não' },
] as const

/** Valor gravado em `digitalMenuName`: chave da lista ou, em "Outro", o nome digitado. Vazio = falta informar. */
export function digitalMenuNameFrom(choice: string, other: string): string {
  if (choice === 'outro') return other.trim().replace(/\s+/g, ' ').slice(0, 60)
  return choice
}

/** Separa um `digitalMenuName` gravado em escolha da lista + texto de "Outro". */
export function splitDigitalMenuName(name: string | null | undefined): { choice: string; other: string } {
  if (!name) return { choice: '', other: '' }
  if (DIGITAL_MENU_OPTIONS.some((o) => o.value === name && o.value !== 'outro')) return { choice: name, other: '' }
  return { choice: 'outro', other: name === 'outro' ? '' : name }
}

/** Nome do sistema para exibir (chave conhecida → nome; texto de "Outro" → o próprio texto). */
export function digitalMenuSystemLabel(name: string | null | undefined): string {
  if (!name) return 'Não informado'
  return DIGITAL_MENU_OPTIONS.find((o) => o.value === name)?.label ?? name
}

/** Resumo curto para o cartão: "Usa Anota AI", "Sem cardápio digital" ou null (não sei). */
export function digitalMenuSummary(p: Pick<Prospect, 'digitalMenu' | 'digitalMenuName'>): string | null {
  if (p.digitalMenu === 'nao') return 'Sem cardápio digital'
  if (p.digitalMenu === 'sim') return p.digitalMenuName ? `Usa ${digitalMenuSystemLabel(p.digitalMenuName)}` : 'Tem cardápio digital'
  return null
}

export interface DigitalMenuGroup {
  key: string
  label: string
  leads: number
  /** Quantos deles viraram loja ativa / em teste. */
  won: number
  /** Em "Usa outro sistema" (para retomar depois). */
  parked: number
  lost: number
}

/** Quem usa o quê (sim por sistema, não e não informado), com quantos foram ganhos e perdidos. */
export function digitalMenuBreakdown(prospects: Prospect[]): DigitalMenuGroup[] {
  const map = new Map<string, DigitalMenuGroup>()
  for (const p of prospects) {
    const key = p.digitalMenu === 'nao' ? '__nao' : p.digitalMenu === 'sim' ? (p.digitalMenuName || '__sim') : '__nd'
    const label = key === '__nao' ? 'Sem cardápio digital' : key === '__sim' ? 'Tem (sistema não informado)' : key === '__nd' ? 'Não perguntado' : digitalMenuSystemLabel(key)
    const g = map.get(key) ?? { key, label, leads: 0, won: 0, parked: 0, lost: 0 }
    g.leads++
    if (p.status === 'ativo' || p.status === 'teste') g.won++
    if (p.status === 'outro_sistema') g.parked++
    if (p.status === 'perdido' || p.status === 'nao_contatar') g.lost++
    map.set(key, g)
  }
  return [...map.values()].sort((a, b) => (a.key === '__nd' ? 1 : b.key === '__nd' ? -1 : b.leads - a.leads))
}

/** Filtro da lista: '' todos, '__sim' qualquer sistema, '__nao' sem, '__nd' não perguntado, ou a chave/texto do sistema. */
export function matchesDigitalMenu(p: Prospect, filter: string): boolean {
  if (!filter) return true
  if (filter === '__sim') return p.digitalMenu === 'sim'
  if (filter === '__nao') return p.digitalMenu === 'nao'
  if (filter === '__nd') return !p.digitalMenu
  return p.digitalMenu === 'sim' && p.digitalMenuName === filter
}

/* ---------- Mensagens ---------- */

export const SENDER_KEY = 'wa-prospect-sender'
export const VIDEO_KEY = 'wa-prospect-video'

/** Gancho por segmento (só funcionalidades que existem no produto). */
const SEGMENT_HOOK: Record<string, string> = {
  pizzaria: 'pizza meio a meio direto no cardápio',
  hamburgueria: 'adicionais e “sem cebola” sem erro no pedido',
  lanchonete: 'adicionais e “sem cebola” sem erro no pedido',
  acai: 'açaí com adicionais montado pelo próprio cliente',
  confeitaria: 'encomendas com data marcada pelo cliente',
  marmitaria: 'pedido completo com endereço e forma de pagamento',
  salgaderia: 'pedido completo com endereço e forma de pagamento',
  acougue: 'catálogo de ofertas com pedido pelo link',
  gas: 'pedido de gás e água pelo link, com endereço certo',
  japones: 'combinados montados como combo, com preço de/por no cardápio',
  pastelaria: 'pedido completo com endereço e forma de pagamento',
  esfiharia: 'pedido completo com endereço e forma de pagamento',
  adega: 'catálogo de bebidas com pedido pelo link',
  padaria: 'pedido do café da manhã pelo link, com endereço certo',
}

export function signupLink(p: Pick<Prospect, 'campaign'>, medium = 'whatsapp'): string {
  const qs = new URLSearchParams({ utm_source: 'prospeccao', utm_medium: medium, utm_campaign: p.campaign })
  return `https://${PRIMARY_DOMAIN}/criar-loja?${qs}`
}

/**
 * Abordagem da mensagem: abre com uma pergunta direta sobre a dor.
 * - tempo: quanto tempo se perde anotando pedido; com o cardápio próprio o pedido chega pronto.
 * - economia: quanto se paga de comissão aos apps; com o cardápio próprio é 0%.
 */
export type MessageAngle = 'tempo' | 'economia'

export const MESSAGE_ANGLES: { value: MessageAngle; label: string; hint: string }[] = [
  { value: 'tempo', label: 'Ganho de tempo', hint: 'pedido chega pronto, sobra tempo para a cozinha' },
  { value: 'economia', label: 'Economia', hint: '0% de comissão contra os apps de delivery' },
]

/** Sistemas/sites de app de delivery (marketplace com comissão): para esses, a conversa é sobre economia. */
const COMMISSION_APPS = ['ifood', 'aiqfome', '99food', 'rappi']

/** Abordagem padrão: quem já vende por app (sistema informado ou site de app) → economia; os demais → tempo. */
export function defaultAngle(p: Pick<Prospect, 'digitalMenuName' | 'website'>): MessageAngle {
  const site = (p.website ?? '').toLowerCase()
  if (p.digitalMenuName && COMMISSION_APPS.includes(p.digitalMenuName)) return 'economia'
  if (COMMISSION_APPS.some((app) => site.includes(`${app}.`))) return 'economia'
  return 'tempo'
}

export interface MessageContext {
  sender?: string
  videoUrl?: string
  /** Sem valor: `defaultAngle` do lead. */
  angle?: MessageAngle
}

/** A mensagem tem versão por abordagem (1º e 2º toque e retomadas; o último já pergunta as duas coisas)? */
export function messageHasAngle(p: Prospect): boolean {
  if (isRecontact(p)) return true
  return (p.status === 'novo' || p.status === 'contatado') && p.touches <= 1
}

/** Saída fácil na 1ª mensagem e na retomada: quem pede para parar vai para "Não contatar". */
export const OPT_OUT_LINE = '(Se preferir não receber mensagens sobre isso, é só me avisar que não chamo mais 🙏)'

const MIN_PLAN_FEE = AFTER_TRIAL_PLAN.monthlyFee.toLocaleString('pt-BR', { style: 'currency', currency: 'BRL', minimumFractionDigits: 0 })

/** Mensagem pronta para o próximo passo do lead: uma pergunta direta, o ganho concreto e o link do teste. */
export function messageFor(p: Prospect, ctx: MessageContext = {}): string {
  const who = ctx.sender?.trim() ? `Aqui é ${ctx.sender.trim()}, do WaDelivery` : 'Aqui é do WaDelivery'
  const hook = SEGMENT_HOOK[p.segment ?? ''] ?? 'pedido completo com endereço e forma de pagamento'
  const step = nextStep(p)
  const medium = step?.channel === 'instagram' ? 'instagram' : 'whatsapp'
  const link = signupLink(p, medium)
  const angle = ctx.angle ?? defaultAngle(p)

  // Pergunta direta + ganho, por abordagem.
  const question = angle === 'economia'
    ? `quanto a ${p.name} paga por mês de comissão para app de delivery?`
    : `quanto tempo por dia vocês passam anotando pedido no WhatsApp, confirmando endereço e calculando troco?`
  const gain = angle === 'economia'
    ? `Quem vende R$ 10 mil/mês por app paga de R$ 1.200 a R$ 3.000 só de comissão. Com um cardápio online próprio é 0% de comissão, mensalidade fixa a partir de ${MIN_PLAN_FEE}, e o pedido chega pronto no painel e no WhatsApp (${hook}).`
    : `Com um cardápio online próprio, o cliente monta o pedido sozinho e ele chega pronto, com itens, endereço e forma de pagamento, no painel e no WhatsApp (${hook}). Sobra tempo para a cozinha e para atender melhor, e sem comissão por pedido.`
  // Fechamento do 1º toque: na economia, pergunta e saída fácil; no tempo, convite direto ao teste grátis.
  const close = angle === 'economia'
    ? `Quer que eu faça a conta com o faturamento de vocês?\n${OPT_OUT_LINE}`
    : 'Experimente o período gratuito, tenho certeza que vai gostar!'
  const shortGain = angle === 'economia'
    ? 'Se a comissão dos apps pesa aí, o cardápio próprio é 0% de comissão, com mensalidade fixa.'
    : 'Se anotar pedido no WhatsApp toma tempo aí, o cardápio próprio resolve: o cliente monta e o pedido chega pronto.'

  if (p.status === 'respondeu') {
    return `Que bom! Posso montar o cardápio da ${p.name} junto com você? Leva uns 15 minutos numa chamada. Qual o melhor horário hoje ou amanhã?`
  }
  if (p.status === 'agendado') {
    const when = p.nextActionAt ? ` ${new Intl.DateTimeFormat('pt-BR', { weekday: 'long', day: '2-digit', month: '2-digit', timeZone: 'America/Sao_Paulo' }).format(new Date(p.nextActionAt))}` : ''
    return `Oi! Confirmando nossa chamada${when} para montar o cardápio da ${p.name} 🙂 Se puder, já separa o logo e os 5 produtos mais vendidos com preço. Se ainda não criou a loja, é por aqui (grátis, sem cartão): ${link}`
  }
  if (isRecontact(p) && p.status === 'outro_sistema') {
    const system = p.digitalMenuName ? digitalMenuSystemLabel(p.digitalMenuName) : 'o seu sistema atual'
    const ask = angle === 'economia'
      ? `Quanto vocês pagam hoje por mês, somando mensalidade e comissão?`
      : `Os pedidos já chegam prontos ou ainda tem que anotar e conferir à mão?`
    return `Oi, tudo bem? ${who} 👋 Da última vez você comentou que a ${p.name} usa ${system}. Como está sendo? ${ask}\nSe quiser comparar, o WaDelivery tem mensalidade fixa a partir de ${MIN_PLAN_FEE} e 0% de comissão, e o teste é grátis e sem cartão: dá para usar os dois lado a lado antes de decidir. ${link}\n${OPT_OUT_LINE}`
  }
  if (isRecontact(p)) {
    return `Oi, tudo bem? ${who} 👋 Falamos há um tempo sobre o cardápio online da ${p.name}. Uma pergunta: ${question}\n${shortGain} O teste continua grátis e eu monto o cardápio com você em 15 min: ${link}\n${OPT_OUT_LINE}`
  }
  if (p.status === 'teste') {
    return `Oi! Vi que a ${p.name} já está no WaDelivery 🎉 Já fez o pedido de teste? Se quiser, coloco o link na bio do Instagram e no status do WhatsApp junto com você.`
  }
  switch (p.touches) {
    case 0:
      return `Oi, tudo bem? ${who} 👋 Uma pergunta rápida: ${question}\n${gain}\nDá para testar grátis, sem cartão: ${link}\n${close}`
    case 1: {
      const opening = p.lastChannel === 'presencial' ? `Conversamos pessoalmente sobre um cardápio online para a ${p.name}.`
        : p.lastChannel === 'ligacao' ? `Falamos por telefone sobre um cardápio online para a ${p.name}.`
        : p.lastChannel === 'instagram' ? `Te chamei no Instagram sobre um cardápio online para a ${p.name}; por aqui fica mais fácil?`
        : `Te chamei no WhatsApp sobre um cardápio online para a ${p.name}; se preferir falar por aqui, me chama 🙂`
      return `Oi! ${who}. ${opening} ${shortGain} Teste grátis, sem cartão: ${link}`
    }
    case 2:
      return ctx.videoUrl?.trim()
        ? `Oi de novo! Gravei um vídeo curto mostrando como o cliente pede pelo link e o pedido chega pronto no WhatsApp: ${ctx.videoUrl.trim()}\nO teste é grátis e sem cartão: ${link}`
        : `Oi de novo! Só para mostrar como fica: o cliente abre o link, monta o pedido (${hook}) e ele chega pronto no seu WhatsApp, sem comissão. O teste é grátis e sem cartão: ${link}`
    default:
      return `Última mensagem para não incomodar 🙂 Só uma pergunta: hoje o que pesa mais aí, o tempo anotando pedido ou a comissão dos apps? Se agora não é o momento, tudo bem: posso te procurar daqui a alguns meses? Se quiser testar quando der: ${link}`
  }
}

/** Link do WhatsApp com a mensagem; '' sem número. */
export function waLink(whatsApp: string | null | undefined, text: string): string {
  const digits = String(whatsApp ?? '').replace(/\D/g, '')
  if (!digits) return ''
  return `https://wa.me/${digits}?text=${encodeURIComponent(text)}`
}

export function instagramLink(handle: string | null | undefined): string {
  return handle ? `https://instagram.com/${handle.replace(/^@/, '')}` : ''
}

/** Pesquisa manual (gratuita) no Google Maps para achar telefone, nota e horário. */
export function googleMapsSearchUrl(p: Pick<Prospect, 'name' | 'city' | 'state'>): string {
  return `https://www.google.com/maps/search/${encodeURIComponent([p.name, p.city, p.state].filter(Boolean).join(' '))}`
}

/** Pesquisa manual do perfil no Instagram (pelo buscador, que não exige login). */
export function instagramSearchUrl(p: Pick<Prospect, 'name' | 'city'>): string {
  return `https://www.google.com/search?q=${encodeURIComponent(`${p.name} ${p.city ?? ''} site:instagram.com`)}`
}

export function prospectSummary(p: Prospect): string {
  const parts = [segmentLabel(p.segment), [p.city, p.state].filter(Boolean).join('/')]
  if (p.rating) parts.push(`★ ${p.rating.toFixed(1)}${p.ratingCount ? ` (${p.ratingCount})` : ''}`)
  return parts.filter(Boolean).join(' · ')
}

/* ---------- Playbook ---------- */

export const PLAYBOOK_NOTE =
  'Baseado no caminho que funcionou para plataformas de delivery que cresceram com pequenos restaurantes no Brasil: abordagem direta pelo WhatsApp, implantação assistida e prova de economia contra a comissão dos apps. As taxas são estimativas até a sua lista ter dados próprios.'

export const PLAYBOOK = [
  {
    title: '1. Escolha bem quem abordar',
    items: [
      'Comece por hamburguerias, pizzarias, marmitarias, açaí e lanchonetes: mais pedidos de delivery e mais dor com comissão.',
      'Antes de chamar, abra a loja no Google Maps ou no Instagram (de graça, à mão): prefira quem tem de 50 a 500 avaliações e nota 4,2+ (já têm movimento, mas não são redes).',
      'Celular cadastrado = dá para chamar no WhatsApp. Sem site próprio (ou só link do iFood/Instagram) = ainda não têm canal direto.',
      'A busca usa o OpenStreetMap (gratuito): muitos lugares vêm sem telefone. Complete o WhatsApp ou o @ do Instagram em “Editar” e o lead entra na fila.',
      'A pontuação de 0 a 100 de cada lead junta esses sinais: comece sempre pelos maiores.',
      'Achou uma loja por conta própria (Instagram, indicação, passou na frente)? Use “+ Adicionar lead”, diga onde achou e, se já falou com ela, informe o contato feito: ela entra na cadência no passo certo.',
    ],
  },
  {
    title: '2. Mensagem curta com a dor concreta',
    items: [
      'Abra com uma pergunta direta sobre a dor, não com o produto. Duas abordagens prontas (escolha na janela da mensagem):',
      'Ganho de tempo: “quanto tempo por dia vocês passam anotando pedido, confirmando endereço e calculando troco?” → o pedido chega pronto e sobra tempo para a cozinha. Padrão para quem não vende por app.',
      'Economia: “quanto vocês pagam por mês de comissão para app?” → quem vende R$ 10 mil/mês por app paga de R$ 1.200 a R$ 3.000; no cardápio próprio é 0%. Padrão para quem já usa iFood, aiqfome, 99Food ou Rappi.',
      'Feche com uma única pergunta (“posso montar com você em 15 min?” ou “quer que eu faça a conta com o seu faturamento?”): rende mais resposta que um texto longo.',
      'Personalize com o nome da loja e o gancho do segmento (as mensagens prontas já fazem isso).',
      'Pergunte se já usa cardápio digital e qual. Anote no lead (“Já possui cardápio digital?”): a aba Leads mostra de quais sistemas você mais converte.',
    ],
  },
  {
    title: '3. Cadência de 4 toques em 10 dias',
    items: [
      'D0 WhatsApp → D2 Instagram (direct) → D5 WhatsApp com vídeo de 1 min → D10 última mensagem.',
      'A maioria das respostas vem do 2º ou 3º toque: não pare no primeiro.',
      'Sem resposta 3 dias depois do 4º toque (D13), o lead volta à fila pedindo a decisão: marque como perdido e siga para o próximo.',
      'Já usa outro sistema (Anota AI, Goomer, iFood próprio…)? Informe qual no selo do cartão: o lead vai para “Usa outro sistema”, sai da cadência e do quadro principal e volta à fila na data de retomada (90 dias por padrão) com uma mensagem de comparação.',
      'Perdido não é para sempre: “agora não”, “achou caro” e “sem resposta” ganham uma data de retomada (30 a 90 dias) e voltam à fila com uma mensagem própria.',
      'Pediu para não ser contatado: “Não contatar”, sempre.',
    ],
  },
  {
    title: 'Cuidado com o WhatsApp (não perca o número)',
    items: [
      'Mensagens demais para quem não tem o seu número salvo geram denúncias e o WhatsApp restringe a conta. A fila de hoje respeita um limite diário de primeiras mensagens (20 por padrão; ajuste em “Suas mensagens”).',
      'Número novo? Comece com 10 a 15 por dia e suba aos poucos. Espere uns 2 minutos entre um envio e outro e personalize cada mensagem.',
      'Use o WhatsApp Business com foto, descrição e site preenchidos: perfil completo passa confiança e recebe menos denúncias.',
      'A 1ª mensagem de economia e as retomadas trazem uma saída fácil (“é só me avisar que não chamo mais”); a de ganho de tempo termina com o convite ao teste grátis. Quem pedir para parar: “Não contatar” na hora.',
      'Bateu o limite? Complete o dia com Instagram, ligação ou visita, que não contam no limite.',
    ],
  },
  {
    title: '4. Respondeu? Implantação assistida',
    items: [
      'Ofereça montar o cardápio junto, numa chamada de 15 min: é o que mais converte em quem já teve êxito.',
      'Marque dia e hora na hora (“Marcar chamada” → coluna “Chamada marcada”). No dia, o lead aparece na fila com a mensagem de confirmação; se não acontecer, use “Remarcar”.',
      'Use o cardápio de exemplo do segmento e o assistente de fotos do painel para ganhar tempo.',
      'Mande o link de cadastro deste lead (botão “Copiar link”): a loja criada por ele aparece ligada ao lead aqui.',
    ],
  },
  {
    title: '5. Ativar, não só cadastrar',
    items: [
      'O teste só vale se a loja receber pedido: a meta conta lojas com pedido nos últimos 7 dias.',
      'Nas primeiras 48 h: pedido de teste, link na bio do Instagram e no status do WhatsApp, QR Code no balcão.',
      'Acompanhe o checklist “Complete sua loja” no Dashboard e chame quem parou numa etapa.',
    ],
  },
  {
    title: '6. Revisão semanal no Quadro',
    items: [
      'Uma vez por semana, olhe o Quadro da esquerda para a direita: onde os cartões se acumulam é o gargalo.',
      'Muitos em “Contatado” e poucos em “Respondeu”: revise a mensagem do 1º toque ou o perfil de quem você está abordando.',
      'Muitos em “Respondeu” e poucos em “Chamada marcada”: proponha horário na própria resposta (“hoje às 15h ou amanhã às 10h?”).',
      'Muitos em “Em teste” sem virar “Ativo”: falta implantação — pedido de teste, link na bio e QR Code no balcão.',
      'Na aba Leads, veja de quais sistemas e de que origem vêm os que viram loja e priorize esses perfis.',
    ],
  },
  {
    title: '7. Prova social e indicação',
    items: [
      'Cada loja ativa vira caso: “a loja X recebeu N pedidos sem comissão no 1º mês”.',
      'Use o caso nas abordagens da mesma cidade e do mesmo segmento.',
      'Peça ao lojista satisfeito a indicação de um conhecido do ramo.',
    ],
  },
]

export const CALL_SCRIPT = [
  'Abra o painel da loja junto (acesso de suporte) e confirme nome, logo e horário.',
  'Troque os produtos de exemplo pelos 5 mais vendidos, com preço e foto.',
  'Configure taxa de entrega e Pix.',
  'Faça o pedido de teste com o lojista vendo o pedido chegar.',
  'Combine onde o link vai hoje: bio do Instagram, status e resposta automática do WhatsApp Business.',
]

export const OBJECTIONS = [
  {
    q: '“Já uso o iFood.”',
    a: 'Continue no iFood para ser encontrado. O WaDelivery é para o cliente que já te conhece pedir de novo sem comissão: o link vai na bio, no status e no saquinho.',
  },
  {
    q: '“Não tenho tempo.”',
    a: 'Eu monto o cardápio com você em 15 minutos; a loja já nasce com um cardápio de exemplo do seu segmento.',
  },
  {
    q: '“É caro.”',
    a: 'O teste é grátis. Depois, R$ 100/mês equivale à comissão de uns 8 pedidos de R$ 100 num app que cobra 12%.',
  },
  {
    q: '“Já tenho cardápio digital.”',
    a: 'Ótimo: você já sabe o valor do canal próprio. Compare mensalidade, comissão e limite de pedidos; o teste grátis permite usar os dois lado a lado antes de decidir.',
  },
  {
    q: '“Meus clientes não vão saber usar.”',
    a: 'O cliente só abre o link e monta o pedido, que chega pronto no WhatsApp. Quem prefere ligar continua ligando: o pedido por telefone também é lançado no painel.',
  },
]

/* ---------- Histórico: resultados dos contatos ---------- */

/** Situações que contam como "respondeu" (o lead saiu da cadência para a conversa). */
const REPLIED_STATUSES: ProspectStatus[] = ['respondeu', 'agendado', 'teste', 'ativo']
const PRE_REPLY_STATUSES: (ProspectStatus | null)[] = ['novo', 'contatado', 'perdido', 'outro_sistema', null]

export interface ContactRow {
  key: string
  label: string
  sent: number
  replies: number
  /** Mediana de horas entre o contato e a resposta. */
  medianHours: number | null
}

export interface StageRow {
  status: ProspectStatus
  /** Leads que já saíram da etapa (base da mediana). */
  left: number
  /** Leads que estão nela agora (pelo histórico). */
  inStage: number
  medianDays: number | null
}

export interface ContactResults {
  byStep: ContactRow[]
  byChannel: ContactRow[]
  /** Contatos com abordagem registrada (tempo, economia), por abordagem e toque. */
  byAngle: ContactRow[]
  stages: StageRow[]
  contacts: number
  replies: number
}

function median(values: number[]): number | null {
  if (!values.length) return null
  const v = [...values].sort((a, b) => a - b)
  const mid = Math.floor(v.length / 2)
  return v.length % 2 ? v[mid] : (v[mid - 1] + v[mid]) / 2
}

function stepKey(e: ProspectHistoryEntry): { key: string; label: string } {
  if (e.kind === 'contato' && e.note === 'Retomada') return { key: 'retomada', label: 'Retomada (perdido)' }
  if (e.kind === 'anterior') return { key: 'anterior', label: 'Antes de entrar na lista' }
  const n = Math.min(Math.max(e.step ?? 1, 1), 5)
  const cadence = CADENCE[n - 1]
  return n <= 4 ? { key: `t${n}`, label: `${n}º toque${cadence ? ` · ${cadence.label.split(':')[0]} (D${cadence.day})` : ''}` } : { key: 't5', label: '5º toque ou mais' }
}

/**
 * Resultados a partir do histórico: cada resposta (saída de novo/contatado/perdido para respondeu ou
 * adiante) é creditada ao último contato antes dela; tempo em cada etapa pelas mudanças de situação.
 */
export function contactResults(entries: ProspectHistoryEntry[], channelLabel: (v: string | null) => string): ContactResults {
  const byProspect = new Map<string, ProspectHistoryEntry[]>()
  for (const e of entries) {
    const list = byProspect.get(e.prospectId) ?? []
    list.push(e)
    byProspect.set(e.prospectId, list)
  }
  const stepRows = new Map<string, ContactRow & { hours: number[]; order: number }>()
  const channelRows = new Map<string, ContactRow & { hours: number[]; order: number }>()
  const angleRows = new Map<string, ContactRow & { hours: number[]; order: number }>()
  const angleKey = (e: ProspectHistoryEntry) => {
    if (!e.angle) return null
    const label = MESSAGE_ANGLES.find((a) => a.value === e.angle)?.label ?? e.angle
    const step = e.kind === 'contato' && e.note === 'Retomada' ? 'retomada' : `${Math.min(e.step ?? 1, 5)}º toque`
    const angleOrder = MESSAGE_ANGLES.findIndex((a) => a.value === e.angle)
    const stepOrder = step === 'retomada' ? 9 : Math.min(e.step ?? 1, 5)
    return { key: `${e.angle}|${step}`, label: `${label} · ${step}`, order: stepOrder * 10 + Math.max(0, angleOrder) }
  }
  const stageTimes = new Map<ProspectStatus, number[]>()
  const stageNow = new Map<ProspectStatus, number>()
  let contacts = 0
  let replies = 0
  const row = (map: typeof stepRows, key: string, label: string, order: number) => {
    let r = map.get(key)
    if (!r) map.set(key, (r = { key, label, sent: 0, replies: 0, medianHours: null, hours: [], order }))
    return r
  }
  const stepOrder = (key: string) => (key === 'anterior' ? 0 : key === 'retomada' ? 9 : Number(key.slice(1)))

  byProspect.forEach((list) => {
    list.sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id)
    let lastContact: ProspectHistoryEntry | null = null
    let stage: { status: ProspectStatus; since: number } | null = null
    for (const e of list) {
      const at = Date.parse(e.at)
      if (e.kind === 'contato' || e.kind === 'anterior') {
        contacts++
        const s = stepKey(e)
        row(stepRows, s.key, s.label, stepOrder(s.key)).sent++
        row(channelRows, e.channel ?? 'whatsapp', channelLabel(e.channel ?? 'whatsapp'), 0).sent++
        const ak = angleKey(e)
        if (ak) row(angleRows, ak.key, ak.label, ak.order).sent++
        lastContact = e
      }
      const to = e.toStatus
      if ((e.kind === 'situacao' || e.kind === 'contato' || e.kind === 'criado') && to) {
        if (e.kind === 'situacao' && REPLIED_STATUSES.includes(to) && PRE_REPLY_STATUSES.includes(e.fromStatus) && lastContact) {
          replies++
          const hours = Math.max(0, (at - Date.parse(lastContact.at)) / 3_600_000)
          const s = stepKey(lastContact)
          const a = row(stepRows, s.key, s.label, stepOrder(s.key))
          a.replies++
          a.hours.push(hours)
          const c = row(channelRows, lastContact.channel ?? 'whatsapp', channelLabel(lastContact.channel ?? 'whatsapp'), 0)
          c.replies++
          c.hours.push(hours)
          const ak = angleKey(lastContact)
          if (ak) {
            const g = row(angleRows, ak.key, ak.label, ak.order)
            g.replies++
            g.hours.push(hours)
          }
          lastContact = null // uma resposta por rodada de contatos
        }
        if (stage && stage.status !== to) {
          const times = stageTimes.get(stage.status) ?? []
          times.push((at - stage.since) / 86_400_000)
          stageTimes.set(stage.status, times)
        }
        if (!stage || stage.status !== to) stage = { status: to, since: at }
      }
    }
    if (stage) stageNow.set(stage.status, (stageNow.get(stage.status) ?? 0) + 1)
  })

  const finish = (rows: (ContactRow & { hours: number[]; order: number })[]): ContactRow[] =>
    rows.map((r) => ({ key: r.key, label: r.label, sent: r.sent, replies: r.replies, medianHours: median(r.hours) }))
  return {
    byStep: finish([...stepRows.values()].sort((a, b) => a.order - b.order)),
    byChannel: finish([...channelRows.values()].sort((a, b) => b.sent - a.sent)),
    byAngle: finish([...angleRows.values()].sort((a, b) => a.order - b.order)),
    stages: (['novo', 'contatado', 'respondeu', 'agendado', 'teste'] as ProspectStatus[]).map((status) => ({
      status,
      left: stageTimes.get(status)?.length ?? 0,
      inStage: stageNow.get(status) ?? 0,
      medianDays: median(stageTimes.get(status) ?? []),
    })),
    contacts,
    replies,
  }
}
