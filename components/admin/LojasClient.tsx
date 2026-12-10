'use client'

import Link from 'next/link'
import { pageLink, storePanelUrl } from '@/lib/store-links'
import { useRouter } from 'next/navigation'
import { useCallback, useEffect, useMemo, useRef, useState, type MouseEvent } from 'react'
import AdminShell from './AdminShell'
import {
  fetchPlatformOrderCounts,
  fetchPlatformOverview,
  fetchPlatformStores,
  fetchPlatformStoresStamp,
  getApiBaseUrl,
  logReminder,
  type PlatformStore,
  type PlatformStoreActivity,
} from '@/lib/admin-api'
import { reminderMessage, whatsappUrl } from '@/lib/billing-reminder'
import { STORE_SEGMENTS, normalizeSegment, segmentColor, segmentLabel } from '@/lib/segments'
import { STORE_PLANS, findPlan } from '@/lib/plans'
import StoreToolsDialog from './StoreToolsDialog'
import BillingOverview from './BillingOverview'
import BillingDefaultsPanel from './BillingDefaultsPanel'
import BillingDialog, { billingPillClass, billingSummary, daysUntil, formatBillingDay } from './BillingDialog'
import SegmentDialog from './SegmentDialog'
import CreateStoreDialog from './CreateStoreDialog'
import { autoBillingLabel } from './AutoBillingSection'
import AppearanceDialog from './AppearanceDialog'
import { StoreAccessDialog } from './StoreAccessPanel'
import { useSupportAccess } from './useSupportAccess'
import { canOpenSupportAccess } from '@/lib/support-access'
import {
  ORDER_PERIOD_OPTIONS,
  orderPeriodLabel,
  parseStoredOrderPeriod,
  resolveOrderPeriod,
  todaySaoPaulo,
  DEFAULT_ORDER_PERIOD,
  type OrderPeriod,
  type OrderPeriodPreset,
} from '@/lib/order-period'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
const number = new Intl.NumberFormat('pt-BR')
const HIDDEN_KEY = 'wa-admin-hidden-stores'
const PAGE_SIZE_KEY = 'wa-admin-stores-page-size'
const ORDER_PERIOD_KEY = 'wa-admin-stores-order-period'
const sinceFormat = new Intl.DateTimeFormat('pt-BR', { timeZone: 'America/Sao_Paulo', day: '2-digit', month: '2-digit', year: 'numeric' })

/**
 * "Cliente desde": a data informada pelo Dev (yyyy-MM-dd, ex.: a Fabin, cliente antes da plataforma) ou a do
 * cadastro na plataforma, + há quanto tempo (dias, meses ou anos).
 */
export function clientSinceTime(s: Pick<PlatformStore, 'clientSince' | 'createdAt'>): number {
  if (s.clientSince && /^\d{4}-\d{2}-\d{2}$/.test(s.clientSince)) return new Date(`${s.clientSince}T12:00:00-03:00`).getTime()
  return s.createdAt ? new Date(s.createdAt).getTime() : 0
}

function clientSince(s: Pick<PlatformStore, 'clientSince' | 'createdAt'>): { date: string; ago: string } | null {
  const time = clientSinceTime(s)
  if (!time) return null
  const d = new Date(time)
  if (Number.isNaN(d.getTime())) return null
  const days = Math.max(0, Math.floor((Date.now() - d.getTime()) / 86_400_000))
  const ago = days === 0 ? 'hoje'
    : days < 31 ? `há ${days} dia${days === 1 ? '' : 's'}`
    : days < 365 ? `há ${Math.floor(days / 30)} ${Math.floor(days / 30) === 1 ? 'mês' : 'meses'}`
    : `há ${Math.floor(days / 365)} ano${Math.floor(days / 365) === 1 ? '' : 's'}`
  return { date: sinceFormat.format(d), ago }
}
const DAY_MS = 86_400_000

type FilterKey = 'all' | 'overdue' | 'blocked' | 'trial' | 'abandoned' | 'noaccess' | 'upgrade' | 'repeat' | 'autobilling'

const TRIAL_DENIED_LABEL: Record<string, string> = { document: 'documento', phone: 'WhatsApp', email: 'e-mail' }

/** Cobrança automática (Asaas) que precisa de atenção: falhou ou falta CPF/CNPJ. */
function autoBillingProblem(s: PlatformStore) {
  return s.autoBillingStatus === 'failed' || s.autoBillingStatus === 'pending_document'
}

/** Repetição do Teste Grátis: forte (nasceu sem teste) ou fraca (mesmo endereço/IP, só para conferir). */
export function trialRepeatLabel(s: PlatformStore): { text: string, strong: boolean } | null {
  if (s.trialDeniedReason) return { text: `Teste repetido (${TRIAL_DENIED_LABEL[s.trialDeniedReason] ?? s.trialDeniedReason})`, strong: true }
  if (s.repeatSuspect) return { text: 'Possível repetição de teste', strong: false }
  return null
}
type SortKey = 'name' | 'billing' | 'due' | 'access' | 'orders' | 'newest'
type SortDir = 'asc' | 'desc'

