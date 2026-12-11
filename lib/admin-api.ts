// Cliente HTTP do painel /admin. Fala com a API do catálogo/plataforma
// (gateway :5100 no stack completo, catalog-api :5101 no modo leve).
import { clearAdminSession, getAdminSession } from './admin-session'
import { browserApiBase } from './api-base'

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

let unauthorizedHandler: (() => void) | null = null
export function setUnauthorizedHandler(fn: (() => void) | null) {
  unauthorizedHandler = fn
}

export function getApiBaseUrl(): string {
  if (typeof window !== 'undefined') {
    const globalOverride = (window as unknown as { API_BASE_URL?: string }).API_BASE_URL
    if (globalOverride) return String(globalOverride).replace(/\/$/, '')
  }

  const env = process.env.NEXT_PUBLIC_API_BASE_URL
  if (env && env.trim()) {
    // Página aberta pelo IP da rede (celular): "localhost" vira o host da página.
    return browserApiBase(env, typeof window !== 'undefined' ? window.location.hostname : null)
  }

  if (typeof window !== 'undefined') {
    const host = window.location.hostname
    const isLan =
      host === 'localhost' ||
      host === '127.0.0.1' ||
      !host.includes('.') ||
      /^10\./.test(host) ||
      /^192\.168\./.test(host) ||
      /^172\.(1[6-9]|2\d|3[01])\./.test(host)
    return `http://${isLan ? host : 'localhost'}:5100`
  }

  return 'http://localhost:5100'
}

interface RequestOptions extends RequestInit {
  auth?: boolean
}

export async function adminFetch<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { auth = true, headers, ...rest } = options
  const finalHeaders = new Headers(headers)
  finalHeaders.set('Accept', 'application/json')

  if (auth) {
    const session = getAdminSession()
    if (session?.token) finalHeaders.set('Authorization', `Bearer ${session.token}`)
  }

  let res: Response
  try {
    res = await fetch(`${getApiBaseUrl()}${path}`, {
      ...rest,
      headers: finalHeaders,
      cache: 'no-store',
    })
  } catch {
    throw new ApiError(0, 'Não foi possível conectar à API.')
  }

  if (res.status === 401) {
    clearAdminSession()
    unauthorizedHandler?.()
    throw new ApiError(401, 'Sessão expirada. Faça login novamente.')
  }

  if (!res.ok) {
    let message = `Erro ${res.status}`
    try {
      const body = await res.json()
      message = body?.error || body?.message || message
    } catch {
      // resposta sem corpo JSON
    }
    throw new ApiError(res.status, message)
  }

  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}

export interface LoginResponse {
  token: string
  username: string
  role: string
}

export async function adminLogin(username: string, password: string): Promise<LoginResponse> {
  return adminFetch<LoginResponse>('/api/v1/auth/login', {
    method: 'POST',
    auth: false,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password }),
  })
}

export interface StoreStats {
  fetchedAt: string
  error: string | null
  lastAccessAt: string | null
  menuViews30d: number
  menuViewsTotal: number
  orders30d: number | null
  ordersTotal: number | null
  ordersAvailable: boolean
}

export interface PlatformStore {
  id: string
  name: string
  status: string
  plan: string | null
  segment: string | null
  active: boolean
  monthlyFee: number
  courtesy: boolean
  paymentStatus: string
  nextDueAt: string | null
  lastPaymentAt: string | null
  createdAt: string
  updatedAt: string
  storeId: number | null
  city: string | null
  state: string | null
  domain: string | null
  frontUrl: string | null
  adminUrl: string | null
  backUrl: string | null
  lastAccessAt: string | null
  logoUrl: string | null
  email: string | null
  phone: string | null
  contactName: string | null
  stats: StoreStats | null
  courtesyUntil?: string | null
  paymentNotes?: string | null
  payments?: PlatformPayment[]
  billingBlocked?: boolean
  billingBlockSuspendedUntil?: string | null
  abandonedAt?: string | null
  /** Ciclo da cobrança em meses (1, 3, 6 ou 12). */
  billingCycleMonths?: number
  /** Dia fixo do vencimento (1–28); null = livre. */
  dueDay?: number | null
  discountPercent?: number
  pendingMonthlyFee?: number | null
  pendingFeeFrom?: string | null
  lastReminderAt?: string | null
  /** Plano pedido pelo lojista no painel ("Ver planos"); limpo quando a plataforma aplica um plano. */
  requestedPlan?: string | null
  requestedPlanAt?: string | null
  /** Nasceu sem Teste Grátis: documento (document), WhatsApp (phone) ou e-mail (email) já tinham usado o teste. */
  trialDeniedReason?: 'document' | 'phone' | 'email' | string | null
  /** Loja da plataforma que usou o teste antes (pode ter sido excluída). */
  trialDeniedFrom?: string | null
  /** Sinal fraco de repetição (mesmo endereço ou IP de outro cadastro recente): só para conferir. */
  repeatSuspect?: boolean
  /** Cobrança automática (Asaas): requested | pending_document | active | failed | canceled | disabled. */
  autoBillingStatus?: string | null
  autoBillingError?: string | null
  gatewaySubscriptionId?: string | null
  /** Link da fatura em aberto no Asaas. */
  nextInvoiceUrl?: string | null
  autoBillingCheckedAt?: string | null
  /** Origem do cadastro (aba Marketing): utm_source/medium/campaign, domínio de origem e "Como conheceu?". */
  signupUtmSource?: string | null
  signupUtmMedium?: string | null
  signupUtmCampaign?: string | null
  signupReferrer?: string | null
  signupHowFound?: string | null
  /** "Indique e ganhe": loja (id da plataforma) que indicou esta; suspeita; crédito já aplicado em quem indicou. */
  referredByStoreId?: string | null
  referralSuspect?: boolean | null
  referralRewardedAt?: string | null
  referralRewardPaymentId?: string | null
  /** "Cliente desde" informado pelo Dev (yyyy-MM-dd); sem valor vale a data do cadastro (createdAt). */
  clientSince?: string | null
  [key: string]: unknown
}

