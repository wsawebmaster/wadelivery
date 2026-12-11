// Cálculos da cobrança recorrente no painel da plataforma (mesmas regras do catalog-api: BillingLedger).
import type { PaymentMethod, PlatformPayment, PlatformStore } from './admin-api'

export const BILLING_CYCLES = [
  { months: 1, label: 'Mensal' },
  { months: 3, label: 'Trimestral' },
  { months: 6, label: 'Semestral' },
  { months: 12, label: 'Anual' },
] as const

export const PAYMENT_METHODS: { value: PaymentMethod; label: string }[] = [
  { value: 'pix', label: 'Pix' },
  { value: 'dinheiro', label: 'Dinheiro' },
  { value: 'cartao', label: 'Cartão' },
  { value: 'transferencia', label: 'Transferência' },
  { value: 'boleto', label: 'Boleto' },
  { value: 'outro', label: 'Outro' },
]

export function cycleMonths(store: Pick<PlatformStore, 'billingCycleMonths'>): number {
  const m = Number(store.billingCycleMonths)
  return [1, 3, 6, 12].includes(m) ? m : 1
}

export function cycleLabel(months: number): string {
  return BILLING_CYCLES.find((c) => c.months === months)?.label ?? `${months} meses`
}

export function methodLabel(method?: string | null): string {
  return PAYMENT_METHODS.find((m) => m.value === method)?.label ?? ''
}

/** Valor de N meses com o desconto da loja (igual ao BillingLedger.PriceFor). */
export function priceFor(monthlyFee: number, months: number, discountPercent = 0): number {
  const discount = Math.min(Math.max(Number(discountPercent) || 0, 0), 90)
  const value = (Number(monthlyFee) || 0) * Math.max(1, months) * (1 - discount / 100)
  return Math.round(value * 100) / 100
}

/** Valor cobrado a cada vencimento (ciclo com desconto). */
export function cycleAmount(store: PlatformStore): number {
  return priceFor(Number(store.monthlyFee || 0), cycleMonths(store), Number(store.discountPercent || 0))
}

/** Receita mensal equivalente (ciclo anual com desconto vira 1/12 do valor anual). */
export function monthlyEquivalent(store: PlatformStore): number {
  return Math.round((cycleAmount(store) / cycleMonths(store)) * 100) / 100
}

/**
 * Loja que gera cobrança: com mensalidade e fora da cortesia. Bloqueada por atraso continua
 * devendo; desativada à mão/excluída e abandonada ficam de fora.
 */
export function isPaying(store: PlatformStore): boolean {
  if (store.abandonedAt || store.courtesy || Number(store.monthlyFee) <= 0) return false
  return store.status !== 'inactive' || Boolean(store.billingBlocked)
}

const MONTHS_PT = ['jan', 'fev', 'mar', 'abr', 'mai', 'jun', 'jul', 'ago', 'set', 'out', 'nov', 'dez']

/** "2026-11" → "nov/26". */
export function monthKeyLabel(key?: string | null): string {
  const m = /^(\d{4})-(\d{2})$/.exec(String(key || ''))
  if (!m) return ''
  return `${MONTHS_PT[Number(m[2]) - 1]}/${m[1].slice(2)}`
}

export function addMonthsToKey(key: string, months: number): string {
  const [y, m] = key.split('-').map(Number)
  const d = new Date(Date.UTC(y, m - 1 + months, 1))
  return `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}`
}

/** Competência coberta: "nov/26" ou "nov/26 a jan/27 (3 meses)". */
export function competenceLabel(payment: PlatformPayment): string {
  const months = Math.max(1, Number(payment.months) || 1)
  const start = payment.referenceMonth
  if (!start) return months > 1 ? `${months} meses` : ''
  if (months === 1) return monthKeyLabel(start)
  return `${monthKeyLabel(start)} a ${monthKeyLabel(addMonthsToKey(start, months - 1))} (${months} meses)`
}

export function monthKeyOf(value: string | Date): string {
  const d = new Date(value)
  return `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}`
}

export function activePayments(store: PlatformStore): PlatformPayment[] {
  return (Array.isArray(store.payments) ? store.payments : []).filter((p) => !p.reversedAt)
}

/** Data (yyyy-mm-dd) do vencimento depois de pagar N meses — prévia do painel (regra do servidor). */
export function previewNextDue(store: PlatformStore, paidAtDay: string, months: number): { start: string; next: string } | null {
  if (!paidAtDay) return null
  const paidAt = new Date(`${paidAtDay}T12:00:00Z`)
  const due = store.nextDueAt ? new Date(store.nextDueAt) : null
  const start = due && due.getTime() > paidAt.getTime() - 15 * 86_400_000 ? due : paidAt
  // Mês mais curto (31 → 28/30), como o AddMonths do .NET.
  const lastDay = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + months + 1, 0)).getUTCDate()
  const day = store.dueDay && store.dueDay >= 1 && store.dueDay <= 28 ? store.dueDay : Math.min(start.getUTCDate(), lastDay)
  const next = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + months, day, 12))
  return { start: monthKeyOf(start), next: next.toISOString().slice(0, 10) }
}

/**
 * Texto que o Excel/Sheets leria como fórmula (nome de loja "=HYPERLINK(…)", digitado pelo
 * lojista) ganha um apóstrofo na frente.
 */
export function neutralizeCsvFormula(text: string): string {
  // Telefone ("+55 11 91234-5678") e número com sinal ("-10,50") não executam nada: ficam como estão.
  if (/^[+-][\d\s().,-]*$/.test(text)) return text
  if (/^[=+\-@\t\r]/.test(text)) return `'${text}`
  return text
}

/** CSV com ";" (Excel pt-BR) e BOM para acentos. */
export function toCsv(rows: (string | number | null | undefined)[][]): string {
  const cell = (v: string | number | null | undefined) => {
    const text = typeof v === 'number' ? String(v).replace('.', ',') : neutralizeCsvFormula(String(v ?? ''))
    return /[";\n\r]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text
  }
  return '﻿' + rows.map((r) => r.map(cell).join(';')).join('\r\n')
}

export function downloadCsv(filename: string, rows: (string | number | null | undefined)[][]) {
  const blob = new Blob([toCsv(rows)], { type: 'text/csv;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