/** Situações usadas nos filtros rápidos (mesmas regras do resumo de cobrança). */
export function storeFlags(s: PlatformStore) {
  const abandoned = Boolean(s.abandonedAt) && !s.active
  const due = daysUntil(s.nextDueAt)
  const trialLeft = daysUntil(s.courtesyUntil)
  return {
    abandoned,
    blocked: !s.active && !abandoned,
    overdue: s.active && !s.courtesy && Number(s.monthlyFee) > 0 && due !== null && due < 0,
    trial: s.active && s.courtesy && trialLeft !== null && trialLeft <= 7,
    noaccess: s.active && !s.lastAccessAt,
  }
}

/**
 * Loja para oferecer outro plano: o lojista pediu (Ver planos) ou, num plano pago, passou do limite
 * de pedidos do mês. No Teste Grátis o limite encerra o teste (vira Essencial), então só o pedido conta.
 */
export function wantsUpgrade(s: PlatformStore, a?: PlatformStoreActivity) {
  if (!s.active) return false
  if (s.requestedPlan) return true
  if (a?.trialEndsAt) return false
  return a?.orderLimit != null && (a.ordersThisMonth ?? 0) >= a.orderLimit
}

/** Plano para a coluna Cobrança: nome e uso ("Teste Grátis · 12/30 · até 15/12", "Essencial · 60/80"). */
function planUsageLabel(s: PlatformStore, a?: PlatformStoreActivity) {
  const plan = findPlan(s.plan)
  if (!plan) return null
  const used = a?.planOrders ?? a?.ordersThisMonth
  const until = a?.trialEndsAt ? ` · até ${formatBillingDay(a.trialEndsAt)}` : ''
  if (used == null || a?.orderLimit == null) return `${plan.name}${until}`
  return `${plan.name} · ${used}/${a.orderLimit}${until}`
}

/** Gravidade da cobrança para ordenar a coluna (maior = mais urgente). */
function billingRank(s: PlatformStore) {
  const f = storeFlags(s)
  if (f.abandoned || f.blocked) return 5
  if (f.overdue) return 4
  if (f.trial) return 3
  const due = daysUntil(s.nextDueAt)
  if (due !== null && due <= 5) return 2
  return s.courtesy ? 1 : 0
}

/** "hoje", "ontem", "há 5 dias", "há 2 meses". */
function relative(value?: string | null) {
  if (!value) return null
  const t = new Date(value).getTime()
  if (Number.isNaN(t)) return null
  const days = Math.floor((Date.now() - t) / DAY_MS)
  if (days <= 0) return 'hoje'
  if (days === 1) return 'ontem'
  if (days < 30) return `há ${days} dias`
  const months = Math.floor(days / 30)
  return months < 12 ? `há ${months} ${months === 1 ? 'mês' : 'meses'}` : `há ${Math.floor(months / 12)} ano(s)`
}

function readSet(key: string): Set<string> {
  try {
    return new Set(JSON.parse(localStorage.getItem(key) || '[]') as string[])
  } catch {
    return new Set()
  }
}

function initials(name: string) {
  const words = name.split(/[\s-]+/).filter((w) => w && !/^(de|da|do|das|dos|e)$/i.test(w))
  return (words.slice(0, 2).map((w) => w[0]).join('') || '?').toUpperCase()
}

/** Logo da loja ou iniciais na cor do segmento. */
function StoreAvatar({ store }: { store: PlatformStore }) {
  const [failed, setFailed] = useState(false)
  const url = store.logoUrl
    ? /^https?:\/\//i.test(store.logoUrl) ? store.logoUrl : `${getApiBaseUrl()}${store.logoUrl}`
    : null
  if (url && !failed) {
    return <img src={url} alt="" className="wa-avatar" loading="lazy" onError={() => setFailed(true)} />
  }
  const color = segmentColor(store.segment)
  return (
    <span className="wa-avatar is-initials" style={{ background: `linear-gradient(135deg, ${color}, ${color}99)` }} aria-hidden="true">
      {initials(store.name)}
    </span>
  )
}