export function fetchPlatformStores(): Promise<PlatformStore[]> {
  return adminFetch<PlatformStore[]>('/api/v1/admin/platform-stores')
}

export interface PlatformPayment {
  paidAt: string
  amount: number
  note: string | null
  id?: string | null
  /** Primeira competência quitada (yyyy-MM). */
  referenceMonth?: string | null
  months?: number
  method?: string | null
  reversedAt?: string | null
  reversalReason?: string | null
  /** Id da cobrança no Asaas (lançado pela cobrança automática). */
  externalId?: string | null
  /** "asaas" = cobrança automática; vazio = registro manual. */
  source?: string | null
}

export type PaymentMethod = 'pix' | 'dinheiro' | 'cartao' | 'transferencia' | 'boleto' | 'outro'

export interface UpdateBillingInput {
  monthlyFee?: number
  courtesy?: boolean
  courtesyUntil?: string | null
  clearCourtesyUntil?: boolean
  nextDueAt?: string | null
  paymentNotes?: string | null
  billingCycleMonths?: number
  dueDay?: number | null
  clearDueDay?: boolean
  discountPercent?: number
  pendingMonthlyFee?: number | null
  pendingFeeFrom?: string | null
  clearPendingFee?: boolean
}

const jsonInit = (method: string, body: unknown): RequestInit => ({
  method,
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body),
})

/** Loja criada pelo painel Dev (mesmo provisionamento do /criar-loja). Valores em texto, como no formulário público. */
export interface DevCreateStoreInput {
  name: string
  slug: string
  segment: string
  plan: string
  phone: string
  email: string
  cep: string
  address: string
  number: string
  district: string
  city: string
  state: string
  deliveryFee: string
  maxDeliveryKm: string
}

export interface DevCreateStoreResult {
  store: PlatformStore | null
  result: {
    storeId: number
    slug: string
    publicUrl: string
    adminUrl: string
    adminUsername: string
    temporaryPassword: string
    acceptingOrders: boolean
    deliveryWarning: string | null
    emailSent: boolean
    trialDenied: boolean
    plan: string | null
  }
}

export function createPlatformStoreFull(input: DevCreateStoreInput): Promise<DevCreateStoreResult> {
  return adminFetch<DevCreateStoreResult>('/api/v1/admin/platform-stores/provision', jsonInit('POST', input))
}

export function updatePlatformBilling(id: string, input: UpdateBillingInput): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/billing`, jsonInit('PATCH', input))
}

export function registerPlatformPayment(
  id: string,
  input: { paidAt?: string; amount?: number; note?: string; nextDueAt?: string; months?: number; method?: PaymentMethod },
): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/payments`, jsonInit('POST', input))
}

export type ReferralStatus = 'em-teste' | 'aguardando-pagamento' | 'credito-pendente' | 'credito-aplicado' | 'perdida'

export interface ReferralItem {
  id: string
  name: string
  status: ReferralStatus
  createdAt: string
  rewardedAt: string | null
  suspect: boolean
  storeId: number | null
}

/** "Indique e ganhe" de uma loja (Services/Referrals.cs → PlatformReferralsDto). */
export interface PlatformReferrals {
  referredById: string | null
  referredByName: string | null
  suspect: boolean
  /** Motivo para não aplicar crédito agora (teste, cortesia, protegida, inativa); null = pode. */
  canRewardError: string | null
  referrals: ReferralItem[]
}

export function fetchPlatformReferrals(id: string): Promise<PlatformReferrals> {
  return adminFetch<PlatformReferrals>(`/api/v1/admin/platform-stores/${id}/referrals`)
}

