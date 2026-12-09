'use client'

import { useEffect, useState } from 'react'
import { CHRISTMAS_BANNER_TEXT } from '@/lib/seasonal'

const STORAGE_KEY = 'wa-xmas-banner-closed'

interface ChristmasBannerProps {
  /** Recolhe a faixa (ao rolar a página), mantendo o cabeçalho com a altura normal. */
  collapsed?: boolean
  /** Avisa o cabeçalho quando a faixa é fechada, para o hero voltar ao espaçamento normal. */
  onClose?: () => void
}

/** Faixa fina da oferta de fim de ano, dentro do cabeçalho fixo. Fechar vale para este navegador. */
export function ChristmasBanner({ collapsed = false, onClose }: ChristmasBannerProps) {
  const [closed, setClosed] = useState(false)

  useEffect(() => {
    try {
      if (localStorage.getItem(STORAGE_KEY) === '1') {
        setClosed(true)
        onClose?.()
      }
    } catch {
      // Sem localStorage: a faixa continua aparecendo.
    }
  }, [onClose])

  if (closed) return null

  function close() {
    setClosed(true)
    onClose?.()
    try {
      localStorage.setItem(STORAGE_KEY, '1')
    } catch {
      // Sem localStorage: fecha só nesta visita.
    }
  }

  return (
    <div className={`xmas-banner ${collapsed ? 'is-collapsed' : ''}`} role="region" aria-label="Oferta de fim de ano">
      <p className="xmas-banner-text">
        <span aria-hidden="true">🎄 </span>
        {CHRISTMAS_BANNER_TEXT}
      </p>
      <button
        type="button"
        className="xmas-banner-close"
        onClick={close}
        aria-label="Fechar aviso da oferta de fim de ano"
        tabIndex={collapsed ? -1 : 0}
      >
        ×
      </button>
    </div>
  )
}
