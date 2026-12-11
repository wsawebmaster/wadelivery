'use client'

import Link from 'next/link'
import { usePathname, useRouter } from 'next/navigation'
import { useEffect, useState, type ReactNode } from 'react'
import {
  adminDisplayName,
  clearAdminSession,
  getAdminSession,
  isDevRole,
  type AdminSession,
} from '@/lib/admin-session'
import { setUnauthorizedHandler } from '@/lib/admin-api'

// /admin/legado (painel operacional antigo) continua acessível pela URL, fora do menu.
const NAV = [
  { href: '/admin', label: 'Dashboard', icon: '📊' },
  { href: '/admin/lojas', label: 'Lojas', icon: '🏪' },
  { href: '/admin/marketing', label: 'Marketing', icon: '📣' },
  { href: '/admin/prospeccao', label: 'Prospecção', icon: '🎯' },
  { href: '/admin/comparativo', label: 'Comparativo', icon: '📋' },
  { href: '/admin/site', label: 'Site', icon: '🎄' },
]

// Menu lateral no computador: o ☰ alterna completo → só ícones → oculto (como no painel da loja).
// No celular/tablet (< 1024px) o ☰ abre a gaveta, sempre com o menu completo.
type SidebarMode = 'full' | 'icons' | 'hidden'
const SIDEBAR_MODES: SidebarMode[] = ['full', 'icons', 'hidden']
const SIDEBAR_MODE_LABELS: Record<SidebarMode, string> = { full: 'Menu completo', icons: 'Menu só com ícones', hidden: 'Menu oculto' }
const SIDEBAR_MODE_KEY = 'wa-admin-sidebar-mode'
const DESKTOP_QUERY = '(min-width: 1024px)'

function readSidebarMode(): SidebarMode {
  try {
    const saved = localStorage.getItem(SIDEBAR_MODE_KEY) as SidebarMode | null
    return saved && SIDEBAR_MODES.includes(saved) ? saved : 'full'
  } catch {
    return 'full'
  }
}

interface AdminShellProps {
  title: string
  subtitle?: string
  actions?: ReactNode
  children: ReactNode
  /** Classe extra do conteúdo (ex.: `wa-fx` liga os efeitos de entrada e hover). */
  contentClassName?: string
}

export default function AdminShell({ title, subtitle, actions, children, contentClassName }: AdminShellProps) {
  const router = useRouter()
  const pathname = usePathname()
  const [session, setSession] = useState<AdminSession | null>(null)
  const [ready, setReady] = useState(false)
  const [drawerOpen, setDrawerOpen] = useState(false)
  const [sidebarMode, setSidebarMode] = useState<SidebarMode>('full')
  const [isDesktop, setIsDesktop] = useState(false)

  useEffect(() => {
    setSidebarMode(readSidebarMode())
    const mq = window.matchMedia(DESKTOP_QUERY)
    const sync = () => {
      setIsDesktop(mq.matches)
      if (mq.matches) setDrawerOpen(false)
    }
    sync()
    mq.addEventListener('change', sync)
    return () => mq.removeEventListener('change', sync)
  }, [])

  function handleMenuButton() {
    if (!isDesktop) {
      setDrawerOpen(true)
      return
    }
    const next = SIDEBAR_MODES[(SIDEBAR_MODES.indexOf(sidebarMode) + 1) % SIDEBAR_MODES.length]
    setSidebarMode(next)
    try {
      localStorage.setItem(SIDEBAR_MODE_KEY, next)
    } catch {
      /* navegador sem armazenamento: vale só nesta página */
    }
  }

  const nextMode = SIDEBAR_MODES[(SIDEBAR_MODES.indexOf(sidebarMode) + 1) % SIDEBAR_MODES.length]
  const menuButtonLabel = isDesktop
    ? `${SIDEBAR_MODE_LABELS[sidebarMode]}. Clique para: ${SIDEBAR_MODE_LABELS[nextMode].toLowerCase()}`
    : 'Abrir menu'

  useEffect(() => {
    const current = getAdminSession()
    // /admin é o painel da plataforma: só perfil Dev. Lojistas usam /{slug}/admin.
    if (!current || !isDevRole(current.role)) {
      router.replace('/login')
      return
    }
    setSession(current)
    setReady(true)
    setUnauthorizedHandler(() => router.replace('/login'))
    return () => setUnauthorizedHandler(null)
  }, [router])

  useEffect(() => {
    setDrawerOpen(false)
  }, [pathname])

  if (!ready || !session) {
    return (
      <div className="grid min-h-screen place-items-center text-sm text-[var(--text-muted)]">
        <span className="animate-pulse">Carregando painel…</span>
      </div>
    )
  }

  function handleLogout() {
    clearAdminSession()
    router.replace('/login')
  }

  const sidebar = (
    <nav className="wa-nav" aria-label="Navegação do painel">
      <div className="wa-nav-brand">
        <span className="wa-logo" aria-hidden>
          W
        </span>
        <span className="wa-nav-brand-title">
          WaDelivery
          <span className="wa-nav-brand-sub">Painel da plataforma</span>
        </span>
      </div>

      {NAV.map((item) => {
        const active =
          item.href === '/admin' ? pathname === '/admin' : pathname.startsWith(item.href)
        return (
          <Link
            key={item.href}
            href={item.href}
            aria-current={active ? 'page' : undefined}
            className={`wa-nav-link${active ? ' is-active' : ''}`}
            data-label={item.label}
          >
            <span className="wa-nav-icon" aria-hidden>
              {item.icon}
            </span>
            <span className="wa-nav-label">{item.label}</span>
          </Link>
        )
      })}

      <div className="wa-user-card">
        <p className="wa-user-name">{adminDisplayName(session)}</p>
        <p className="wa-user-role">{session.role || 'perfil'}</p>
        <button
          type="button"
          onClick={handleLogout}
          className="wa-btn wa-btn-ghost wa-btn-block wa-btn-danger wa-logout-btn"
          data-label="Sair"
          aria-label="Sair"
        >
          <span className="wa-logout-icon" aria-hidden>⎋</span>
          <span className="wa-nav-label">Sair</span>
        </button>
      </div>
    </nav>
  )

  return (
    <div className={`wa-shell${sidebarMode !== 'full' ? ` is-sidebar-${sidebarMode}` : ''}`}>
      <aside className="wa-sidebar">{sidebar}</aside>

      {drawerOpen && (
        <div className="wa-drawer">
          <div
            className="wa-drawer-backdrop"
            onClick={() => setDrawerOpen(false)}
            aria-hidden
          />
          <aside className="wa-drawer-panel">{sidebar}</aside>
        </div>
      )}

      <main className="wa-main">
        <header className="wa-topbar">
          <button
            type="button"
            onClick={handleMenuButton}
            className="wa-menu-btn"
            aria-label={menuButtonLabel}
            title={menuButtonLabel}
          >
            ☰
          </button>
          <div className="min-w-0 flex-1">
            <h1 className="wa-topbar-title truncate">{title}</h1>
            {subtitle && <p className="wa-topbar-sub truncate">{subtitle}</p>}
          </div>
          {actions}
        </header>

        <div className={`wa-content${contentClassName ? ` ${contentClassName}` : ''}`}>{children}</div>
      </main>
    </div>
  )
}