/** Aplica 1 mês grátis em quem indicou (lançamento de R$ 0 pelo registro de pagamento). */
export function rewardPlatformReferral(id: string, referredId: string): Promise<PlatformReferrals> {
  return adminFetch<PlatformReferrals>(`/api/v1/admin/platform-stores/${id}/referrals/${referredId}/reward`, jsonInit('POST', {}))
}

export function reversePlatformPayment(id: string, paymentId: string, reason?: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(
    `/api/v1/admin/platform-stores/${id}/payments/${encodeURIComponent(paymentId)}/reverse`,
    jsonInit('POST', { reason }),
  )
}

export function setPlatformStoreBlocked(id: string, blocked: boolean): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/block`, jsonInit('POST', { blocked }))
}

/** Aplica um plano por volume (lib/plans.ts): mensalidade do plano e limpa o pedido de upgrade. */
export function setPlatformPlan(id: string, plan: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/plan`, jsonInit('PATCH', { plan }))
}

export interface AutoBillingStatus {
  enabled: boolean
  sandbox: boolean
  provider: string
  webhookConfigured: boolean
  /** Payments ligado mas sem chave (no Docker, o "$" da chave no .env sem aspas simples). */
  keyMissing?: boolean
}

/** Cobrança automática ligada no servidor (Payments:Enabled + chave do Asaas)? */
export function getAutoBillingStatus(): Promise<AutoBillingStatus> {
  return adminFetch<AutoBillingStatus>('/api/v1/admin/platform-stores/auto-billing/status')
}

/** Sincroniza a loja com o Asaas agora: cria/atualiza/cancela a assinatura e concilia os pagamentos. */
export function syncAutoBilling(id: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/auto-billing/sync`, jsonInit('POST', {}))
}

/** Só no sandbox: paga a fatura em aberto mais antiga no Asaas e concilia na hora. */
export function simulateAutoBillingPayment(id: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/auto-billing/simulate-payment`, jsonInit('POST', {}))
}

export function enableAutoBilling(id: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/auto-billing/enable`, jsonInit('POST', {}))
}

export function disableAutoBilling(id: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/auto-billing/disable`, jsonInit('POST', {}))
}

export interface SegmentChangeResult {
  store: PlatformStore
  applied: { colors: boolean; logo: boolean; samplesRemoved: number; samplesAdded: number }
}

export function setPlatformSegment(
  id: string,
  segment: string,
  options: { applyPalette: boolean; applySamples: boolean },
): Promise<SegmentChangeResult> {
  return adminFetch<SegmentChangeResult>(
    `/api/v1/admin/platform-stores/${id}/segment`,
    jsonInit('PATCH', { segment, ...options }),
  )
}

/** Aparência do cardápio da loja vista pela plataforma (modelo de card + cores para a prévia). */
export interface StoreAppearance {
  tipoCard: string
  layoutCardapio: string | null
  estiloBotao: string | null
  corPrimaria: string | null
  corSecundaria: string | null
  corFundo: string | null
  corTexto: string | null
  /** false para lojas protegidas (Fabin mantém o visual original). */
  editable: boolean
  /** Exibição dos produtos: rolagem vertical ou carrossel horizontal (já com o padrão aplicado). */
  menuLayout: MenuLayout
  /** true quando a loja escolheu; false quando usa o padrão. */
  menuLayoutCustom: boolean
}

export type MenuLayout = 'vertical' | 'horizontal'

export function fetchStoreAppearance(id: string): Promise<StoreAppearance> {
  return adminFetch<StoreAppearance>(`/api/v1/admin/platform-stores/${id}/appearance`)
}

/** Altera o card (não vale para lojas protegidas) e/ou a exibição dos produtos (vale para todas). */
export function updateStoreAppearance(id: string, changes: { tipoCard?: string; menuLayout?: MenuLayout }): Promise<StoreAppearance> {
  return adminFetch<StoreAppearance>(`/api/v1/admin/platform-stores/${id}/appearance`, jsonInit('PATCH', changes))
}

export interface SegmentPalette {
  segment: string
  name: string
  corPrimaria: string
  corSecundaria: string
  corFundo: string
  corTexto: string
}

export function fetchSegmentPalettes(): Promise<{ segments: SegmentPalette[] }> {
  return adminFetch<{ segments: SegmentPalette[] }>('/api/v1/segment-palettes', { auth: false })
}

// ── Página da loja (plataforma) ──
const storePath = (id: string) => `/api/v1/admin/platform-stores/${id}`

export function fetchPlatformStore(id: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(storePath(id))
}

/** PUT é upsert completo: envie o objeto atual mesclado com as alterações. */
/** "Cliente desde" da loja: "yyyy-MM-dd" ou "" (volta à data do cadastro). */
export function setPlatformClientSince(id: string, clientSince: string): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(`/api/v1/admin/platform-stores/${id}/client-since`, jsonInit('PATCH', { clientSince }))
}

