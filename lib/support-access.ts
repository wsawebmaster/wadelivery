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
    const url = `${base.replace(/#.*$/, '')}#suporte=${encodeURIComponent(access.code)}`
    if (win) win.location.href = url
    else window.location.assign(url)
  } catch (err) {
    win?.close()
    throw err
  }
}
