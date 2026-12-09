import { getApiBaseUrl } from './admin-api'
import { externalHost, readSignupOrigin } from './attribution'

/**
 * Funil da landing (aba Marketing do painel Dev): soma 1 num contador do dia no servidor. Sem cookie,
 * sem identificador e sem ferramenta externa. Cada evento conta uma vez por visita (sessionStorage).
 * Lista fechada igual a MarketingCounters.Allowed no catalog-api.
 *
 * Perfil do visitante (sem pedir permissão): a primeira visita da sessão e o cadastro concluído levam
 * `visitor` — estado/cidade/país aproximados pelo IP (cabeçalhos da Vercel, `/api/visitor-geo`), origem
 * (utm_source ou site de onde veio), se já tinha visitado antes (só uma data no localStorage, sem
 * identificador) e se a tela é de toque. Dispositivo, sistema, navegador e horário o servidor deduz sozinho.
 */
export type LandingEvent =
  | { event: 'visit'; key: 'home' | 'planos' | 'criar-loja' }
  | { event: 'cta'; key: 'criar-loja' | 'ver-planos' | 'whatsapp' | 'plano' }
  | { event: 'signup_step'; key: '1' | '2' | '3' | '4' }
  | { event: 'signup_done' }

interface VisitorInfo {
  uf?: string | null
  city?: string | null
  country?: string | null
  utmSource?: string
  referrer?: string
  returning?: boolean
  touch?: boolean
}

const SESSION_PREFIX = 'wa-lt:'
const VISITOR_MARK = `${SESSION_PREFIX}visitor`
const GEO_KEY = `${SESSION_PREFIX}geo`
/** Última visita (só a data, AAAA-MM-DD): diz se a pessoa já veio antes, sem identificá-la. */
const LAST_SEEN_KEY = 'wa-lt-last-visit'

function sessionGet(key: string): string | null {
  try { return sessionStorage.getItem(key) } catch { return null }
}
function sessionSet(key: string, value: string) {
  try { sessionStorage.setItem(key, value) } catch { /* ignora */ }
}

async function geo(): Promise<{ country?: string | null; region?: string | null; city?: string | null }> {
  const cached = sessionGet(GEO_KEY)
  if (cached) {
    try { return JSON.parse(cached) } catch { /* busca de novo */ }
  }
  try {
    const res = await fetch('/api/visitor-geo', { cache: 'no-store', credentials: 'omit' })
    if (!res.ok) return {}
    const data = await res.json()
    sessionSet(GEO_KEY, JSON.stringify(data))
    return data
  } catch {
    return {}
  }
}

function returningVisitor(): boolean | undefined {
  try {
    const today = new Date().toISOString().slice(0, 10)
    const last = localStorage.getItem(LAST_SEEN_KEY)
    localStorage.setItem(LAST_SEEN_KEY, today)
    return Boolean(last && last < today)
  } catch {
    return undefined
  }
}

/** Visita: origem desta chegada. Cadastro: a origem guardada para ele (primeira campanha/site em 30 dias). */
async function visitorInfo(firstVisit: boolean): Promise<VisitorInfo> {
  const g = await geo()
  const params = new URLSearchParams(window.location.search)
  const origin = firstVisit ? null : readSignupOrigin()
  return {
    country: g.country ?? null,
    uf: g.region ?? null,
    city: g.city ?? null,
    utmSource: (firstVisit ? params.get('utm_source')?.slice(0, 60) : origin?.utmSource) || undefined,
    referrer: firstVisit ? externalHost(document.referrer, window.location.hostname) : origin?.site,
    returning: firstVisit ? returningVisitor() : undefined,
    touch: typeof navigator !== 'undefined' && navigator.maxTouchPoints > 1,
  }
}

function send(body: Record<string, unknown>) {
  try {
    void fetch(`${getApiBaseUrl()}/api/v1/analytics/landing`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      keepalive: true,
      credentials: 'omit',
    }).catch(() => undefined)
  } catch {
    /* estatística: falha não atrapalha a página */
  }
}

export function trackLanding(ev: LandingEvent): void {
  if (typeof window === 'undefined') return
  const key = 'key' in ev ? ev.key : '-'
  const marker = `${SESSION_PREFIX}${ev.event}:${key}`
  if (sessionGet(marker)) return
  sessionSet(marker, '1')

  // Perfil: na primeira visita da sessão (qualquer página) e no cadastro concluído.
  const firstVisit = ev.event === 'visit' && !sessionGet(VISITOR_MARK)
  if (firstVisit) sessionSet(VISITOR_MARK, '1')
  if (!firstVisit && ev.event !== 'signup_done') {
    send({ event: ev.event, key })
    return
  }
  void visitorInfo(firstVisit).then(
    (visitor) => send({ event: ev.event, key, visitor }),
    () => send({ event: ev.event, key }),
  )
}