export function updatePlatformStore(id: string, data: Record<string, unknown>): Promise<PlatformStore> {
  return adminFetch<PlatformStore>(storePath(id), jsonInit('PUT', data))
}

/** Exclui a loja: desativa (cardápio fora do ar); arquivos apagados após o prazo; dá para desfazer. */
export function deletePlatformStore(id: string): Promise<void> {
  return adminFetch<void>(storePath(id), { method: 'DELETE' })
}

export interface StorePurgeResult {
  name: string
  storeId: number | null
  slug: string | null
  orders: number
  products: number
  users: number
  files: number
}

/** Exclusão definitiva (só loja inativa e não protegida; exige o nome exato). Não tem volta. */
export function purgePlatformStore(id: string, confirmName: string): Promise<StorePurgeResult> {
  return adminFetch<StorePurgeResult>(`${storePath(id)}/purge`, jsonInit('POST', { confirmName }))
}

export interface SupportAccess {
  code: string
  storeId: number
  slug: string
  expiresInSeconds: number
}

/** Código de uso único (60 s) para abrir /{slug}/admin como administrador da loja (acesso de suporte, auditado). */
export function createSupportAccess(id: string): Promise<SupportAccess> {
  return adminFetch<SupportAccess>(`${storePath(id)}/support-access`, jsonInit('POST', {}))
}

export interface StoreUser {
  id: number
  username: string
  role: string
  storeId: number | null
  displayName?: string | null
  hasPin?: boolean
}

export function fetchStoreUsers(id: string): Promise<StoreUser[]> {
  return adminFetch<StoreUser[]>(`${storePath(id)}/users`)
}

export function createStoreUser(
  id: string,
  input: { username: string; password: string; role: string; displayName?: string },
): Promise<StoreUser> {
  return adminFetch<StoreUser>(`${storePath(id)}/users`, jsonInit('POST', input))
}

export function resetStoreUserPassword(id: string, userId: number, password: string): Promise<{ ok: boolean }> {
  return adminFetch<{ ok: boolean }>(`${storePath(id)}/users/${userId}/reset-password`, jsonInit('POST', { password }))
}

export function deleteStoreUser(id: string, userId: number): Promise<void> {
  return adminFetch<void>(`${storePath(id)}/users/${userId}`, { method: 'DELETE' })
}

export function uploadPlatformLogo(id: string, file: File): Promise<PlatformStore> {
  const body = new FormData()
  body.append('file', file)
  return adminFetch<PlatformStore>(`${storePath(id)}/logo`, { method: 'POST', body })
}

export interface AuditEntry {
  id: number
  at: string
  actor: string
  action: string
  platformStoreId: string | null
  storeId: number | null
  storeName: string | null
  details: Record<string, unknown> | null
}

export function fetchStoreAudit(id: string, limit = 50): Promise<AuditEntry[]> {
  return adminFetch<AuditEntry[]>(`${storePath(id)}/audit?limit=${limit}`)
}

export function fetchPlatformAudit(limit = 20): Promise<AuditEntry[]> {
  return adminFetch<AuditEntry[]>(`/api/v1/admin/platform-stores/audit?limit=${limit}`)
}

export function logReminder(id: string, note?: string): Promise<void> {
  return adminFetch<void>(`${storePath(id)}/audit`, jsonInit('POST', { action: 'reminder.whatsapp', note }))
}

export interface PlatformStoreActivity {
  platformStoreId: string
  storeId: number | null
  orders30d: number
  ordersTotal: number
  lastOrderAt: string | null
  menuViews30d: number
  ownProducts: number
  sampleProducts: number
  ownerLoggedIn: boolean
  /** Checklist "Complete sua loja" (store_onboarding). null = o painel ainda não enviou progresso. */
  onboardingDone?: number | null
  onboardingTotal?: number | null
  /** Primeira etapa pendente (id de lib/onboarding-steps.ts); null com progresso = terminou. */
  onboardingFirstPending?: string | null
  onboardingCompletedAt?: string | null
  /** Pedidos do mês-calendário (São Paulo, sem cancelados) e limite do plano (null = sem limite). */
  ordersThisMonth?: number
  orderLimit?: number | null
  /** Uso comparado ao limite: no Teste Grátis, pedidos do teste; nos planos pagos, do mês. */
  planOrders?: number | null
  /** Fim do Teste Grátis (15 dias ou antes, ao chegar a 30 pedidos); null fora do teste. */
  trialEndsAt?: string | null
}

/** Assinatura leve da lista de lojas (muda quando uma loja é criada, alterada, excluída ou acessada). */
export interface PlatformStoresStamp {
  stamp: string
  count: number
  lastChangeAt: string | null
}

export function fetchPlatformStoresStamp(): Promise<PlatformStoresStamp> {
  return adminFetch<PlatformStoresStamp>('/api/v1/admin/platform-stores/changes')
}

