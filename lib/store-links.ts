// Links das lojas no painel da plataforma (trocam "localhost" pelo host da página na rede local).
import { browserApiBase } from './api-base'
import type { PlatformStore } from './admin-api'

export function pageLink(url?: string | null): string | null {
  if (!url) return null
  return browserApiBase(url, typeof window !== 'undefined' ? window.location.hostname : null)
}

/** Endereço do painel administrativo da loja (/{slug}/admin); sem AdminUrl, deriva do cardápio. */
export function storePanelUrl(store: Pick<PlatformStore, 'adminUrl' | 'frontUrl'>): string | null {
  if (store.adminUrl) return pageLink(store.adminUrl)
  if (store.frontUrl) return pageLink(`${String(store.frontUrl).replace(/\/+$/, '')}/admin`)
  return null
}
