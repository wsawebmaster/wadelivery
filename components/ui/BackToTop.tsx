'use client'

import { useEffect, useRef, useState } from 'react'

/** A partir de quantos pixels rolados o botão aparece. */
const SHOW_AFTER = 480
/** Circunferência do anel de progresso (r = 30 no viewBox 64×64, concêntrico ao botão). */
const RING = 2 * Math.PI * 30

/**
 * Botão "Voltar ao topo" fixo no canto inferior esquerdo (o direito é do WhatsApp).
 * Aparece depois de rolar; o anel em volta acompanha a leitura da página, como a barra do topo.
 * Fora da tela fica `inert` (sem foco pelo Tab nem leitor de tela). Estilo em `.back-to-top` (globals.css).
 */
export function BackToTop() {
  const [visible, setVisible] = useState(false)
  const ringRef = useRef<SVGCircleElement>(null)

  useEffect(() => {
    let frame = 0
    const update = () => {
      frame = 0
      const y = window.scrollY
      const max = document.documentElement.scrollHeight - window.innerHeight
      const progress = max > 0 ? Math.min(1, y / max) : 0
      if (ringRef.current) ringRef.current.style.strokeDashoffset = String(RING * (1 - progress))
      setVisible(y > SHOW_AFTER)
    }
    const onScroll = () => {
      if (!frame) frame = requestAnimationFrame(update)
    }
    update()
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('resize', onScroll)
    return () => {
      cancelAnimationFrame(frame)
      window.removeEventListener('scroll', onScroll)
      window.removeEventListener('resize', onScroll)
    }
  }, [])

  const goTop = () => {
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    window.scrollTo({ top: 0, behavior: reduce ? 'auto' : 'smooth' })
    // Leva o foco ao início para quem navega pelo teclado não ficar "perdido" no fim da página.
    const start = document.getElementById('inicio')
    if (start) {
      if (!start.hasAttribute('tabindex')) start.setAttribute('tabindex', '-1')
      start.focus({ preventScroll: true })
    }
  }

  return (
    <button
      type="button"
      className={`back-to-top${visible ? ' is-visible' : ''}`}
      onClick={goTop}
      aria-label="Voltar ao topo"
      title="Voltar ao topo"
      inert={!visible}
    >
      <svg className="back-to-top-ring" viewBox="0 0 64 64" aria-hidden="true" focusable="false">
        <defs>
          <linearGradient id="backToTopGrad" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0" stopColor="#7cc4ff" />
            <stop offset="1" stopColor="#ffb020" />
          </linearGradient>
        </defs>
        <circle className="back-to-top-track" cx="32" cy="32" r="30" transform="rotate(-90 32 32)" />
        <circle
          ref={ringRef}
          className="back-to-top-progress"
          cx="32"
          cy="32"
          r="30"
          transform="rotate(-90 32 32)"
          stroke="url(#backToTopGrad)"
          strokeDasharray={RING}
          strokeDashoffset={RING}
        />
      </svg>
      <svg className="back-to-top-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
        <path d="M12 19V5M5 12l7-7 7 7" />
      </svg>
    </button>
  )
}