export function fetchPlatformOverview(): Promise<PlatformStoreActivity[]> {
  return adminFetch<PlatformStoreActivity[]>('/api/v1/admin/platform-stores/overview')
}

/** Pedidos (sem cancelados) por loja num período de dias de São Paulo [from, to] (yyyy-MM-dd). */
export interface PlatformOrderCounts {
  from: string
  to: string
  /** false sem banco de pedidos (a contagem não é confiável). */
  available: boolean
  items: { platformStoreId: string; orders: number }[]
}

export function fetchPlatformOrderCounts(from: string, to: string): Promise<PlatformOrderCounts> {
  const qs = new URLSearchParams({ from, to })
  return adminFetch<PlatformOrderCounts>(`/api/v1/admin/platform-stores/order-counts?${qs}`)
}

/** Padrões das lojas novas: teste grátis (dias) e mensalidade. Não alteram lojas já cadastradas. */
export interface BillingDefaults {
  trialDays: number
  monthlyFee: number
  /** false sem PostgreSQL (valem só os valores da configuração). */
  editable: boolean
  configTrialDays: number
  configMonthlyFee: number
}

export function fetchBillingDefaults(): Promise<BillingDefaults> {
  return adminFetch<BillingDefaults>('/api/v1/admin/platform-stores/billing-defaults')
}

export function updateBillingDefaults(input: { trialDays?: number; monthlyFee?: number }): Promise<BillingDefaults> {
  return adminFetch<BillingDefaults>('/api/v1/admin/platform-stores/billing-defaults', jsonInit('PUT', input))
}

/**
 * Temas sazonais da landing. null = automático pela data (Natal 1º–25/12, Réveillon 26/12–1º/1;
 * ver lib/seasonal.ts). Backend antigo não traz newYear (fica undefined = automático).
 */
export interface SiteSeasonal {
  christmas: boolean | null
  /** false sem PostgreSQL: nada pode ser gravado. */
  editable: boolean
  /** Quando o Natal foi escolhido. */
  updatedAt: string | null
  newYear?: boolean | null
  newYearUpdatedAt?: string | null
}

export function fetchSiteSeasonal(): Promise<SiteSeasonal> {
  return adminFetch<SiteSeasonal>('/api/v1/admin/platform-stores/site-seasonal')
}

/**
 * Grava um tema (enabled null = automático pela data). `christmas` vai junto no formato antigo, para um
 * backend sem temas (rollback) não apagar a escolha do Natal ao salvar o Réveillon.
 */
export function updateSiteSeasonal(input: { theme: 'christmas' | 'newyear'; enabled: boolean | null; christmas: boolean | null }): Promise<SiteSeasonal> {
  return adminFetch<SiteSeasonal>('/api/v1/admin/platform-stores/site-seasonal', jsonInit('PUT', input))
}

export function runPlatformBilling(): Promise<{ changed: number }> {
  return adminFetch<{ changed: number }>('/api/v1/admin/platform-stores/billing/run', { method: 'POST' })
}

/* ---------- Ferramentas: backup das lojas do remoto (/admin/lojas → Ferramentas) ---------- */

/** Resumo de uma loja num dos lados (remoto ou local). */
export interface BackupIndexItem {
  id: string
  name: string
  storeId: number | null
  slug: string | null
  plan: string | null
  status: string
  active: boolean
  deletedAt: string | null
  nextDueAt: string | null
  lastPaymentAt: string | null
  payments: number
  paymentsTotal: number
  updatedAt: string
  products: number
  orders: number
  lastOrderAt: string | null
}

export interface BackupLocalMatch {
  platformId: string | null
  storeId: number | null
  /** "id" (mesmo registro), "slug" ou null (não existe no local: será criada). */
  by: 'id' | 'slug' | null
  /** Loja com backend próprio (Fabin): do remoto vem só a cobrança. */
  ownBackend: boolean
}

export interface RemoteBackupStore {
  remote: BackupIndexItem
  match: BackupLocalMatch
  local: BackupIndexItem | null
}

export interface RemoteBackupList {
  remoteBaseUrl: string
  stores: RemoteBackupStore[]
}

export interface BackupTableDiff {
  table: string
  local: number
  remote: number
  onlyLocal: number
  onlyRemote: number
  changed: number
}

export interface BackupCompareResult {
  id: string
  name: string
  mode: 'mirror' | 'own-backend'
  existsLocal: boolean
  tables: BackupTableDiff[]
  platform: { field: string; local: string | null; remote: string | null }[]
  paymentsLocal: number
  paymentsRemote: number
  paymentsTotalLocal: number
  paymentsTotalRemote: number
  warnings: string[]
}

export interface BackupRunResult {
  id: string
  name: string
  slug: string | null
  mode: 'mirror' | 'own-backend'
  created: boolean
  storeId: number | null
  tables: { table: string; rows: number }[]
  payments: number
  imagesDownloaded: number
  imagesExisting: number
  imagesFailed: number
  file: string | null
  warnings: string[]
}