/** Menu "⋯" com as ações secundárias da loja (abre para cima perto do fim da tela). */
function ActionsMenu({
  store,
  hidden,
  onBilling,
  onSegment,
  onAppearance,
  onAccess,
  onSupport,
  onTools,
  onToggleHidden,
}: {
  store: PlatformStore
  hidden: boolean
  onBilling: () => void
  onSegment: () => void
  onAppearance: () => void
  onAccess: () => void
  onSupport: () => void
  onTools: () => void
  onToggleHidden: () => void
}) {
  const [open, setOpen] = useState(false)
  const [up, setUp] = useState(false)
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const onDown = (e: globalThis.MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false)
    }
    document.addEventListener('mousedown', onDown)
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('mousedown', onDown)
      document.removeEventListener('keydown', onKey)
    }
  }, [open])

  function toggle() {
    const rect = ref.current?.getBoundingClientRect()
    setUp(!!rect && window.innerHeight - rect.bottom < 340)
    setOpen((v) => !v)
  }

  const adminUrl = storePanelUrl(store)
  const reminderUrl = whatsappUrl(store.phone, reminderMessage(store))
  const hasStoreId = typeof store.storeId === 'number' && store.storeId > 0
  const item = (label: string, action: () => void, disabled = false) => (
    <button
      type="button"
      role="menuitem"
      disabled={disabled}
      onClick={() => {
        setOpen(false)
        action()
      }}
    >
      {label}
    </button>
  )

  return (
    <div className="wa-menu" ref={ref}>
      <button
        type="button"
        className="wa-icon-btn"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label={`Mais ações de ${store.name}`}
        onClick={toggle}
      >
        ⋯
      </button>
      {open && (
        <div className={`wa-menu-list ${up ? 'is-up' : ''}`} role="menu">
          {item('Entrar no painel (suporte)', onSupport, !canOpenSupportAccess(store))}
          {item('Acesso ao painel', onAccess)}
          {item('Cobrança', onBilling)}
          {item('Segmento', onSegment)}
          {typeof store.storeId === 'number' && store.storeId > 0 && item('Exibição e card dos produtos', onAppearance)}
          <a
            role="menuitem"
            href={reminderUrl ?? undefined}
            target="_blank"
            rel="noreferrer"
            aria-disabled={!reminderUrl}
            className={reminderUrl ? '' : 'is-disabled'}
            onClick={() => {
              setOpen(false)
              if (reminderUrl) void logReminder(store.id, billingSummary(store).label).catch(() => {})
            }}
          >
            Lembrar pelo WhatsApp{reminderUrl ? '' : ' (sem telefone)'}
          </a>
          {adminUrl && <a role="menuitem" href={adminUrl} target="_blank" rel="noreferrer" onClick={() => setOpen(false)}>Painel da loja ↗</a>}
          {item('Ferramentas', onTools, !hasStoreId)}
          {item(hidden ? 'Mostrar na lista' : 'Ocultar da lista', onToggleHidden)}
        </div>
      )}
    </div>
  )
}

const COLUMNS: { key: SortKey | null; label: string; className?: string; defaultDir?: SortDir }[] = [
  { key: 'name', label: 'Loja' },
  { key: 'newest', label: 'Cliente desde', defaultDir: 'asc' },
  { key: 'billing', label: 'Cobrança', defaultDir: 'desc' },
  { key: 'due', label: 'Vencimento' },
  { key: 'access', label: 'Último acesso', defaultDir: 'desc' },
  { key: 'orders', label: 'Pedidos', className: 'is-num', defaultDir: 'desc' },
  { key: null, label: '' },
]

