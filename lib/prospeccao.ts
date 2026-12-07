// Prospecção de lojas (painel Dev, /admin/prospeccao): meta do mês, fila do dia, mensagens e playbook.
// Funções puras (sem chamadas à API). A cadência espelha ProspectRules no catalog-api.
import type { PlatformStore, PlatformStoreActivity, Prospect, ProspectHistoryEntry, ProspectStatus } from './admin-api'
import { PRIMARY_DOMAIN } from './tenant-hosts'
import { segmentLabel } from './segments'
import { COMPETITORS } from './comparativo'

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
export function todayQueue(prospects: Prospect[], now = new Date(), limit = 15, newPerDay = 12): Prospect[] {
  const due = prospects
    .filter((p) => isDue(p, now))
    .sort((a, b) => Date.parse(a.nextActionAt!) - Date.parse(b.nextActionAt!))
  const fresh = prospects
    .filter((p) => p.status === 'novo' && p.touches === 0 && (p.whatsApp || p.instagram || p.phone))
    .sort((a, b) => b.score - a.score)
    .slice(0, newPerDay)
  return [...due, ...fresh].slice(0, limit)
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
  marmitaria: 'pedido completo com endereço e pagamento',
  salgaderia: 'pedido completo com endereço e pagamento',
  acougue: 'catálogo de ofertas com pedido pelo link',
  gas: 'pedido de gás e água pelo link, com endereço certo',
}

export function signupLink(p: Pick<Prospect, 'campaign'>, medium = 'whatsapp'): string {
  const qs = new URLSearchParams({ utm_source: 'prospeccao', utm_medium: medium, utm_campaign: p.campaign })
  return `https://${PRIMARY_DOMAIN}/criar-loja?${qs}`
}

export interface MessageContext {
  sender?: string
  videoUrl?: string
}

/** Saída fácil na 1ª mensagem e na retomada: quem pede para parar vai para "Não contatar". */
export const OPT_OUT_LINE = '(Se preferir não receber mensagens sobre isso, é só me avisar que não chamo mais 🙏)'

/** Mensagem pronta para o próximo passo do lead (curta, com a dor concreta e o link do teste). */
export function messageFor(p: Prospect, ctx: MessageContext = {}): string {
  const who = ctx.sender?.trim() ? `Aqui é ${ctx.sender.trim()}, do WaDelivery` : 'Aqui é do WaDelivery'
  const hook = SEGMENT_HOOK[p.segment ?? ''] ?? 'pedido completo com endereço e pagamento'
  const step = nextStep(p)
  const medium = step?.channel === 'instagram' ? 'instagram' : 'whatsapp'
  const link = signupLink(p, medium)

  if (p.status === 'respondeu') {
    return `Que bom! Posso montar o cardápio da ${p.name} junto com você? Leva uns 15 minutos numa chamada. Qual o melhor horário hoje ou amanhã?`
  }
  if (p.status === 'agendado') {
    const when = p.nextActionAt ? ` ${new Intl.DateTimeFormat('pt-BR', { weekday: 'long', day: '2-digit', month: '2-digit', timeZone: 'America/Sao_Paulo' }).format(new Date(p.nextActionAt))}` : ''
    return `Oi! Confirmando nossa chamada${when} para montar o cardápio da ${p.name} 🙂 Se puder, já separa o logo e os 5 produtos mais vendidos com preço. Se ainda não criou a loja, é por aqui (grátis, sem cartão): ${link}`
  }
  if (isRecontact(p) && p.status === 'outro_sistema') {
    const system = p.digitalMenuName ? digitalMenuSystemLabel(p.digitalMenuName) : 'o seu sistema atual'
    return `Oi, tudo bem? ${who} 👋 Da última vez você comentou que a ${p.name} usa ${system}. Como está sendo? Se quiser comparar, o WaDelivery tem mensalidade fixa e 0% de comissão por pedido, e o teste é grátis e sem cartão: dá para usar os dois lado a lado antes de decidir. ${link}\n${OPT_OUT_LINE}`
  }
  if (isRecontact(p)) {
    return `Oi, tudo bem? ${who} 👋 Falamos há um tempo sobre o cardápio online da ${p.name}, sem comissão por pedido. Como estão as vendas pelo delivery? Se fizer sentido agora, o teste continua grátis e eu monto o cardápio com você em 15 min: ${link}\n${OPT_OUT_LINE}`
  }
  if (p.status === 'teste') {
    return `Oi! Vi que a ${p.name} já está no WaDelivery 🎉 Já fez o pedido de teste? Se quiser, coloco o link na bio do Instagram e no status do WhatsApp junto com você.`
  }
  switch (p.touches) {
    case 0:
      return `Oi, tudo bem? ${who} 👋 Vi a ${p.name} e queria te mostrar um cardápio online próprio, com o pedido chegando pronto no seu WhatsApp e 0% de comissão (${hook}). Quem vende R$ 10 mil/mês por app paga de R$ 1.200 a R$ 3.000 só de comissão. Dá para testar grátis, sem cartão: ${link}\nPosso montar o cardápio junto com você em 15 min?\n${OPT_OUT_LINE}`
    case 1:
      if (p.lastChannel === 'presencial') return `Oi! ${who}. Conversamos pessoalmente sobre um cardápio online para a ${p.name}, sem comissão por pedido. Deixo aqui o link para testar grátis, sem cartão: ${link}\nQuer que eu monte junto com você em 15 min?`
      if (p.lastChannel === 'ligacao') return `Oi! ${who}. Falamos por telefone sobre um cardápio online para a ${p.name}, sem comissão por pedido. Deixo aqui o link para testar grátis, sem cartão: ${link}`
      if (p.lastChannel === 'instagram') return `Oi! ${who}. Te chamei no Instagram sobre um cardápio online para a ${p.name}, sem comissão por pedido. Por aqui fica mais fácil? ${link}`
      return `Oi! ${who}. Te chamei no WhatsApp sobre um cardápio online para a ${p.name}, sem comissão por pedido. Se preferir falar por aqui, me chama 🙂 ${link}`
    case 2:
      return ctx.videoUrl?.trim()
        ? `Oi de novo! Gravei um vídeo curto mostrando como o cliente pede pelo link e o pedido chega pronto no WhatsApp: ${ctx.videoUrl.trim()}\nO teste é grátis e sem cartão: ${link}`
        : `Oi de novo! Só para mostrar como fica: o cliente abre o link, monta o pedido (${hook}) e ele chega pronto no seu WhatsApp, sem comissão. O teste é grátis e sem cartão: ${link}`
    default:
      return `Última mensagem para não incomodar 🙂 Se agora não é o momento, tudo bem. Posso te procurar daqui a alguns meses? Se quiser testar quando der: ${link}`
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
      '“Comissão de 12% a 30% → 0%”: quem vende R$ 10 mil/mês por app paga de R$ 1.200 a R$ 3.000 só de comissão.',
      'Uma pergunta no fim (“posso montar com você em 15 min?”) rende mais resposta que um texto longo.',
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
      'A 1ª mensagem e a retomada já trazem uma saída fácil (“é só me avisar que não chamo mais”). Quem pedir para parar: “Não contatar” na hora.',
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