/** Lojas do remoto (login Dev do .env do catalog-api) com a loja local correspondente. */
export function fetchRemoteBackupStores(): Promise<RemoteBackupList> {
  return adminFetch<RemoteBackupList>('/api/v1/admin/tools/remote/stores')
}

/** Compara uma loja do remoto com a local, sem alterar nada. */
export function compareRemoteStore(id: string): Promise<BackupCompareResult> {
  return adminFetch<BackupCompareResult>(`/api/v1/admin/tools/remote/stores/${encodeURIComponent(id)}/compare`, { method: 'POST' })
}

/** Baixa tudo da loja do remoto para o local (o remoto substitui; loja nova é criada). */
export function backupRemoteStore(id: string): Promise<BackupRunResult> {
  return adminFetch<BackupRunResult>(`/api/v1/admin/tools/remote/stores/${encodeURIComponent(id)}/backup`, { method: 'POST' })
}

export interface TrafficDay {
  date: string
  pageviews: number
  apiHits: number
}

export interface TrafficHour {
  label: string
  hour: number
  date: string
  pageviews: number
  apiHits: number
}

export interface TrafficSummary {
  days: number
  timeZone: string
  pageviewsToday: number
  pageviewsPeriod: number
  apiHitsToday: number
  apiHitsPeriod: number
  peakHourLabel: string | null
  peakHourCount: number
  last24Hours: TrafficHour[]
  daily: TrafficDay[]
  topRoutes: { route: string; count: number }[]
  railway: { dashboardUrl: string; apiHitsPeriod: number; note: string; estimatedNote: string }
}

/** Contador do funil da landing (tabela marketing_daily; dia em São Paulo). */
export interface LandingFunnelRow {
  day: string
  event: string
  key: string
  count: number
}

export interface LandingFunnelResponse {
  enabled: boolean
  days: number
  rows: LandingFunnelRow[]
}

export function fetchLandingFunnel(days = 30): Promise<LandingFunnelResponse> {
  return adminFetch<LandingFunnelResponse>(`/api/v1/admin/marketing/landing?days=${days}`)
}

export function fetchPlatformTraffic(days = 7): Promise<TrafficSummary> {
  return adminFetch<TrafficSummary>(`/api/v1/admin/platform-traffic?days=${days}`)
}

export type StoreStatsDto = StoreStats

export function fetchStoreStats(): Promise<StoreStatsDto> {
  return adminFetch<StoreStatsDto>('/api/v1/admin/platform/store-stats')
}

export interface OrdersDashboard {
  totalOrders: number
  ordersToday: number
  openOrders: number
  deliveredOrders: number
  cancelledOrders: number
  grossRevenue: number
  averageTicket: number
  period: string
  periodLabel: string
}

export function fetchOrdersDashboard(period = 'today'): Promise<OrdersDashboard> {
  return adminFetch<OrdersDashboard>(`/api/v1/orders/dashboard?period=${period}`)
}

export interface StoreConfig {
  name?: string
  active?: boolean
  acceptingOrders?: boolean
  whatsapp?: string
  phone?: string
  [key: string]: unknown
}

export function fetchStoreConfig(): Promise<StoreConfig> {
  return adminFetch<StoreConfig>('/api/v1/store', { auth: false })
}

export interface PublicProduct {
  id: string
  name: string
  price: number
  available: boolean
  showInMenu?: boolean
}

export interface PublicCategory {
  id: string
  title?: string
  showInMenu?: boolean
  items?: PublicProduct[]
}

export interface PublicCatalog {
  categories: PublicCategory[]
}

export function fetchPublicCatalog(): Promise<PublicCatalog> {
  return adminFetch<PublicCatalog>('/api/v1/catalog', { auth: false })
}

export interface HealthProbe {
  label: string
  url: string
  ok: boolean
  status: number | null
  service?: string | null
}

export async function probeHealth(path: string, label: string): Promise<HealthProbe> {
  const url = `${getApiBaseUrl()}${path}`
  try {
    const res = await fetch(url, { cache: 'no-store' })
    let service: string | null = null
    if (res.ok) {
      try {
        const body = (await res.clone().json()) as { service?: string }
        service = body?.service ?? null
      } catch {
        // resposta sem corpo JSON
      }
    }
    return { label, url, ok: res.ok, status: res.status, service }
  } catch {
    return { label, url, ok: false, status: null, service: null }
  }
}

/**
 * Sonda a saúde de forma agnóstica ao modo de execução:
 * - base apontando para o gateway (:5100) → sonda gateway + catálogo + pedidos;
 * - base apontando direto para um serviço (modo leve, :5101) → devolve só ele,
 *   evitando "offline" falso em rotas que só existem no gateway.
 */
