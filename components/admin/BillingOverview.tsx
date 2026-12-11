'use client'

import { useMemo, useState, type ReactNode } from 'react'
import Link from 'next/link'
import type { PlatformStore } from '@/lib/admin-api'
import {
  activePayments,
  competenceLabel,
  cycleAmount,
  cycleLabel,
  cycleMonths,
  downloadCsv,
  isPaying,
  methodLabel,
  monthKeyLabel,
  monthKeyOf,
  monthlyEquivalent,
} from '@/lib/billing'
import { CountUp } from './motion'
import { ReminderButton, billingPillClass, billingSummary, daysUntil, formatBillingDay } from './BillingDialog'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 0 })

type Reason = 'overdue' | 'today' | 'soon' | 'trial'

interface QueueItem {
  store: PlatformStore
  reason: Reason
  days: number
  amount: number
}

const REASON_LABEL: Record<Reason, string> = {
  overdue: 'Em atraso',
  today: 'Vence hoje',
  soon: 'Vence em breve',
  trial: 'Teste grátis terminando',
}

/** Quem precisa de lembrete hoje: atrasadas, vencendo hoje/em até 3 dias e teste grátis no fim. */
function reminderQueue(stores: PlatformStore[]): QueueItem[] {
  const items: QueueItem[] = []
  for (const s of stores) {
    if (s.abandonedAt) continue
    if (s.courtesy) {
      const left = daysUntil(s.courtesyUntil)
      if (left !== null && left <= 3 && Number(s.monthlyFee) > 0) items.push({ store: s, reason: 'trial', days: left, amount: cycleAmount(s) })
      continue
    }
    if (!isPaying(s) || !s.nextDueAt) continue
    const diff = daysUntil(s.nextDueAt) ?? 0
    if (diff < 0) items.push({ store: s, reason: 'overdue', days: diff, amount: cycleAmount(s) })
    else if (diff === 0) items.push({ store: s, reason: 'today', days: 0, amount: cycleAmount(s) })
    else if (diff <= 3) items.push({ store: s, reason: 'soon', days: diff, amount: cycleAmount(s) })
  }
  const order: Record<Reason, number> = { overdue: 0, today: 1, soon: 2, trial: 3 }
  return items.sort((a, b) => order[a.reason] - order[b.reason] || a.days - b.days)
}

function remindedToday(store: PlatformStore) {
  if (!store.lastReminderAt) return false
  return new Date(store.lastReminderAt).toDateString() === new Date().toDateString()
}

function Kpi({ label, value, hint, tone = 'brand' }: { label: string; value: number; hint?: string; tone?: 'brand' | 'success' | 'accent' | 'error' }) {
  return (
    <div className={`wa-card wa-panel wa-kpi tone-${tone}`}>
      <div className="wa-kpi-top">
        <span className="wa-kpi-label">{label}</span>
      </div>
      <span className="wa-kpi-value"><CountUp value={value} format={(n) => currency.format(n)} /></span>
      {hint && <span className="wa-kpi-hint">{hint}</span>}
    </div>
  )
}

interface Props {
  stores: PlatformStore[]
  onChanged: (store: PlatformStore) => void
  onOpenBilling: (store: PlatformStore) => void
}

