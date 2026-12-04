'use client'

import { useCallback, useState } from 'react'
import type { PlatformStore } from '@/lib/admin-api'
import { isFabinStore, openStorePanelAsSupport } from '@/lib/support-access'
import { useConfirmDialog } from './ConfirmDialog'

/**
 * "Entrar no painel (suporte)": abre /{slug}/admin como administrador da loja, sem login.
 * A Fabin (produção real) pede confirmação antes. Erros ficam em `error`.
 */
export function useSupportAccess() {
  const { ask, dialog } = useConfirmDialog()
  const [busyId, setBusyId] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const open = useCallback(
    async (store: PlatformStore) => {
      if (busyId) return
      setError(null)
      if (isFabinStore(store)) {
        const answer = await ask({
          title: 'Entrar na loja Fabin?',
          message: (
            <p>
              A Fabin é a loja em produção. Você vai entrar como administrador dela (sessão de 2 horas) e qualquer alteração vale
              para os clientes reais. O acesso fica registrado no histórico.
            </p>
          ),
          confirmLabel: 'Entrar no painel',
        })
        if (answer === null) return
      }
      setBusyId(store.id)
      try {
        await openStorePanelAsSupport(store)
      } catch (err) {
        setError(err instanceof Error ? err.message : 'Não foi possível abrir o painel da loja.')
      } finally {
        setBusyId(null)
      }
    },
    [ask, busyId],
  )

  return { open, busyId, error, clearError: () => setError(null), dialog }
}