export async function probeServiceHealth(): Promise<HealthProbe[]> {
  const base = await probeHealth('/api/v1/health', 'API')
  if (base.service && base.service !== 'gateway') {
    const label =
      base.service === 'catalog-api'
        ? 'Catálogo'
        : base.service === 'orders-api'
          ? 'Pedidos'
          : base.service
    return [{ ...base, label }]
  }

  const [catalog, orders] = await Promise.all([
    probeHealth('/api/v1/health/catalog', 'Catálogo'),
    probeHealth('/api/v1/health/orders', 'Pedidos'),
  ])
  return [{ ...base, label: 'Gateway' }, catalog, orders]
}

// ---------- Prospecção (possíveis clientes da plataforma) ----------

export type ProspectStatus = 'novo' | 'contatado' | 'respondeu' | 'agendado' | 'teste' | 'ativo' | 'outro_sistema' | 'perdido' | 'nao_contatar'

export interface Prospect {
  id: string
  placeId: string | null
  /** osm (busca no OpenStreetMap) ou manual. */
  source: 'osm' | 'manual' | string
  name: string
  segment: string | null
  city: string | null
  state: string | null
  address: string | null
  phone: string | null
  /** Só dígitos com DDI (5519999998888); null quando o telefone não é celular. */
  whatsApp: string | null
  instagram: string | null
  website: string | null
  mapsUrl: string | null
  rating: number | null
  ratingCount: number | null
  score: number
  status: ProspectStatus
  /** Quando entrou na situação atual. */
  statusChangedAt: string | null
  touches: number
  lastContactAt: string | null
  /** Canal do último contato: whatsapp | instagram | ligacao | presencial | email. */
  lastChannel: string | null
  /** Onde o lead foi encontrado (FOUND_VIA_OPTIONS em lib/prospeccao.ts). */
  foundVia: string | null
  nextActionAt: string | null
  lostReason: string | null
  /** Já usa cardápio digital? sim | nao | null (não sei). */
  digitalMenu: 'sim' | 'nao' | null
  /** Qual: chave de DIGITAL_MENU_OPTIONS (lib/prospeccao.ts) ou o texto digitado em "Outro". */
  digitalMenuName: string | null
  /** Horário de funcionamento (subconjunto do opening_hours do OSM: "Mo-Fr 11:00-15:00,18:00-23:00; Sa 18:00-23:00"). */
  openingHours: string | null
  notes: string | null
  platformStoreId: string | null
  platformStoreName: string | null
  /** utm_campaign do link de cadastro deste lead (lead-{id}). */
  campaign: string
  createdAt: string
  updatedAt: string
  placeFetchedAt: string | null
  /** Posição do lead (para ordenar por distância); null = ainda não localizado. Backend antigo não envia. */
  latitude?: number | null
  longitude?: number | null
  /** De onde veio a posição: mapa (OpenStreetMap) | endereco | cidade (aproximada, centro da cidade) | falhou. */
  geoSource?: 'mapa' | 'endereco' | 'cidade' | 'falhou' | string | null
  /** Última edição do lugar no OpenStreetMap (só leads do mapa; null = ainda não lida). */
  osmEditedAt?: string | null
}

export interface ProspectInput {
  name?: string
  segment?: string
  city?: string
  state?: string
  address?: string
  phone?: string
  whatsApp?: string
  instagram?: string
  website?: string
  status?: ProspectStatus
  lostReason?: string
  /** '' = não sei. */
  digitalMenu?: 'sim' | 'nao' | ''
  digitalMenuName?: string
  /** '' limpa. */
  foundVia?: string
  /** Contatos já feitos por conta própria (0–4); com 1+, o lead entra na cadência a partir de lastContactAt. */
  touches?: number
  lastContactAt?: string
  lastChannel?: string
  /** Cria mesmo com outro lead de mesmo WhatsApp/Instagram/nome e cidade (o servidor recusa com 409 sem isto). */
  allowDuplicate?: boolean
  /** '' limpa (não sei). Formato de formatOpeningHours em lib/prospeccao.ts. */
  openingHours?: string
  notes?: string
  nextActionAt?: string
  clearNextAction?: boolean
  platformStoreId?: string
  clearPlatformStore?: boolean
}

export interface PlaceResult {
  placeId: string
  name: string
  address: string | null
  city: string | null
  state: string | null
  phone: string | null
  website: string | null
  /** Link do lugar no OpenStreetMap. */
  mapsUrl: string | null
  instagram: string | null
  /** Segmento provável pelo nome/etiquetas (null = não dá para saber). */
  segmentHint: string | null
  openingHours: string | null
  latitude?: number | null
  longitude?: number | null
  /** Última edição do lugar no OpenStreetMap. */
  editedAt?: string | null
}

export interface ProspectSearchItem {
  place: PlaceResult
  score: number
  whatsApp: string | null
  /** Já está na lista de leads. */
  prospectId: string | null
  closed: boolean
}