export default function BillingOverview({ stores, onChanged, onOpenBilling }: Props) {
  const [horizon, setHorizon] = useState(30)
  const now = new Date()
  const thisMonth = monthKeyOf(now)

  const data = useMemo(() => {
    const paying = stores.filter(isPaying)
    const mrr = paying.reduce((sum, s) => sum + monthlyEquivalent(s), 0)

    const payments = stores.flatMap((s) => activePayments(s).map((p) => ({ store: s, payment: p })))
    const receivedMonth = payments
      .filter(({ payment }) => monthKeyOf(payment.paidAt) === thisMonth)
      .reduce((sum, { payment }) => sum + Number(payment.amount || 0), 0)

    const overdue = paying.filter((s) => s.nextDueAt && (daysUntil(s.nextDueAt) ?? 0) < 0)
    const overdueAmount = overdue.reduce((sum, s) => sum + cycleAmount(s), 0)

    // A receber no mês: vencimentos deste mês ainda não pagos (inclui os já vencidos do mês).
    const dueThisMonth = paying.filter((s) => s.nextDueAt && monthKeyOf(s.nextDueAt) === thisMonth)
    const toReceiveMonth = dueThisMonth.reduce((sum, s) => sum + cycleAmount(s), 0)

    // Últimos 6 meses de recebimento.
    const months: { key: string; total: number }[] = []
    for (let i = 5; i >= 0; i--) {
      const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - i, 1))
      months.push({ key: monthKeyOf(d), total: 0 })
    }
    for (const { payment } of payments) {
      const bucket = months.find((m) => m.key === monthKeyOf(payment.paidAt))
      if (bucket) bucket.total += Number(payment.amount || 0)
    }

    const pendingFees = stores.filter((s) => s.pendingMonthlyFee != null && s.pendingFeeFrom)
    return { paying, mrr, payments, receivedMonth, overdue, overdueAmount, toReceiveMonth, months, pendingFees }
  }, [stores, thisMonth]) // eslint-disable-line react-hooks/exhaustive-deps

  const queue = useMemo(() => reminderQueue(stores), [stores])
  const upcoming = useMemo(
    () =>
      data.paying
        .filter((s) => s.nextDueAt && (daysUntil(s.nextDueAt) ?? -1) >= 0 && (daysUntil(s.nextDueAt) ?? 0) <= horizon)
        .sort((a, b) => new Date(a.nextDueAt!).getTime() - new Date(b.nextDueAt!).getTime()),
    [data.paying, horizon],
  )
  const upcomingTotal = upcoming.reduce((sum, s) => sum + cycleAmount(s), 0)
  const maxMonth = Math.max(1, ...data.months.map((m) => m.total))
  const delinquency = data.paying.length ? data.overdue.length / data.paying.length : 0

  function exportPayments() {
    const rows: (string | number | null)[][] = [
      ['Loja', 'Pago em', 'Valor', 'Competência', 'Meses', 'Forma', 'Observação', 'Estornado em', 'Motivo do estorno'],
    ]
    for (const s of stores) {
      for (const p of Array.isArray(s.payments) ? s.payments : []) {
        rows.push([
          s.name,
          formatBillingDay(p.paidAt),
          Number(p.amount || 0),
          competenceLabel(p),
          Number(p.months || 1),
          methodLabel(p.method),
          p.note ?? '',
          p.reversedAt ? formatBillingDay(p.reversedAt) : '',
          p.reversalReason ?? '',
        ])
      }
    }
    downloadCsv(`pagamentos-${thisMonth}.csv`, rows)
  }

  function exportReceivables() {
    const rows: (string | number | null)[][] = [
      ['Loja', 'Situação', 'Vencimento', 'Valor do ciclo', 'Ciclo', 'Mensalidade', 'Desconto %', 'Contato', 'Telefone', 'E-mail'],
    ]
    for (const s of stores.filter((x) => isPaying(x) || x.courtesy)) {
      rows.push([
        s.name,
        billingSummary(s).label,
        formatBillingDay(s.nextDueAt),
        cycleAmount(s),
        cycleLabel(cycleMonths(s)),
        Number(s.monthlyFee || 0),
        Number(s.discountPercent || 0),
        s.contactName ?? '',
        s.phone ?? '',
        s.email ?? '',
      ])
    }
    downloadCsv(`a-receber-${thisMonth}.csv`, rows)
  }

  return (
    <div className="wa-finance">
      <div className="wa-finance-kpis">
        <Kpi label="Receita recorrente (mês)" value={data.mrr} hint={`${data.paying.length} loja(s) pagante(s)`} />
        <Kpi
          label={`Recebido em ${monthKeyLabel(thisMonth)}`}
          value={data.receivedMonth}
          hint={`${data.payments.filter(({ payment }) => monthKeyOf(payment.paidAt) === thisMonth).length} pagamento(s)`}
          tone="success"
        />
        <Kpi label="A receber no mês" value={data.toReceiveMonth} hint="Vencimentos deste mês ainda abertos" tone="accent" />
        <Kpi
          label="Em atraso"
          value={data.overdueAmount}
          hint={`${data.overdue.length} loja(s) · inadimplência ${percent.format(delinquency)}`}
          tone={data.overdue.length ? 'error' : 'success'}
        />
      </div>

      <section className="wa-card wa-panel">
        <div className="wa-panel-head">
          <h2 className="wa-panel-title">Lembretes de hoje</h2>
          <span className="wa-panel-note">
            {queue.length ? `${queue.filter((q) => remindedToday(q.store)).length} de ${queue.length} lembrados hoje` : 'Nada para cobrar hoje'}
          </span>
        </div>
        {queue.length === 0 ? (
          <p className="text-sm text-[var(--text-muted)]">Nenhuma loja vencendo, atrasada ou com teste grátis terminando nos próximos 3 dias.</p>
        ) : (
          <ul className="wa-queue">
            {queue.map(({ store, reason, days, amount }) => {
              const done = remindedToday(store)
              const when =
                reason === 'overdue'
                  ? `há ${-days} dia(s)`
                  : reason === 'today'
                    ? formatBillingDay(store.nextDueAt)
                    : reason === 'trial'
                      ? days > 0 ? `em ${days} dia(s)` : 'hoje'
                      : `em ${days} dia(s) · ${formatBillingDay(store.nextDueAt)}`
              return (
                <li key={store.id} className={`wa-queue-item ${done ? 'is-done' : ''}`}>
                  <div className="wa-queue-main">
                    <Link href={`/admin/lojas/${store.id}`} className="font-semibold hover:underline">
                      {store.name}
                    </Link>
                    <span className="wa-queue-meta">
                      <span className={`wa-pill ${reason === 'overdue' ? 'is-error' : 'is-setup'}`}>{REASON_LABEL[reason]}</span>
                      <span>{when}</span>
                      <span>· {currency.format(amount)}</span>
                      {store.contactName && <span>· {String(store.contactName)}</span>}
                    </span>
                  </div>
                  <div className="wa-queue-actions">
                    {done && <span className="wa-pill is-active">Lembrado hoje</span>}
                    <ReminderButton
                      store={store}
                      className={`wa-btn ${done ? 'wa-btn-ghost' : 'wa-btn-primary'} wa-btn-sm`}
                      label={done ? 'Lembrar de novo' : 'WhatsApp'}
                      onSent={() => onChanged({ ...store, lastReminderAt: new Date().toISOString() })}
                    />
                    <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => onOpenBilling(store)}>
                      Registrar pagamento
                    </button>
                  </div>
                </li>
              )
            })}
          </ul>
        )}
      </section>

      <div className="wa-finance-grid">
        <section className="wa-card wa-panel">
          <div className="wa-panel-head">
            <h2 className="wa-panel-title">Próximos vencimentos</h2>
            <span className="wa-panel-note">
              <select className="wa-input wa-select" value={horizon} onChange={(e) => setHorizon(Number(e.target.value))} aria-label="Período">
                <option value={7}>7 dias</option>
                <option value={30}>30 dias</option>
                <option value={90}>90 dias</option>
              </select>
            </span>
          </div>
          {upcoming.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Nenhum vencimento nos próximos {horizon} dias.</p>
          ) : (
            <>
              <ul className="text-sm">
                {upcoming.map((s) => (
                  <li key={s.id} className="wa-row">
                    <span className="min-w-0 truncate">
                      <button type="button" className="hover:underline" onClick={() => onOpenBilling(s)}>
                        {s.name}
                      </button>
                      {cycleMonths(s) > 1 && <span className="ml-1 text-xs text-[var(--text-muted)]">{cycleLabel(cycleMonths(s))}</span>}
                    </span>
                    <span className="shrink-0 text-[var(--text-muted)]">{formatBillingDay(s.nextDueAt)}</span>
                    <span className="w-28 shrink-0 text-right font-semibold">{currency.format(cycleAmount(s))}</span>
                  </li>
                ))}
              </ul>
              <p className="mt-2 text-right text-sm">
                Total previsto: <strong>{currency.format(upcomingTotal)}</strong>
              </p>
            </>
          )}
        </section>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head">
            <h2 className="wa-panel-title">Recebido por mês</h2>
            <span className="wa-panel-note">últimos 6 meses</span>
          </div>
          <ul className="wa-bars" aria-label="Recebimentos dos últimos 6 meses">
            {data.months.map((m) => (
              <li key={m.key}>
                <span className="wa-bars-label">{monthKeyLabel(m.key)}</span>
                <span className="wa-bars-track">
                  <span className="wa-bars-fill" style={{ width: `${(m.total / maxMonth) * 100}%` }} />
                </span>
                <span className="wa-bars-value">{currency.format(m.total)}</span>
              </li>
            ))}
          </ul>
          {data.pendingFees.length > 0 && (
            <>
              <h3 className="mt-4 text-sm font-semibold">Reajustes agendados</h3>
              <ul className="text-sm">
                {data.pendingFees.map((s) => (
                  <li key={s.id} className="wa-row">
                    <span className="min-w-0 truncate">{s.name}</span>
                    <span className="shrink-0 text-[var(--text-muted)]">
                      {currency.format(Number(s.monthlyFee || 0))} → {currency.format(Number(s.pendingMonthlyFee))} em{' '}
                      {formatBillingDay(s.pendingFeeFrom)}
                    </span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </section>
      </div>

      <section className="wa-card wa-panel">
        <div className="wa-panel-head">
          <h2 className="wa-panel-title">Em atraso</h2>
          <span className="wa-panel-note">{data.overdue.length} loja(s)</span>
        </div>
        {data.overdue.length === 0 ? (
          <p className="text-sm text-[var(--text-muted)]">Nenhuma loja em atraso. 🎉</p>
        ) : (
          <ul className="text-sm">
            {[...data.overdue]
              .sort((a, b) => new Date(a.nextDueAt!).getTime() - new Date(b.nextDueAt!).getTime())
              .map((s) => {
                const summary = billingSummary(s)
                return (
                  <li key={s.id} className="wa-row">
                    <span className="min-w-0 truncate">
                      <button type="button" className="hover:underline" onClick={() => onOpenBilling(s)}>
                        {s.name}
                      </button>
                    </span>
                    <span className={billingPillClass(summary.tone)}>{summary.label}</span>
                    <span className="w-28 shrink-0 text-right font-semibold">{currency.format(cycleAmount(s))}</span>
                  </li>
                )
              })}
          </ul>
        )}
      </section>

      <div className="wa-actions">
        <button type="button" className="wa-btn wa-btn-ghost" onClick={exportReceivables}>
          Exportar contas a receber (CSV)
        </button>
        <button type="button" className="wa-btn wa-btn-ghost" onClick={exportPayments}>
          Exportar pagamentos (CSV)
        </button>
      </div>
    </div>
  )
}
