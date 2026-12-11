'use client'

import { useCallback, useEffect, useState } from 'react'
import { useTheme } from '@/lib/theme-context'
import { navLinks } from '@/lib/landing'
import type { SeasonalTheme } from '@/lib/seasonal'
import { SeasonalBanner } from '@/components/seasonal/SeasonalBanner'
import { SeasonalLogoDecor } from '@/components/seasonal/SeasonalLogoDecor'

interface NavbarProps {
  onOpenLead: () => void
  /** Tema sazonal: faixa no topo e enfeite na marca. */
  seasonal?: SeasonalTheme | null
}

export function Navbar({ onOpenLead, seasonal = null }: NavbarProps) {
  const [scrolled, setScrolled] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const { theme, toggleTheme } = useTheme()
  // Tema sazonal: faixa no topo do cabeçalho (some ao rolar; fechada, o hero volta ao normal).
  // Guarda qual tema teve a faixa fechada: se o tema mudar com a página aberta (virada da data), a nova faixa aparece.
  const [closedTheme, setClosedTheme] = useState<SeasonalTheme | null>(null)
  const bannerOpen = seasonal !== null && closedTheme !== seasonal
  const closeBanner = useCallback(() => setClosedTheme(seasonal), [seasonal])

  useEffect(() => {
    function onScroll() {
      setScrolled(window.scrollY > 10)
    }
    window.addEventListener('scroll', onScroll, { passive: true })
    onScroll()
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  function closeMenu() {
    setMenuOpen(false)
  }

  return (
    <header className={`nav ${scrolled ? 'scrolled' : ''} ${bannerOpen ? 'has-season-banner' : ''}`}>
      {bannerOpen && seasonal && <SeasonalBanner key={seasonal} theme={seasonal} collapsed={scrolled} onClose={closeBanner} />}
      <div className="container nav-inner">
        <a href="#inicio" className="brand" aria-label="WaDelivery — início">
          <span className="brand-mark" aria-hidden="true">
            <img className="brand-mark-img" src="/brand/wadelivery-icone-app.svg" alt="" width={38} height={38} />
            <SeasonalLogoDecor theme={seasonal} />
          </span>
          <span className="brand-name">
            Wa<strong>Delivery</strong>
          </span>
        </a>

        <nav
          className={`nav-links ${menuOpen ? 'open' : ''}`}
          id="navLinks"
          aria-label="Navegação principal"
        >
          {navLinks.map((link) => (
            <a key={link.href} href={link.href} onClick={closeMenu}>{link.label}</a>
          ))}
        </nav>

        <div className="nav-actions">
          <button
            type="button"
            className="theme-toggle"
            onClick={toggleTheme}
            aria-label={theme === 'dark' ? 'Mudar para tema claro' : 'Mudar para tema escuro'}
          >
            {theme === 'dark' ? '\u2600' : '\u263E'}
          </button>

          <button
            type="button"
            className="nav-cta btn btn-primary btn-sm"
            onClick={onOpenLead}
          >
            Criar meu cardápio grátis
          </button>
        </div>

        <button
          type="button"
          className={`nav-toggle ${menuOpen ? 'open' : ''}`}
          onClick={() => setMenuOpen(!menuOpen)}
          aria-label={menuOpen ? 'Fechar menu' : 'Abrir menu'}
          aria-expanded={menuOpen}
          aria-controls="navLinks"
        >
          <span /><span /><span />
        </button>
      </div>
    </header>
  )
}