export interface ProspectSearchStatus {
  enabled: boolean
  /** Fonte da busca: osm = OpenStreetMap (gratuito, sem chave). */
  source: string
  editable: boolean
  maxSearchesPerDay: number
  searchesLeftToday: number
}

const prospectsPath = '/api/v1/admin/platform-stores/prospects'

export function fetchProspects(): Promise<Prospect[]> {
  return adminFetch<Prospect[]>(prospectsPath)
}

export function createProspect(input: ProspectInput): Promise<Prospect> {
  return adminFetch<Prospect>(prospectsPath, jsonInit('POST', input))
}

export function updateProspect(id: string, input: ProspectInput): Promise<Prospect> {
  return adminFetch<Prospect>(`${prospectsPath}/${id}`, jsonInit('PATCH', input))
}

export function deleteProspect(id: string): Promise<void> {
  return adminFetch<void>(`${prospectsPath}/${id}`, { method: 'DELETE' })
}

/** Registra o contato feito agora e agenda o próximo pela cadência. */
/** `angle`: abordagem da mensagem (tempo | economia), para comparar as respostas na aba Resultados. */
export function touchProspect(id: string, channel?: string, message?: string, angle?: string): Promise<Prospect> {
  return adminFetch<Prospect>(`${prospectsPath}/${id}/touch`, jsonInit('POST', { ...(channel ? { channel } : {}), ...(message ? { message } : {}), ...(angle ? { angle } : {}) }))
}

/** Registro do histórico do lead. */
export interface ProspectHistoryEntry {
  id: number
  prospectId: string
  at: string
  /** criado | contato | anterior | situacao | nota */
  kind: 'criado' | 'contato' | 'anterior' | 'situacao' | 'nota' | string
  channel: string | null
  /** Número do toque (contato) ou total informado (anterior). */
  step: number | null
  fromStatus: ProspectStatus | null
  toStatus: ProspectStatus | null
  /** Texto enviado (só no histórico de um lead; a lista geral não traz). */
  message: string | null
  note: string | null
  /** Abordagem da mensagem do contato: tempo | economia (null = sem abordagem ou antes do registro). */
  angle: string | null
}

export function fetchProspectHistory(id: string): Promise<ProspectHistoryEntry[]> {
  return adminFetch<ProspectHistoryEntry[]>(`${prospectsPath}/${id}/history`)
}

export function addProspectNote(id: string, text: string, channel?: string): Promise<ProspectHistoryEntry> {
  return adminFetch<ProspectHistoryEntry>(`${prospectsPath}/${id}/notes`, jsonInit('POST', { text, channel: channel ?? '' }))
}

/** Contatos e mudanças de situação de todos os leads (sem o texto das mensagens), mais antigos primeiro. */
export function fetchAllProspectHistory(days = 365): Promise<ProspectHistoryEntry[]> {
  return adminFetch<ProspectHistoryEntry[]>(`${prospectsPath}/history?days=${days}`)
}

export function refreshProspect(id: string): Promise<Prospect> {
  return adminFetch<Prospect>(`${prospectsPath}/${id}/refresh`, jsonInit('POST', {}))
}

/** Uma rodada de localização dos leads sem posição (o painel repete enquanto `remaining` > 0). */
export function locateProspects(retryFailed = false): Promise<{ located: number; failed: number; remaining: number; updated: Prospect[] }> {
  return adminFetch(`${prospectsPath}/locate${retryFailed ? '?retryFailed=true' : ''}`, jsonInit('POST', {}))
}

export interface SegmentSuggestion { id: string; name: string; current: string | null; suggested: string }

/** Leads do mapa cujo segmento difere do que o OpenStreetMap indica (só leitura). */
export function fetchSegmentSuggestions(): Promise<{ items: SegmentSuggestion[]; checked: number; unavailable: number }> {
  return adminFetch(`${prospectsPath}/segment-suggestions`)
}

/** CEP ou endereço → posição (mesmo geocodificador gratuito da taxa de entrega). */
export function geocodeAddress(query: string): Promise<{ displayName: string; latitude: number; longitude: number }> {
  return adminFetch('/api/v1/geo/geocode', jsonInit('POST', { query }))
}

export function fetchProspectSearchStatus(): Promise<ProspectSearchStatus> {
  return adminFetch<ProspectSearchStatus>(`${prospectsPath}/search/status`)
}

export function searchProspectPlaces(params: { q?: string; city: string; segment?: string }): Promise<{ query: string; items: ProspectSearchItem[]; searchesLeftToday: number }> {
  const qs = new URLSearchParams({ city: params.city })
  if (params.q) qs.set('q', params.q)
  if (params.segment) qs.set('segment', params.segment)
  return adminFetch(`${prospectsPath}/search?${qs}`)
}

export function importProspectPlaces(placeIds: string[], segment?: string): Promise<{ imported: number; skipped: number; prospects: Prospect[] }> {
  return adminFetch(`${prospectsPath}/import`, jsonInit('POST', { placeIds, segment }))
}
