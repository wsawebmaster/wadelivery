'use client'

import { useEffect, useState } from 'react'
import { useTheme } from '@/lib/theme-context'
import { navLinks } from '@/lib/landing'

interface NavbarProps {
  onOpenLead: () => void
}

export function Navbar({ onOpenLead }: NavbarProps) {
  const [scrolled, setScrolled] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const { theme, toggleTheme } = useTheme()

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
    <header className={`nav ${scrolled ? 'scrolled' : ''}`}>
      <div className="container nav-inner">
        <a href="#inicio" className="brand" aria-label="WaDelivery — início">
          <span className="brand-mark" aria-hidden="true">&#x1F6D2;</span>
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
