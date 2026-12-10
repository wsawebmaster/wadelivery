/** Período da contagem de pedidos na lista de lojas do painel Dev (dias de São Paulo, inclusive). */

export type OrderPeriodPreset = 'today' | 'yesterday' | '7' | '30' | '60' | '90' | 'custom'

export interface OrderPeriod {
  preset: OrderPeriodPreset
  /** yyyy-MM-dd (só usados em "custom"). */
  from?: string
  to?: string
}

export const ORDER_PERIOD_OPTIONS: { value: OrderPeriodPreset; label: string; short: string }[] = [
  { value: 'today', label: 'Hoje', short: 'hoje' },
  { value: 'yesterday', label: 'Ontem', short: 'ontem' },
  { value: '7', label: 'Últimos 7 dias', short: '7 dias' },
  { value: '30', label: 'Últimos 30 dias', short: '30 dias' },
  { value: '60', label: 'Últimos 60 dias', short: '60 dias' },
  { value: '90', label: 'Últimos 90 dias', short: '90 dias' },
  { value: 'custom', label: 'Intervalo de datas', short: 'período' },
]

export const DEFAULT_ORDER_PERIOD: OrderPeriod = { preset: '30' }

const DATE_RE = /^\d{4}-\d{2}-\d{2}$/

/** Data de hoje (yyyy-MM-dd) no fuso de São Paulo. */
export function todaySaoPaulo(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit' }).format(now)
}

export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T12:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

/** Datas [from, to] do período, ou null em "custom" incompleto/invertido. "Últimos N dias" inclui hoje. */
export function resolveOrderPeriod(period: OrderPeriod, now: Date = new Date()): { from: string; to: string } | null {
  const today = todaySaoPaulo(now)
  switch (period.preset) {
    case 'today': return { from: today, to: today }
    case 'yesterday': { const y = addDays(today, -1); return { from: y, to: y } }
    case 'custom': {
      const { from, to } = period
      if (!from || !to || !DATE_RE.test(from) || !DATE_RE.test(to) || from > to || from > today) return null
      return { from, to: to > today ? today : to }
    }
    default: {
      const days = Number(period.preset)
      return { from: addDays(today, -(days - 1)), to: today }
    }
  }
}

export function formatDay(date: string): string {
  const [y, m, d] = date.split('-')
  return `${d}/${m}/${y}`
}

/** Rótulo curto para a coluna: "Pedidos · 7 dias", "Pedidos · 01/12–09/12/2026". */
export function orderPeriodLabel(period: OrderPeriod, range: { from: string; to: string } | null): string {
  if (period.preset !== 'custom') return ORDER_PERIOD_OPTIONS.find((o) => o.value === period.preset)?.short ?? ''
  if (!range) return 'período'
  if (range.from === range.to) return formatDay(range.from)
  const [fy] = range.from.split('-')
  const [ty] = range.to.split('-')
  return fy === ty ? `${formatDay(range.from).slice(0, 5)}–${formatDay(range.to)}` : `${formatDay(range.from)}–${formatDay(range.to)}`
}

/** Lê o período salvo (localStorage); qualquer coisa estranha volta ao padrão. */
export function parseStoredOrderPeriod(raw: string | null): OrderPeriod {
  try {
    const value = raw ? (JSON.parse(raw) as Partial<OrderPeriod>) : null
    if (!value || !ORDER_PERIOD_OPTIONS.some((o) => o.value === value.preset)) return DEFAULT_ORDER_PERIOD
    if (value.preset === 'custom') {
      return { preset: 'custom', from: typeof value.from === 'string' ? value.from : undefined, to: typeof value.to === 'string' ? value.to : undefined }
    }
    return { preset: value.preset as OrderPeriodPreset }
  } catch {
    return DEFAULT_ORDER_PERIOD
  }
}
