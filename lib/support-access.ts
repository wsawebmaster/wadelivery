// Acesso de suporte: abre o painel da loja (/{slug}/admin) já logado como administrador, sem digitar login.
import { createSupportAccess, type PlatformStore } from './admin-api'
import { storePanelUrl } from './store-links'

/** A Fabin (loja 1) é produção real: o botão pede confirmação extra. */
export function isFabinStore(store: Pick<PlatformStore, 'storeId'>): boolean {
  return store.storeId === 1
}

/** Há painel para abrir? (precisa de loja vinculada e endereço do painel). */
export function canOpenSupportAccess(store: Pick<PlatformStore, 'storeId' | 'adminUrl' | 'frontUrl'>): boolean {
  return typeof store.storeId === 'number' && store.storeId > 0 && !!storePanelUrl(store)
}

/**
 * Endereço do painel para o acesso de suporte. O painel só troca o código em "modo loja"
 * (`?tenant={slug}`): o /{slug}/admin daqui já passa a loja ao painel, mas um painel publicado à
 * parte (Fabin em produção: delivery-admin-fabin.vercel.app) abre sem ela e ignoraria o código.
 * Sem `tenant` e fora do /{slug}/admin, acrescenta `?tenant={slug}`.
 */
export function supportPanelBase(panelUrl: string, slug?: string | null): string {
  const base = panelUrl.replace(/#.*$/, '')
  const value = (slug || '').trim().toLowerCase()
  if (!value) return base
  try {
    const url = new URL(base)
    if (url.searchParams.has('tenant')) return base
    const path = url.pathname.replace(/\/+$/, '').toLowerCase()
    if (path === `/${value}/admin`) return base
    url.searchParams.set('tenant', value)
    return url.toString()
  } catch {
    return base
  }
}

/**
 * Pede o código e abre o painel numa nova aba com `#suporte=CODE` (fragmento: não vai ao servidor).
 * A aba é aberta antes da chamada para o navegador não bloquear como pop-up.
 */
export async function openStorePanelAsSupport(store: PlatformStore): Promise<void> {
  const base = storePanelUrl(store)
  if (!base) throw new Error('Esta loja não tem endereço de painel cadastrado.')
  const win = window.open('about:blank', '_blank')
  if (win) win.opener = null
  try {
    const access = await createSupportAccess(store.id)
    const url = `${supportPanelBase(base, access.slug)}#suporte=${encodeURIComponent(access.code)}`
    if (win) win.location.href = url
    else window.location.assign(url)
  } catch (err) {
    win?.close()
    throw err
  }
}
