/**
 * Valores em dinheiro digitados (taxas, mensalidade, pagamentos): só múltiplos de R$ 0,50.
 * Mesma regra da API (MoneyRules no catalog-api).
 */
export const MONEY_STEP = 0.5

function toNumber(value: string | number | null | undefined): number {
  if (typeof value === 'number') return value
  return Number(String(value ?? '').trim().replace(/\./g, (m, i, s: string) => (s.includes(',') ? '' : m)).replace(',', '.'))
}

export function isMoneyStep(value: string | number | null | undefined): boolean {
  const n = toNumber(value)
  return Number.isFinite(n) && Math.abs(n * 2 - Math.round(n * 2)) < 1e-9
}

/** Múltiplo de 0,50 mais próximo (22,90 → 23; 22,70 → 22,5). */
export function roundMoneyStep(value: string | number | null | undefined): number {
  const n = toNumber(value)
  return Number.isFinite(n) ? Math.round(n / MONEY_STEP) * MONEY_STEP : n
}

/** Texto para o campo, no formato brasileiro e ajustado ao múltiplo de 0,50 ("7,50"). Vazio continua vazio. */
export function moneyStepField(value: string | number | null | undefined): string {
  if (value === null || value === undefined || String(value).trim() === '') return ''
  const n = roundMoneyStep(value)
  return Number.isFinite(n) ? n.toFixed(2).replace('.', ',') : String(value)
}

export function moneyStepMessage(field: string): string {
  return `${field}: use valores múltiplos de R$ 0,50 (ex.: 10,00 ou 10,50).`
}