export default function LojasClient() {
  const router = useRouter()
  const [stores, setStores] = useState<PlatformStore[]>([])
  const [activity, setActivity] = useState<Map<string, PlatformStoreActivity>>(new Map())
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState<FilterKey>('all')
  const [segment, setSegment] = useState('all')
  const [plan, setPlan] = useState('all')
  const [sort, setSort] = useState<{ key: SortKey; dir: SortDir }>({ key: 'name', dir: 'asc' })
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(25)
  const [hidden, setHidden] = useState<Set<string>>(new Set())
  const [showHidden, setShowHidden] = useState(false)
  const [toolsStore, setToolsStore] = useState<{ id: string; name: string; storeId: number } | null>(null)
  const [billingStore, setBillingStore] = useState<PlatformStore | null>(null)
  const [segmentStore, setSegmentStore] = useState<PlatformStore | null>(null)
  const [creating, setCreating] = useState(false)
  const closeCreate = useCallback(() => setCreating(false), [])
  const [view, setView] = useState<'lojas' | 'financeiro'>('lojas')
  const closeBilling = useCallback(() => setBillingStore(null), [])
  const closeSegment = useCallback(() => setSegmentStore(null), [])
  const [appearanceStore, setAppearanceStore] = useState<PlatformStore | null>(null)
  const closeAppearance = useCallback(() => setAppearanceStore(null), [])
  const [accessStore, setAccessStore] = useState<PlatformStore | null>(null)
  const closeAccess = useCallback(() => setAccessStore(null), [])
  const support = useSupportAccess()
  // Tempo real: lojas que acabaram de chegar/mudar (destaque por alguns segundos) e estado da conexão.
  const [freshIds, setFreshIds] = useState<Set<string>>(new Set())
  const [live, setLive] = useState<{ ok: boolean; at: Date | null; notice: string | null }>({ ok: true, at: null, notice: null })
  // Pedidos por período (hoje, ontem, 7/30/60/90 dias ou intervalo); null = ainda não carregou ou backend sem a rota.
  const [period, setPeriod] = useState<OrderPeriod>(DEFAULT_ORDER_PERIOD)
  const [orderCounts, setOrderCounts] = useState<Map<string, number> | null>(null)
  const [countsError, setCountsError] = useState<string | null>(null)
  const range = useMemo(() => resolveOrderPeriod(period), [period])
  const rangeKey = range ? `${range.from}:${range.to}` : ''
  const stampRef = useRef<string | null>(null)
  const storesRef = useRef<PlatformStore[]>([])
  useEffect(() => { storesRef.current = stores }, [stores])

  useEffect(() => {
    setHidden(readSet(HIDDEN_KEY))
    try {
      setPeriod(parseStoredOrderPeriod(localStorage.getItem(ORDER_PERIOD_KEY)))
    } catch {
      // sem storage: padrão (30 dias)
    }
    if (window.location.hash === '#financeiro') setView('financeiro')
    try {
      const size = Number(localStorage.getItem(PAGE_SIZE_KEY))
      if ([25, 50, 100].includes(size)) setPageSize(size)
    } catch {
      // sem storage: só nesta sessão
    }
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      // Assinatura antes da lista: uma mudança no meio é detectada na próxima verificação.
      const stamp = await fetchPlatformStoresStamp().catch(() => null)
      setStores(await fetchPlatformStores())
      if (stamp) stampRef.current = stamp.stamp
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Falha ao carregar as lojas.')
    } finally {
      setLoading(false)
    }
    fetchPlatformOverview()
      .then((list) => setActivity(new Map(list.map((a) => [a.platformStoreId, a]))))
      .catch(() => setActivity(new Map()))
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  // Atualização em tempo real (AJAX): a cada 5 s consulta só a assinatura da lista; quando muda
  // (loja criada, alterada, excluída ou acessada), recarrega a lista sem piscar a tela e destaca
  // as linhas novas/alteradas. Pausa com a aba em segundo plano; a atividade (pedidos) a cada 60 s.
  useEffect(() => {
    let stopped = false
    let timer: ReturnType<typeof setTimeout> | null = null
    let lastActivity = Date.now()

    const tick = async () => {
      if (stopped) return
      if (document.visibilityState === 'visible') {
        try {
          const { stamp } = await fetchPlatformStoresStamp()
          if (stampRef.current === null) {
            stampRef.current = stamp
          } else if (stamp !== stampRef.current) {
            stampRef.current = stamp
            const before = new Map(storesRef.current.map((x) => [x.id, x]))
            const next = await fetchPlatformStores()
            if (stopped) return
            const added = next.filter((x) => !before.has(x.id))
            const changed = next.filter((x) => before.has(x.id) && before.get(x.id)!.updatedAt !== x.updatedAt)
            const removed = storesRef.current.length + added.length - next.length
            setStores(next)
            const ids = new Set([...added, ...changed].map((x) => x.id))
            if (ids.size) {
              setFreshIds(ids)
              setTimeout(() => setFreshIds(new Set()), 6000)
            }
            const parts = [
              added.length ? (added.length === 1 ? `Nova loja: ${added[0].name}` : `${added.length} lojas novas`) : '',
              changed.length ? `${changed.length} loja(s) atualizada(s)` : '',
              removed > 0 ? `${removed} removida(s)` : '',
            ].filter(Boolean)
            setLive({ ok: true, at: new Date(), notice: parts.join(' · ') || null })
            lastActivity = 0 // pedidos/atividade também
          } else {
            setLive((cur) => ({ ...cur, ok: true, at: new Date() }))
          }
          if (Date.now() - lastActivity > 60_000) {
            lastActivity = Date.now()
            fetchPlatformOverview()
              .then((list) => { if (!stopped) setActivity(new Map(list.map((a) => [a.platformStoreId, a]))) })
              .catch(() => undefined)
          }
        } catch {
          setLive((cur) => ({ ...cur, ok: false }))
        }
      }
      if (!stopped) timer = setTimeout(tick, 5000)
    }

    const onVisible = () => {
      if (document.visibilityState === 'visible' && timer) {
        clearTimeout(timer)
        void tick()
      }
    }
    document.addEventListener('visibilitychange', onVisible)
    timer = setTimeout(tick, 1500)
    return () => {
      stopped = true
      if (timer) clearTimeout(timer)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [])

  // Pedidos do período: ao trocar o período e a cada 60 s com a aba visível (mesmo ritmo da atividade).
  useEffect(() => {
    if (!rangeKey) {
      setOrderCounts(null)
      return
    }
    const [from, to] = rangeKey.split(':')
    let stopped = false
    const loadCounts = () => {
      fetchPlatformOrderCounts(from, to)
        .then((res) => {
          if (stopped) return
          setOrderCounts(new Map(res.items.map((i) => [i.platformStoreId, i.orders])))
          setCountsError(res.available ? null : 'Contagem de pedidos indisponível (sem banco de pedidos).')
        })
        .catch((err) => {
          if (stopped) return
          setOrderCounts(null)
          setCountsError(err instanceof Error ? err.message : 'Falha ao contar os pedidos do período.')
        })
    }
    setOrderCounts(null)
    loadCounts()
    const timer = setInterval(() => {
      if (document.visibilityState === 'visible') loadCounts()
    }, 60_000)
    return () => {
      stopped = true
      clearInterval(timer)
    }
  }, [rangeKey])

  function changePeriod(next: OrderPeriod) {
    setPeriod(next)
    try {
      localStorage.setItem(ORDER_PERIOD_KEY, JSON.stringify(next))
    } catch {
      // só nesta sessão
    }
  }

  /** Pedidos da loja no período; sem a rota nova (backend antigo), "30 dias" usa a atividade. */
  const ordersOf = useCallback((id: string): number | null => {
    if (orderCounts) return orderCounts.get(id) ?? 0
    if (period.preset === '30' && activity.size) return activity.get(id)?.orders30d ?? 0
    return null
  }, [orderCounts, period.preset, activity])

  // Qualquer mudança de filtro volta para a primeira página.
  useEffect(() => setPage(1), [search, filter, segment, sort, showHidden, pageSize])

  const onChanged = useCallback((updated: PlatformStore) => {
    setStores((list) => list.map((s) => (s.id === updated.id ? { ...s, ...updated, stats: s.stats } : s)))
  }, [])

  function toggleHidden(id: string) {
    setHidden((current) => {
      const next = new Set(current)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      try {
        localStorage.setItem(HIDDEN_KEY, JSON.stringify([...next]))
      } catch {
        // sem storage
      }
      return next
    })
  }

  function changePageSize(size: number) {
    setPageSize(size)
    try {
      localStorage.setItem(PAGE_SIZE_KEY, String(size))
    } catch {
      // sem storage
    }
  }

  function sortBy(key: SortKey, defaultDir: SortDir = 'asc') {
    setSort((current) => (current.key === key ? { key, dir: current.dir === 'asc' ? 'desc' : 'asc' } : { key, dir: defaultDir }))
  }

  const visible = useMemo(() => stores.filter((s) => showHidden || !hidden.has(s.id)), [stores, hidden, showHidden])

  const counts = useMemo(() => {
    const c = { all: visible.length, overdue: 0, blocked: 0, trial: 0, abandoned: 0, noaccess: 0, upgrade: 0, repeat: 0, autobilling: 0 }
    for (const s of visible) {
      const f = storeFlags(s)
      if (f.overdue) c.overdue++
      if (f.blocked) c.blocked++
      if (f.trial) c.trial++
      if (f.abandoned) c.abandoned++
      if (f.noaccess) c.noaccess++
      if (wantsUpgrade(s, activity.get(s.id))) c.upgrade++
      if (trialRepeatLabel(s)) c.repeat++
      if (autoBillingProblem(s)) c.autobilling++
    }
    return c
  }, [visible, activity])

  const filtered = useMemo(() => {
    const term = search.trim().toLowerCase()
    const time = (v?: string | null) => (v ? new Date(v).getTime() : 0)
    const sign = sort.dir === 'asc' ? 1 : -1
    return visible
      .filter((s) => filter === 'all'
        || (filter === 'upgrade' ? wantsUpgrade(s, activity.get(s.id)) : filter === 'repeat' ? !!trialRepeatLabel(s) : filter === 'autobilling' ? autoBillingProblem(s) : storeFlags(s)[filter]))
      .filter((s) => plan === 'all' || (plan === 'legacy' ? !findPlan(s.plan) : findPlan(s.plan)?.id === plan))
      .filter((s) => segment === 'all' || normalizeSegment(s.segment) === segment)
      .filter((s) => {
        if (!term) return true
        return [s.name, s.city, s.state, s.plan, s.email, s.contactName, s.phone, segmentLabel(s.segment)]
          .filter(Boolean)
          .some((v) => String(v).toLowerCase().includes(term))
      })
      .sort((a, b) => {
        let diff = 0
        switch (sort.key) {
          case 'billing': diff = billingRank(a) - billingRank(b); break
          case 'due': {
            // Sem vencimento sempre no fim, em qualquer direção.
            const ad = time(a.nextDueAt), bd = time(b.nextDueAt)
            if (!ad || !bd) return (ad ? 0 : 1) - (bd ? 0 : 1)
            diff = ad - bd
            break
          }
          case 'access': diff = time(a.lastAccessAt) - time(b.lastAccessAt); break
          case 'orders': diff = (ordersOf(a.id) ?? 0) - (ordersOf(b.id) ?? 0); break
          case 'newest': diff = clientSinceTime(a) - clientSinceTime(b); break
          default: diff = a.name.localeCompare(b.name, 'pt-BR')
        }
        return diff * sign || a.name.localeCompare(b.name, 'pt-BR')
      })
  }, [visible, filter, segment, plan, search, sort, activity, ordersOf])

  const pages = Math.max(1, Math.ceil(filtered.length / pageSize))
  const current = Math.min(page, pages)
  const rows = filtered.slice((current - 1) * pageSize, current * pageSize)
  const maxOrders = Math.max(1, ...filtered.map((s) => ordersOf(s.id) ?? 0))
  const periodLabel = orderPeriodLabel(period, range)
  const periodTotal = filtered.reduce((sum, s) => sum + (ordersOf(s.id) ?? 0), 0)
  const hasCounts = filtered.some((s) => ordersOf(s.id) !== null)
  const today = todaySaoPaulo()

  const chips: [FilterKey, string, number][] = [
    ['all', 'Todas', counts.all],
    ['overdue', 'Vencidas', counts.overdue],
    ['blocked', 'Bloqueadas', counts.blocked],
    ['trial', 'Teste terminando', counts.trial],
    ['abandoned', 'Abandonadas', counts.abandoned],
    ['noaccess', 'Sem acesso do dono', counts.noaccess],
    ['upgrade', 'Upgrade', counts.upgrade],
    ['repeat', 'Repetição de teste', counts.repeat],
    ['autobilling', 'Cobrança automática com pendência', counts.autobilling],
  ]

  /** Linha clicável: abre a loja, exceto em links, botões e no menu. */
  function openRow(e: MouseEvent<HTMLTableRowElement>, id: string) {
    if ((e.target as HTMLElement).closest('a, button, .wa-menu, input, select')) return
    if (e.metaKey || e.ctrlKey) window.open(`/admin/lojas/${id}`, '_blank')
    else router.push(`/admin/lojas/${id}`)
  }

  return (
    <AdminShell
      title="Lojas"
      subtitle={loading ? 'Carregando…' : `${number.format(stores.length)} loja(s) na plataforma`}
      actions={
        <div className="wa-live-actions">
          <span
            className={`wa-live ${live.ok ? 'is-on' : 'is-off'}`}
            title={live.at ? `Atualização automática · última verificação ${live.at.toLocaleTimeString('pt-BR')}` : 'Atualização automática a cada 5 segundos'}
          >
            <span className="wa-live-dot" aria-hidden="true" />
            {live.ok ? 'Ao vivo' : 'Sem conexão'}
          </span>
          {live.notice && (
            <span className="wa-live-notice" role="status" aria-live="polite">
              {live.notice}
              <button type="button" className="wa-live-close" aria-label="Fechar aviso" onClick={() => setLive((cur) => ({ ...cur, notice: null }))}>×</button>
            </span>
          )}
          <button type="button" onClick={() => void load()} disabled={loading} className="wa-btn wa-btn-ghost">
            {loading ? 'Atualizando…' : '↻ Atualizar'}
          </button>
          <button type="button" onClick={() => setCreating(true)} className="wa-btn wa-btn-primary">
            + Criar loja
          </button>
        </div>
      }
    >
      <div className="wa-tabs" role="tablist" aria-label="Visão">
        {([['lojas', 'Lojas'], ['financeiro', 'Financeiro']] as const).map(([key, label]) => (
          <button
            key={key}
            type="button"
            role="tab"
            aria-selected={view === key}
            className={`wa-tab ${view === key ? 'is-active' : ''}`}
            onClick={() => {
              setView(key)
              history.replaceState(null, '', key === 'financeiro' ? '#financeiro' : window.location.pathname)
            }}
          >
            {label}
          </button>
        ))}
      </div>

      {view === 'financeiro' ? (
        loading && stores.length === 0 ? (
          <p className="text-sm text-[var(--text-muted)]">Carregando…</p>
        ) : (
          <div className="grid gap-4">
            <BillingDefaultsPanel />
            <BillingOverview stores={visible} onChanged={onChanged} onOpenBilling={setBillingStore} />
          </div>
        )
      ) : (
      <div className="wa-card wa-stores">
        <div className="wa-stores-toolbar">
          <div className="wa-search">
            <span aria-hidden="true">⌕</span>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Buscar por nome, cidade, contato, telefone…"
              aria-label="Buscar lojas"
            />
          </div>
          <select className="wa-input wa-select" value={segment} onChange={(e) => setSegment(e.target.value)} aria-label="Segmento">
            <option value="all">Todos os segmentos</option>
            {STORE_SEGMENTS.map((s) => (
              <option key={s.value} value={s.value}>{s.label}</option>
            ))}
          </select>
          <select className="wa-input wa-select" value={plan} onChange={(e) => setPlan(e.target.value)} aria-label="Plano">
            <option value="all">Todos os planos</option>
            {STORE_PLANS.map((p) => (
              <option key={p.id} value={p.id}>{p.name}</option>
            ))}
            <option value="legacy">Planos antigos (sem limite)</option>
          </select>
          <select
            className="wa-input wa-select wa-only-mobile"
            value={`${sort.key}:${sort.dir}`}
            onChange={(e) => {
              const [key, dir] = e.target.value.split(':') as [SortKey, SortDir]
              setSort({ key, dir })
            }}
            aria-label="Ordenar"
          >
            <option value="name:asc">Nome (A–Z)</option>
            <option value="newest:desc">Mais recentes</option>
            <option value="billing:desc">Cobrança (urgentes primeiro)</option>
            <option value="due:asc">Próximo vencimento</option>
            <option value="access:desc">Último acesso</option>
            <option value="orders:desc">Pedidos ({periodLabel})</option>
            <option value="newest:asc">Cliente desde (mais antigos)</option>
          </select>
        </div>

        <div className="wa-stores-period" role="group" aria-label="Período dos pedidos">
          <label className="wa-stores-period-field">
            <span>Pedidos</span>
            <select
              className="wa-input wa-select"
              value={period.preset}
              onChange={(e) => {
                const preset = e.target.value as OrderPeriodPreset
                if (preset === 'custom') {
                  const base = range ?? { from: today, to: today }
                  changePeriod({ preset, from: period.from ?? base.from, to: period.to ?? base.to })
                } else {
                  changePeriod({ preset })
                }
              }}
              aria-label="Período dos pedidos"
            >
              {ORDER_PERIOD_OPTIONS.map((o) => (
                <option key={o.value} value={o.value}>{o.label}</option>
              ))}
            </select>
          </label>
          {period.preset === 'custom' && (
            <>
              <label className="wa-stores-period-field">
                <span>De</span>
                <input
                  type="date"
                  className="wa-input"
                  value={period.from ?? ''}
                  max={period.to && period.to < today ? period.to : today}
                  onChange={(e) => changePeriod({ ...period, from: e.target.value })}
                />
              </label>
              <label className="wa-stores-period-field">
                <span>Até</span>
                <input
                  type="date"
                  className="wa-input"
                  value={period.to ?? ''}
                  min={period.from}
                  max={today}
                  onChange={(e) => changePeriod({ ...period, to: e.target.value })}
                />
              </label>
            </>
          )}
          <span className="wa-stores-period-total" aria-live="polite">
            {!range
              ? 'Escolha a data inicial e a final (a inicial não pode ser depois da final).'
              : hasCounts
                ? <><strong>{number.format(periodTotal)}</strong> pedido{periodTotal === 1 ? '' : 's'} ({periodLabel}) nas lojas listadas · sem cancelados</>
                : countsError ?? 'Contando pedidos…'}
          </span>
        </div>

        <div className="wa-stores-chips" role="group" aria-label="Filtros">
          {chips.map(([value, label, count]) => (
            <button
              key={value}
              type="button"
              onClick={() => setFilter(value)}
              aria-pressed={filter === value}
              className={`wa-chip ${filter === value ? 'is-active' : ''}`}
            >
              {label}
              <span className="wa-chip-count">{count}</span>
            </button>
          ))}
          {hidden.size > 0 && (
            <label className="wa-hidden-toggle">
              <input type="checkbox" checked={showHidden} onChange={(e) => setShowHidden(e.target.checked)} />
              Mostrar ocultas ({hidden.size})
            </label>
          )}
        </div>

        {error && <p className="wa-alert is-error wa-stores-msg">{error}</p>}

        {loading && stores.length === 0 ? (
          <div className="wa-stores-empty">Carregando lojas…</div>
        ) : filtered.length === 0 ? (
          <div className="wa-stores-empty">
            Nenhuma loja encontrada{search || filter !== 'all' || segment !== 'all' ? ' com esses filtros' : ''}.
          </div>
        ) : (
          <>
            <div className="wa-table-wrap">
              <table className="wa-table wa-stores-table">
                <thead>
                  <tr>
                    {COLUMNS.map((col, i) =>
                      col.key ? (
                        <th
                          key={col.label}
                          className={col.className}
                          aria-sort={sort.key === col.key ? (sort.dir === 'asc' ? 'ascending' : 'descending') : undefined}
                        >
                          <button type="button" onClick={() => sortBy(col.key as SortKey, col.defaultDir)}>
                            {col.label}
                            <span className="wa-sort" aria-hidden="true">
                              {sort.key === col.key ? (sort.dir === 'asc' ? '▲' : '▼') : '↕'}
                            </span>
                          </button>
                        </th>
                      ) : (
                        <th key={`c-${i}`} aria-label="Ações" />
                      ),
                    )}
                  </tr>
                </thead>
                <tbody>
                  {rows.map((s) => {
                    const billing = billingSummary(s)
                    const a = activity.get(s.id)
                    const orders = ordersOf(s.id)
                    const since = clientSince(s)
                    const access = relative(s.lastAccessAt)
                    const repeat = trialRepeatLabel(s)
                    return (
                      <tr key={s.id} className={[hidden.has(s.id) ? 'is-hidden' : '', freshIds.has(s.id) ? 'is-fresh' : ''].filter(Boolean).join(' ')} onClick={(e) => openRow(e, s.id)}>
                        <td data-label="Loja" className="wa-cell-store">
                          <div className="wa-cell-store-inner">
                            <StoreAvatar store={s} />
                            <span className="min-w-0">
                              <Link href={`/admin/lojas/${s.id}`} className="wa-store-name">{s.name}</Link>
                              <span className="wa-store-meta">
                                <i className="wa-dot" style={{ background: segmentColor(s.segment) }} aria-hidden="true" />
                                {s.segment ? segmentLabel(s.segment) : 'Sem segmento'}
                                {s.city ? ` · ${s.city}${s.state ? `/${s.state}` : ''}` : ''}
                              </span>
                            </span>
                          </div>
                        </td>
                        <td data-label="Cliente desde" className="wa-cell-since">
                          {since ? (
                            <>
                              <span>{since.date}</span>
                              <span className="wa-cell-sub">{since.ago}</span>
                            </>
                          ) : '—'}
                        </td>
                        <td data-label="Cobrança">
                          <span className={billingPillClass(billing.tone)}>{billing.label}</span>
                          {Number(s.monthlyFee) > 0 && <span className="wa-cell-sub">{currency.format(Number(s.monthlyFee))}/mês</span>}
                          {planUsageLabel(s, a) && (
                            <span className={`wa-cell-sub ${wantsUpgrade(s, a) ? 'wa-text-warn' : ''}`} title={s.requestedPlan ? `Pediu o plano ${findPlan(s.requestedPlan)?.name ?? s.requestedPlan}` : 'Plano · pedidos do mês/limite'}>
                              {planUsageLabel(s, a)}
                              {s.requestedPlan ? ` → ${findPlan(s.requestedPlan)?.name ?? s.requestedPlan}` : ''}
                            </span>
                          )}
                          {autoBillingLabel(s) && (
                            <span
                              className={`wa-cell-sub ${autoBillingLabel(s)!.tone === 'error' || autoBillingLabel(s)!.tone === 'warn' ? 'wa-text-warn' : ''}`}
                              title={s.autoBillingError ?? 'Cobrança automática das mensalidades pelo Asaas'}
                            >
                              {autoBillingLabel(s)!.text}
                            </span>
                          )}
                          {repeat && (
                            <span
                              className={`wa-cell-sub ${repeat.strong ? 'wa-text-warn' : ''}`}
                              title={repeat.strong
                                ? 'Estes dados já tinham usado o Teste Grátis: a loja nasceu no plano pago.'
                                : 'Mesmo endereço ou IP de outro cadastro recente. O teste foi mantido; confira se é a mesma pessoa.'}
                            >
                              {repeat.text}
                            </span>
                          )}
                        </td>
                        <td data-label="Vencimento">{formatBillingDay(s.nextDueAt)}</td>
                        <td data-label="Último acesso">
                          {access ? (
                            <span title={new Date(s.lastAccessAt as string).toLocaleString('pt-BR')}>{access}</span>
                          ) : (
                            <span className="wa-muted-strong">Nunca entrou</span>
                          )}
                        </td>
                        <td data-label={`Pedidos · ${periodLabel}`} className="is-num">
                          <span className="wa-orders" title="Pedidos no período, sem os cancelados">
                            <span className="wa-orders-bar" aria-hidden="true">
                              <i style={{ width: `${((orders ?? 0) / maxOrders) * 100}%` }} />
                            </span>
                            {orders !== null ? number.format(orders) : '—'}
                          </span>
                        </td>
                        <td className="wa-cell-actions">
                          {pageLink(s.frontUrl) ? (
                            <a
                              href={pageLink(s.frontUrl)!}
                              target="_blank"
                              rel="noreferrer"
                              className="wa-btn wa-btn-primary wa-btn-sm"
                              title="Abre o cardápio público em nova aba"
                            >
                              Cardápio ↗
                            </a>
                          ) : (
                            <span className="wa-btn wa-btn-primary wa-btn-sm pointer-events-none opacity-40" title="Loja sem endereço de cardápio">
                              Cardápio
                            </span>
                          )}
                          <ActionsMenu
                            store={s}
                            hidden={hidden.has(s.id)}
                            onBilling={() => setBillingStore(s)}
                            onSegment={() => setSegmentStore(s)}
                            onAppearance={() => setAppearanceStore(s)}
                            onAccess={() => setAccessStore(s)}
                            onSupport={() => void support.open(s)}
                            onTools={() => {
                              if (typeof s.storeId === 'number' && s.storeId > 0) setToolsStore({ id: s.id, name: s.name, storeId: s.storeId })
                            }}
                            onToggleHidden={() => toggleHidden(s.id)}
                          />
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>

            <footer className="wa-stores-footer">
              <span>
                Mostrando <strong>{(current - 1) * pageSize + 1}–{Math.min(current * pageSize, filtered.length)}</strong> de{' '}
                <strong>{number.format(filtered.length)}</strong>
              </span>
              <span className="wa-pager">
                <label>
                  Por página
                  <select value={pageSize} onChange={(e) => changePageSize(Number(e.target.value))}>
                    {[25, 50, 100].map((n) => (
                      <option key={n} value={n}>{n}</option>
                    ))}
                  </select>
                </label>
                <button type="button" className="wa-icon-btn" disabled={current <= 1} onClick={() => setPage(current - 1)} aria-label="Página anterior">‹</button>
                <span>{current} / {pages}</span>
                <button type="button" className="wa-icon-btn" disabled={current >= pages} onClick={() => setPage(current + 1)} aria-label="Próxima página">›</button>
              </span>
            </footer>
          </>
        )}
      </div>
      )}

      {toolsStore && (
        <StoreToolsDialog key={toolsStore.id} storeId={toolsStore.storeId} storeName={toolsStore.name} onClose={() => setToolsStore(null)} />
      )}
      {billingStore && <BillingDialog key={billingStore.id} store={billingStore} onClose={closeBilling} onChanged={onChanged} />}
      {creating && <CreateStoreDialog onClose={closeCreate} onCreated={() => void load()} />}
      {segmentStore && <SegmentDialog key={segmentStore.id} store={segmentStore} onClose={closeSegment} onChanged={onChanged} />}
      {appearanceStore && <AppearanceDialog key={appearanceStore.id} store={appearanceStore} onClose={closeAppearance} />}
      {accessStore && <StoreAccessDialog key={accessStore.id} store={accessStore} onClose={closeAccess} />}
      {support.dialog}
      {support.error && (
        <div className="wa-alert is-error fixed bottom-4 left-1/2 z-50 -translate-x-1/2" role="alert">
          {support.error}{' '}
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={support.clearError}>Fechar</button>
        </div>
      )}
    </AdminShell>
  )
}
