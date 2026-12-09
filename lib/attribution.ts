/**
 * Origem do cadastro (marketing): guarda no navegador a primeira campanha (UTM) e o site de onde a
 * pessoa chegou, por 30 dias, para o cadastro enviar junto. Sem cookie e sem ferramenta externa; o
 * servidor normaliza tudo de novo (SignupAttribution no catalog-api).
 */

const STORAGE_KEY = 'wa-signup-origin'
const TTL_MS = 30 * 86_400_000

/** "Como conheceu o WaDelivery?" — mesma lista de SignupAttribution.HowFoundOptions. */
export const HOW_FOUND_OPTIONS = [
  { value: 'instagram', label: 'Instagram' },
  { value: 'facebook', label: 'Facebook' },
  { value: 'google', label: 'Google' },
  { value: 'indicacao', label: 'Indicação de outro lojista' },
  { value: 'whatsapp', label: 'WhatsApp' },
  { value: 'youtube-tiktok', label: 'YouTube ou TikTok' },
  { value: 'outro', label: 'Outro' },
] as const

export interface SignupOrigin {
  utmSource?: string
  utmMedium?: string
  utmCampaign?: string
  /** Só o domínio de origem (ex.: instagram.com). */
  site?: string
  at: number
}

const OWN_HOSTS = ['wadelivery.com.br', 'localhost', '127.0.0.1']

function clean(value: string | null | undefined, max = 60): string | undefined {
  const text = String(value ?? '').trim().slice(0, max)
  return text || undefined
}

/** Domínio externo de um referrer ("https://www.instagram.com/x" → "instagram.com"); do próprio site → undefined. */
export function externalHost(referrer: string | null | undefined, ownHost?: string): string | undefined {
  if (!referrer) return undefined
  try {
    const host = new URL(referrer).hostname.toLowerCase().replace(/^www\./, '')
    if (!host) return undefined
    if (ownHost && host === ownHost.toLowerCase().replace(/^www\./, '')) return undefined
    if (OWN_HOSTS.some((own) => host === own || host.endsWith(`.${own}`))) return undefined
    return host.slice(0, 100)
  } catch {
    return undefined
  }
}

export function readSignupOrigin(now = Date.now()): SignupOrigin | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as SignupOrigin
    if (!parsed || typeof parsed.at !== 'number' || now - parsed.at > TTL_MS) return null
    return parsed
  } catch {
    return null
  }
}

/**
 * Registra a origem desta visita. Vale a primeira origem dentro de 30 dias (quem chegou por um anúncio e
 * voltou digitando o endereço continua contando para o anúncio). Visita sem UTM e sem site externo não grava.
 */
export function captureSignupOrigin(): void {
  if (typeof window === 'undefined') return
  try {
    if (readSignupOrigin()) return
    const params = new URLSearchParams(window.location.search)
    const origin: SignupOrigin = {
      utmSource: clean(params.get('utm_source')),
      utmMedium: clean(params.get('utm_medium')),
      utmCampaign: clean(params.get('utm_campaign')),
      site: externalHost(document.referrer, window.location.hostname),
      at: Date.now(),
    }
    if (!origin.utmSource && !origin.utmMedium && !origin.utmCampaign && !origin.site) return
    localStorage.setItem(STORAGE_KEY, JSON.stringify(origin))
  } catch {
    /* navegador sem armazenamento: segue sem origem */
  }
}

// ── "Indique e ganhe": link /?indicacao={slug} de um lojista ──

const REFERRAL_KEY = 'wa-signup-ref'

/** Slug no formato aceito pelas lojas (minúsculas, números e hífen); o servidor confere de novo. */
export function normalizeReferral(value: string | null | undefined): string | undefined {
  const slug = String(value ?? '').trim().toLowerCase()
  return /^[a-z0-9](?:[a-z0-9-]{0,58}[a-z0-9])?$/.test(slug) ? slug : undefined
}

export function readReferral(now = Date.now()): string | undefined {
  try {
    const raw = localStorage.getItem(REFERRAL_KEY)
    if (!raw) return undefined
    const parsed = JSON.parse(raw) as { slug?: string; at?: number }
    if (typeof parsed?.at !== 'number' || now - parsed.at > TTL_MS) return undefined
    return normalizeReferral(parsed.slug)
  } catch {
    return undefined
  }
}

/** Guarda a indicação do link (vale a última, por 30 dias). Separada da origem de marketing. */
export function captureReferral(): string | undefined {
  if (typeof window === 'undefined') return undefined
  try {
    const slug = normalizeReferral(new URLSearchParams(window.location.search).get('indicacao'))
    if (slug) localStorage.setItem(REFERRAL_KEY, JSON.stringify({ slug, at: Date.now() }))
    return slug ?? readReferral()
  } catch {
    return undefined
  }
}

/** Campos do cadastro (CriarLojaRequest.Origem*, IndicadoPor). */
export function appendSignupOrigin(formData: FormData, howFound?: string): void {
  const referral = readReferral()
  if (referral) formData.append('IndicadoPor', referral)
  const origin = readSignupOrigin()
  if (origin?.utmSource) formData.append('OrigemUtmSource', origin.utmSource)
  if (origin?.utmMedium) formData.append('OrigemUtmMedium', origin.utmMedium)
  if (origin?.utmCampaign) formData.append('OrigemUtmCampaign', origin.utmCampaign)
  if (origin?.site) formData.append('OrigemSite', origin.site)
  if (howFound) formData.append('ComoConheceu', howFound)
}
