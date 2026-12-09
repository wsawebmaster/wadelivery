'use client'

import { useCallback, useEffect, useState } from 'react'
import { useTheme } from '@/lib/theme-context'
import { navLinks } from '@/lib/landing'
import { ChristmasBanner } from '@/components/seasonal/ChristmasBanner'
import { ChristmasHat } from '@/components/seasonal/ChristmasHat'

interface NavbarProps {
  onOpenLead: () => void
  /** Natal: faixa da oferta e gorro na marca. */
  christmas?: boolean
}

export function Navbar({ onOpenLead, christmas = false }: NavbarProps) {
  const [scrolled, setScrolled] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const { theme, toggleTheme } = useTheme()
  // Natal: faixa da oferta no topo do cabeçalho (some ao rolar; fechada, o hero volta ao normal).
  const [bannerOpen, setBannerOpen] = useState(christmas)
  const closeBanner = useCallback(() => setBannerOpen(false), [])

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
    <header className={`nav ${scrolled ? 'scrolled' : ''} ${bannerOpen ? 'has-xmas-banner' : ''}`}>
      {bannerOpen && <ChristmasBanner collapsed={scrolled} onClose={closeBanner} />}
      <div className="container nav-inner">
        <a href="#inicio" className="brand" aria-label="WaDelivery — início">
          <span className="brand-mark" aria-hidden="true">
            &#x1F6D2;
            {christmas && <ChristmasHat /> /* Natal */}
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
