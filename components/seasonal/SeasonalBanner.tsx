'use client'

import { useEffect, useState } from 'react'
import { SEASONAL_BANNERS, type SeasonalTheme } from '@/lib/seasonal'

interface SeasonalBannerProps {
  theme: SeasonalTheme
  /** Recolhe a faixa (ao rolar a página), mantendo o cabeçalho com a altura normal. */
  collapsed?: boolean
  /** Avisa o cabeçalho quando a faixa é fechada, para o hero voltar ao espaçamento normal. */
  onClose?: () => void
}

/** Faixa fina do tema sazonal, dentro do cabeçalho fixo. Fechar vale para este navegador e este tema. */
export function SeasonalBanner({ theme, collapsed = false, onClose }: SeasonalBannerProps) {
  const banner = SEASONAL_BANNERS[theme]
  const [closed, setClosed] = useState(false)

  useEffect(() => {
    try {
      if (localStorage.getItem(banner.storageKey) === '1') {
        setClosed(true)
        onClose?.()
      }
    } catch {
      // Sem localStorage: a faixa continua aparecendo.
    }
  }, [banner.storageKey, onClose])

  if (closed) return null

  function close() {
    setClosed(true)
    onClose?.()
    try {
      localStorage.setItem(banner.storageKey, '1')
    } catch {
      // Sem localStorage: fecha só nesta visita.
    }
  }

  return (
    <div className={`season-banner is-${theme} ${collapsed ? 'is-collapsed' : ''}`} role="region" aria-label={banner.label}>
      <p className="season-banner-text">
        <span aria-hidden="true">{banner.emoji} </span>
        {banner.text}
      </p>
      <button
        type="button"
        className="season-banner-close"
        onClick={close}
        aria-label={`Fechar aviso: ${banner.label.toLowerCase()}`}
        tabIndex={collapsed ? -1 : 0}
      >
        ×
      </button>
    </div>
  )
}
