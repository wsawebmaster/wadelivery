import { getApiBaseUrl } from './admin-api'

/**
 * Funil da landing (aba Marketing do painel Dev): soma 1 num contador do dia no servidor. Sem cookie,
 * sem identificador e sem ferramenta externa. Cada evento conta uma vez por visita (sessionStorage).
 * Lista fechada igual a MarketingCounters.Allowed no catalog-api.
 */
export type LandingEvent =
  | { event: 'visit'; key: 'home' | 'planos' | 'criar-loja' }
  | { event: 'cta'; key: 'criar-loja' | 'ver-planos' | 'whatsapp' | 'plano' }
  | { event: 'signup_step'; key: '1' | '2' | '3' | '4' }
  | { event: 'signup_done' }

const SESSION_PREFIX = 'wa-lt:'

export function trackLanding(ev: LandingEvent): void {
  if (typeof window === 'undefined') return
  const key = 'key' in ev ? ev.key : '-'
  const marker = `${SESSION_PREFIX}${ev.event}:${key}`
  try {
    if (sessionStorage.getItem(marker)) return
    sessionStorage.setItem(marker, '1')
  } catch {
    /* sem sessionStorage: conta mesmo assim */
  }
  try {
    void fetch(`${getApiBaseUrl()}/api/v1/analytics/landing`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ event: ev.event, key }),
      keepalive: true,
      credentials: 'omit',
    }).catch(() => undefined)
  } catch {
    /* estatística: falha não atrapalha a página */
  }
}
