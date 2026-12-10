// Links das lojas no painel da plataforma.
// - Rede local: troca "localhost" pelo host da página (celular abrindo pelo IP do computador).
// - Painel aberto localmente (localhost ou IP de rede privada): links de produção
//   (wadelivery.com.br/{slug}, domínios próprios como o da Fabin na Vercel) passam a abrir
//   o cardápio e o painel servidos por este mesmo Next.js local (/{slug} e /{slug}/admin).
import { browserApiBase } from './api-base'
import type { PlatformStore } from './admin-api'

/** A Fabin (loja 1) é servida em /fabin; os endereços de produção dela não têm o slug no caminho. */
const STORE_ID_SLUGS: Record<number, string> = { 1: 'fabin' }

const LOOPBACK = new Set(['localhost', '127.0.0.1', '[::1]', '::1'])

/** Host de desenvolvimento: loopback, *.local ou IPv4 de rede privada. */
export function isLocalHostname(hostname?: string | null): boolean {
  const host = (hostname || '').trim().toLowerCase()
  if (!host) return false
  if (LOOPBACK.has(host) || host.endsWith('.local') || host.endsWith('.localhost')) return true
  const m = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/.exec(host)
  if (!m) return false
  const [a, b] = [Number(m[1]), Number(m[2])]
  return a === 10 || a === 127 || (a === 192 && b === 168) || (a === 172 && b >= 16 && b <= 31)
}

type PageLocation = { hostname: string; origin: string }

function currentPage(): PageLocation | null {
  if (typeof window === 'undefined') return null
  return { hostname: window.location.hostname, origin: window.location.origin }
}

/**
 * Regra pura: com a página local e o endereço apontando para fora, devolve o mesmo caminho na
 * origem local. Sem caminho (domínio próprio da loja), usa `/{slug}` + `suffix` quando o slug é
 * conhecido; sem slug, mantém o endereço original.
 */
export function localizeStoreUrl(
  url: string,
  page: PageLocation | null,
  options: { slug?: string | null; suffix?: '' | '/admin' } = {},
): string {
  const base = browserApiBase(url, page?.hostname ?? null)
  if (!page || !isLocalHostname(page.hostname)) return base
  let parsed: URL
  try {
    parsed = new URL(base)
  } catch {
    return base
  }
  if (isLocalHostname(parsed.hostname)) return base
  const origin = page.origin.replace(/\/+$/, '')
  const path = parsed.pathname.replace(/\/+$/, '')
  if (path) return `${origin}${path}${parsed.search}${parsed.hash}`
  if (options.slug) return `${origin}/${options.slug}${options.suffix ?? ''}`
  return base
}

export function pageLink(url?: string | null): string | null {
  if (!url) return null
  return localizeStoreUrl(url, currentPage())
}

type StoreLinkFields = Pick<PlatformStore, 'adminUrl' | 'frontUrl'> & { storeId?: number | null }

function knownSlug(store: StoreLinkFields): string | null {
  return typeof store.storeId === 'number' ? STORE_ID_SLUGS[store.storeId] ?? null : null
}

/** Endereço do cardápio da loja (/{slug}). */
export function storeMenuUrl(store: StoreLinkFields): string | null {
  if (!store.frontUrl) return null
  return localizeStoreUrl(store.frontUrl, currentPage(), { slug: knownSlug(store), suffix: '' })
}

/** Endereço do painel administrativo da loja (/{slug}/admin); sem AdminUrl, deriva do cardápio. */
export function storePanelUrl(store: StoreLinkFields): string | null {
  const page = currentPage()
  const options = { slug: knownSlug(store), suffix: '/admin' as const }
  if (store.adminUrl) return localizeStoreUrl(store.adminUrl, page, options)
  if (store.frontUrl) {
    // Localiza o cardápio antes de acrescentar /admin: num domínio sem caminho, "/admin" sozinho
    // abriria o painel da plataforma, não o da loja.
    const menu = localizeStoreUrl(store.frontUrl, page, { slug: options.slug, suffix: '' })
    return `${menu.replace(/\/+$/, '')}/admin`
  }
  return null
}
