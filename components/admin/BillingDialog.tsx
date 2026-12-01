'use client'

import { useEffect, useRef, useState } from 'react'
import {
  logReminder,
  registerPlatformPayment,
  reversePlatformPayment,
  setPlatformPlan,
  setPlatformStoreBlocked,
  updatePlatformBilling,
  type PaymentMethod,
  type PlatformStore,
} from '@/lib/admin-api'
import {
  BILLING_CYCLES,
  PAYMENT_METHODS,
  competenceLabel,
  cycleAmount,
  cycleLabel,
  cycleMonths,
  methodLabel,
  monthKeyLabel,
  previewNextDue,
  priceFor,
} from '@/lib/billing'
import { reminderMessage, whatsappUrl } from '@/lib/billing-reminder'
import { isMoneyStep, moneyStepField, moneyStepMessage } from '@/lib/money-step'
import { AFTER_TRIAL_PLAN, STORE_PLANS, findPlan, isTrialPlan, planLimitLabel, planPriceLabel } from '@/lib/plans'
import { useConfirmDialog } from './ConfirmDialog'
import AutoBillingSection from './AutoBillingSection'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** 99.9 → "99,90" (campo de valor em pt-BR). */
// Valores em dinheiro: múltiplos de R$ 0,50 (valores antigos aparecem ajustados ao editar).
const moneyInput = (value: unknown) => moneyStepField(Number(value) || 0)
const DAY_MS = 86_400_000

/** Datas de cobrança são dias (UTC), iguais ao cálculo do catalog-api. */
export function formatBillingDay(value?: string | null) {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return '—'
  return date.toLocaleDateString('pt-BR', { timeZone: 'UTC' })
}

function toDayInput(value?: string | null) {
  if (!value) return ''
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? '' : date.toISOString().slice(0, 10)
}

/** "2026-12-05" → meio-dia UTC, para não virar o dia anterior em nenhum fuso. */
function fromDayInput(value: string) {
  return value ? `${value}T12:00:00Z` : null
}

function todayInput() {
  const now = new Date()
  const local = new Date(now.getTime() - now.getTimezoneOffset() * 60_000)
  return local.toISOString().slice(0, 10)
}

export function utcDay(value: string | Date) {
  const d = new Date(value)
  return Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate())
}

/** Dias até a data (negativo = já passou), em dias UTC. */
export function daysUntil(value?: string | null, now = new Date()): number | null {
  if (!value) return null
  const t = new Date(value)
  if (Number.isNaN(t.getTime())) return null
  return Math.round((utcDay(t) - utcDay(now)) / DAY_MS)
}

export type BillingTone = 'ok' | 'warn' | 'error' | 'muted'

/** Resumo da cobrança para o card da loja. */
export function billingSummary(store: PlatformStore): { label: string; tone: BillingTone } {
  if (store.abandonedAt && !store.active) return { label: 'Desativada por abandono', tone: 'error' }
  if (store.billingBlocked) return { label: 'Bloqueada por atraso', tone: 'error' }
  if (!store.active) return { label: 'Bloqueada manualmente', tone: 'error' }
  if (store.courtesy) {
    if (!store.courtesyUntil) return { label: 'Cortesia', tone: 'muted' }
    const left = daysUntil(store.courtesyUntil) ?? 0
    return { label: left > 0 ? `Teste grátis · ${left} dia(s)` : 'Teste grátis terminando', tone: left <= 7 ? 'warn' : 'muted' }
  }
  if (!store.monthlyFee || Number(store.monthlyFee) <= 0) return { label: 'Sem mensalidade', tone: 'muted' }
  if (!store.nextDueAt) return { label: 'Sem vencimento definido', tone: 'warn' }
  const diff = daysUntil(store.nextDueAt) ?? 0
  if (diff < 0) return { label: `Vencida há ${-diff} dia(s)`, tone: 'error' }
  if (diff === 0) return { label: 'Vence hoje', tone: 'warn' }
  if (diff <= 5) return { label: `Vence em ${diff} dia(s)`, tone: 'warn' }
  return { label: `Em dia · vence ${formatBillingDay(store.nextDueAt)}`, tone: 'ok' }
}

export function billingPillClass(tone: BillingTone) {
  if (tone === 'ok') return 'wa-pill is-active'
  if (tone === 'warn') return 'wa-pill is-setup'
  if (tone === 'error') return 'wa-pill is-error'
  return 'wa-pill'
}

/** Botão "Lembrar pelo WhatsApp": abre o wa.me com a mensagem e registra no histórico. */
export function ReminderButton({
  store,
  className = 'wa-btn wa-btn-ghost',
  label = 'Lembrar pelo WhatsApp',
  onSent,
}: {
  store: PlatformStore
  className?: string
  label?: string
  /** Chamado ao abrir o WhatsApp (a fila marca "lembrado hoje"). */
  onSent?: () => void
}) {
  const url = whatsappUrl(store.phone, reminderMessage(store))
  return (
    <a
      href={url ?? undefined}
      target="_blank"
      rel="noreferrer"
      aria-disabled={!url}
      title={url ? 'Abre o WhatsApp com a mensagem pronta' : 'Loja sem telefone cadastrado'}
      className={`${className} ${url ? '' : 'pointer-events-none opacity-50'}`}
      onClick={() => {
        if (!url) return
        void logReminder(store.id, billingSummary(store).label).catch(() => {})
        onSent?.()
      }}
    >
      {label}
    </a>
  )
}

interface PanelProps {
  store: PlatformStore
  onChanged: (store: PlatformStore) => void
  /** Mostra o botão de bloqueio (a página da loja tem a própria zona de risco). */
  showBlock?: boolean
}

/** Conteúdo da cobrança: plano, reajuste, pagamento, lembrete e histórico (diálogo e página da loja). */
export function BillingPanel({ store, onChanged, showBlock = true }: PanelProps) {
  const { ask, dialog } = useConfirmDialog()
  const [current, setCurrent] = useState(store)
  const [busy, setBusy] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  const [fee, setFee] = useState(moneyInput(store.monthlyFee))
  const [cycle, setCycle] = useState(cycleMonths(store))
  const [dueDay, setDueDay] = useState(store.dueDay ? String(store.dueDay) : '')
  const [discount, setDiscount] = useState(String(store.discountPercent ?? 0))
  const [courtesy, setCourtesy] = useState(Boolean(store.courtesy))
  const [courtesyUntil, setCourtesyUntil] = useState(toDayInput(store.courtesyUntil))
  const [nextDue, setNextDue] = useState(toDayInput(store.nextDueAt))
  const [notes, setNotes] = useState(String(store.paymentNotes ?? ''))

  const [newFee, setNewFee] = useState('')
  const [newFeeFrom, setNewFeeFrom] = useState('')

  const [payDate, setPayDate] = useState(todayInput())
  const [payMonths, setPayMonths] = useState(cycleMonths(store))
  const [payMethod, setPayMethod] = useState<PaymentMethod>('pix')
  const [payAmount, setPayAmount] = useState(moneyInput(cycleAmount(store)))
  const [amountTouched, setAmountTouched] = useState(false)
  const [payNote, setPayNote] = useState('')

  // "1.234,56" e "99,90" (pt-BR) ou "99.9" (valor vindo da API).
  const parseMoney = (value: string) => {
    const text = String(value).trim()
    return Number(text.includes(',') ? text.replace(/\./g, '').replace(',', '.') : text)
  }
  const feeNumber = parseMoney(fee)
  const discountNumber = Number(String(discount).replace(',', '.'))
  const planPrice = priceFor(Number.isFinite(feeNumber) ? feeNumber : 0, cycle, Number.isFinite(discountNumber) ? discountNumber : 0)

  // Valor sugerido acompanha os meses pagos até o usuário digitar outro valor.
  useEffect(() => {
    if (!amountTouched) {
      setPayAmount(moneyInput(priceFor(Number(current.monthlyFee || 0), payMonths, Number(current.discountPercent || 0))))
    }
  }, [payMonths, current.monthlyFee, current.discountPercent, amountTouched])

  function applyResult(updated: PlatformStore, text: string) {
    setCurrent(updated)
    setNextDue(toDayInput(updated.nextDueAt))
    setCourtesy(Boolean(updated.courtesy))
    setCourtesyUntil(toDayInput(updated.courtesyUntil))
    setFee(moneyInput(updated.monthlyFee))
    setCycle(cycleMonths(updated))
    setDueDay(updated.dueDay ? String(updated.dueDay) : '')
    setDiscount(String(updated.discountPercent ?? 0))
    setMessage(text)
    onChanged(updated)
  }

  async function run(key: string, task: () => Promise<void>) {
    if (busy) return
    setBusy(key)
    setError(null)
    setMessage(null)
    try {
      await task()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'A operação não foi concluída.')
    } finally {
      setBusy(null)
    }
  }

  const saveSettings = () =>
    run('save', async () => {
      if (!Number.isFinite(feeNumber) || feeNumber < 0) throw new Error('Informe uma mensalidade válida.')
      if (!isMoneyStep(feeNumber)) throw new Error(moneyStepMessage('Mensalidade'))
      if (!Number.isFinite(discountNumber) || discountNumber < 0 || discountNumber > 90) throw new Error('Desconto deve ficar entre 0 e 90%.')
      const updated = await updatePlatformBilling(current.id, {
        monthlyFee: feeNumber,
        billingCycleMonths: cycle,
        discountPercent: discountNumber,
        ...(dueDay ? { dueDay: Number(dueDay) } : { clearDueDay: true }),
        courtesy,
        courtesyUntil: courtesy && courtesyUntil ? fromDayInput(courtesyUntil) : null,
        clearCourtesyUntil: courtesy && !courtesyUntil,
        nextDueAt: fromDayInput(nextDue),
        paymentNotes: notes.trim(),
      })
      applyResult(updated, 'Plano atualizado.')
    })

  const scheduleFee = () =>
    run('fee', async () => {
      const value = parseMoney(newFee)
      if (!Number.isFinite(value) || value < 0) throw new Error('Informe o novo valor da mensalidade.')
      if (!isMoneyStep(value)) throw new Error(moneyStepMessage('Nova mensalidade'))
      if (!newFeeFrom) throw new Error('Informe a partir de quando o novo valor vale.')
      const updated = await updatePlatformBilling(current.id, { pendingMonthlyFee: value, pendingFeeFrom: fromDayInput(newFeeFrom) })
      setNewFee('')
      setNewFeeFrom('')
      applyResult(updated, `Reajuste agendado para ${formatBillingDay(updated.pendingFeeFrom)}.`)
    })

  const cancelFee = () =>
    run('fee', async () => {
      const updated = await updatePlatformBilling(current.id, { clearPendingFee: true })
      applyResult(updated, 'Reajuste cancelado.')
    })

  const registerPayment = () =>
    run('pay', async () => {
      const amount = parseMoney(payAmount)
      if (!Number.isFinite(amount) || amount < 0) throw new Error('Informe um valor válido.')
      if (!isMoneyStep(amount)) throw new Error(moneyStepMessage('Valor do pagamento'))
      if (!payDate) throw new Error('Informe a data do pagamento.')
      const updated = await registerPlatformPayment(current.id, {
        paidAt: fromDayInput(payDate) ?? undefined,
        amount,
        months: payMonths,
        method: payMethod,
        note: payNote.trim() || undefined,
      })
      setPayNote('')
      setAmountTouched(false)
      const autoActive = Boolean(current.gatewaySubscriptionId)
      applyResult(updated, `Pagamento registrado. Próximo vencimento: ${formatBillingDay(updated.nextDueAt)}.` +
        (!autoActive ? '' : updated.autoBillingError ? ` Atenção: ${updated.autoBillingError}` : ' A fatura em aberto no Asaas foi marcada como recebida.'))
    })

  const reversePayment = (paymentId: string, label: string) =>
    run(`rev-${paymentId}`, async () => {
      const reason = await ask({
        title: 'Estornar pagamento?',
        message: <p>O pagamento de {label} fica no histórico como estornado e o vencimento volta pelos meses que ele quitava.</p>,
        confirmLabel: 'Estornar',
        danger: true,
        input: { label: 'Motivo (opcional)', placeholder: 'Ex.: lançado em dobro' },
      })
      if (reason === null) return
      const updated = await reversePlatformPayment(current.id, paymentId, reason.trim() || undefined)
      const mirrored = Boolean(current.payments?.find((p) => p.id === paymentId)?.externalId)
      applyResult(updated, `Pagamento estornado. Vencimento: ${formatBillingDay(updated.nextDueAt)}.` +
        (!mirrored ? '' : updated.autoBillingError ? ` Atenção: ${updated.autoBillingError}` : ' A fatura voltou a ficar em aberto no Asaas.'))
    })

  const toggleBlock = () =>
    run('block', async () => {
      const block = current.active
      if (block && (await ask({
        title: `Bloquear "${current.name}"?`,
        message: <p>O cardápio sai do ar e os pedidos são recusados até a loja ser desbloqueada.</p>,
        confirmLabel: 'Bloquear loja',
        danger: true,
      })) === null) return
      const updated = await setPlatformStoreBlocked(current.id, block)
      applyResult(updated, block ? 'Loja bloqueada.' : 'Loja desbloqueada.')
    })

  // Plano por volume (lib/plans.ts ↔ PlanCatalog): aplica a mensalidade do plano e limpa o pedido do lojista.
  const currentPlan = findPlan(current.plan)
  const trialRunning =
    isTrialPlan(currentPlan) && Boolean(current.courtesy) && Boolean(current.courtesyUntil) && new Date(String(current.courtesyUntil)).getTime() > Date.now()
  const requestedPlan = findPlan(current.requestedPlan)
  const [planChoice, setPlanChoice] = useState(requestedPlan?.id ?? currentPlan?.id ?? '')
  const applyPlan = (planId = planChoice) =>
    run('plan', async () => {
      const plan = findPlan(planId)
      if (!plan) throw new Error('Escolha um plano.')
      if ((await ask({
        title: `Aplicar o plano ${plan.name}?`,
        message: (
          <p>
            {isTrialPlan(plan)
              ? `Começa um novo teste grátis: ${planLimitLabel(plan)}. Depois a loja passa para o ${AFTER_TRIAL_PLAN.name} (${currency.format(AFTER_TRIAL_PLAN.monthlyFee)}/mês), ou para o plano que o lojista escolher.`
              : <>
                  {planLimitLabel(plan)} · mensalidade de {currency.format(plan.monthlyFee)}.
                  {trialRunning
                    ? ` O teste grátis continua até ${formatBillingDay(current.courtesyUntil)} e a mensalidade começa a contar no fim dele.`
                    : current.nextDueAt
                      ? ' O próximo vencimento atual é mantido.'
                      : ' A primeira mensalidade vence hoje; registre o pagamento quando receber.'}
                </>}
            {' '}Ciclo, desconto e dia fixo continuam como estão.
          </p>
        ),
        confirmLabel: 'Aplicar plano',
      })) === null) return
      const updated = await setPlatformPlan(current.id, plan.id)
      setPlanChoice(plan.id)
      applyResult(updated, `Plano ${plan.name} aplicado.`)
    })

  const payments = Array.isArray(current.payments) ? current.payments : []
  const preview = previewNextDue(current, payDate, payMonths)
  const pendingFee = current.pendingMonthlyFee != null && current.pendingFeeFrom

  return (
    <div className="wa-form-section">
      {dialog}
      {error && <p className="wa-alert is-error">{error}</p>}
      {message && <p className="wa-alert is-ok">{message}</p>}

      {/* Cobrança automática em destaque, no topo da Cobrança. */}
      <AutoBillingSection store={current} busy={busy} run={run} onResult={applyResult} />

      <h3 className="text-sm font-semibold">Plano por volume</h3>
      {requestedPlan && (
        <p className="wa-alert">
          O lojista pediu o plano <strong>{requestedPlan.name}</strong>
          {current.requestedPlanAt ? ` em ${formatBillingDay(current.requestedPlanAt)}` : ''}.{' '}
          <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={!!busy} onClick={() => void applyPlan(requestedPlan.id)}>
            Aplicar {requestedPlan.name}
          </button>
        </p>
      )}
      <div className="grid items-end gap-x-3 sm:grid-cols-[minmax(0,1fr)_auto]">
        <label className="wa-field">
          <span className="wa-label">
            Plano atual: {currentPlan ? `${currentPlan.name} (${planLimitLabel(currentPlan).toLowerCase()})` : current.plan ? `${current.plan} (antigo, sem limite)` : 'sem plano'}
            {trialRunning ? ` · teste até ${formatBillingDay(current.courtesyUntil)}` : ''}
          </span>
          <select className="wa-input" value={planChoice} onChange={(e) => setPlanChoice(e.target.value)}>
            <option value="">Escolha um plano</option>
            {STORE_PLANS.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name} · {planLimitLabel(p)} · {planPriceLabel(p)}
                {p.monthlyFee > 0 ? '/mês' : ''}
              </option>
            ))}
          </select>
        </label>
        <div className="wa-field">
          <button
            type="button"
            className="wa-btn wa-btn-ghost"
            disabled={!!busy || !planChoice || planChoice === currentPlan?.id}
            onClick={() => void applyPlan()}
          >
            {busy === 'plan' ? 'Aplicando…' : 'Aplicar plano'}
          </button>
        </div>
      </div>

      <h3 className="text-sm font-semibold">Mensalidade e vencimento</h3>
      <div className="grid gap-x-3 sm:grid-cols-2">
        <label className="wa-field">
          <span className="wa-label">Mensalidade (R$)</span>
          <input className="wa-input" inputMode="decimal" value={fee} onChange={(e) => setFee(e.target.value)} onBlur={() => setFee(moneyStepField(fee))} />
        </label>
        <label className="wa-field">
          <span className="wa-label">Ciclo de cobrança</span>
          <select className="wa-input" value={cycle} onChange={(e) => setCycle(Number(e.target.value))}>
            {BILLING_CYCLES.map((c) => (
              <option key={c.months} value={c.months}>
                {c.label}
              </option>
            ))}
          </select>
        </label>
        <label className="wa-field">
          <span className="wa-label">Desconto no ciclo (%)</span>
          <input className="wa-input" inputMode="decimal" value={discount} onChange={(e) => setDiscount(e.target.value)} />
        </label>
        <label className="wa-field">
          <span className="wa-label">Dia fixo de vencimento</span>
          <select className="wa-input" value={dueDay} onChange={(e) => setDueDay(e.target.value)}>
            <option value="">Livre (segue o último vencimento)</option>
            {Array.from({ length: 28 }, (_, i) => i + 1).map((d) => (
              <option key={d} value={d}>
                Todo dia {d}
              </option>
            ))}
          </select>
        </label>
        <label className="wa-field">
          <span className="wa-label">Próximo vencimento</span>
          <input className="wa-input" type="date" value={nextDue} onChange={(e) => setNextDue(e.target.value)} />
        </label>
        <div className="wa-field">
          <span className="wa-label">Valor por vencimento</span>
          <p className="wa-input !border-transparent !bg-transparent !px-0 font-semibold">
            {currency.format(planPrice)}
            <span className="ml-1 text-xs font-normal text-[var(--text-muted)]">
              {cycle > 1 ? `${cycleLabel(cycle).toLowerCase()} · equivale a ${currency.format(planPrice / cycle)}/mês` : 'mensal'}
            </span>
          </p>
        </div>
        <label className="wa-field flex items-center gap-2 sm:col-span-1">
          <input type="checkbox" checked={courtesy} onChange={(e) => setCourtesy(e.target.checked)} />
          <span className="text-sm">Cortesia / teste grátis</span>
        </label>
        <label className="wa-field">
          <span className="wa-label">Cortesia até (vazio = sem prazo)</span>
          <input
            className="wa-input"
            type="date"
            value={courtesyUntil}
            disabled={!courtesy}
            onChange={(e) => setCourtesyUntil(e.target.value)}
          />
        </label>
        <label className="wa-field sm:col-span-2">
          <span className="wa-label">Observações</span>
          <textarea className="wa-input" rows={2} maxLength={500} value={notes} onChange={(e) => setNotes(e.target.value)} />
        </label>
      </div>
      <div className="wa-actions">
        <button type="button" className="wa-btn wa-btn-primary" disabled={!!busy} onClick={() => void saveSettings()}>
          {busy === 'save' ? 'Salvando…' : 'Salvar plano'}
        </button>
        <ReminderButton store={current} />
        {showBlock && (
          <button
            type="button"
            className={`wa-btn wa-btn-ghost ${current.active ? 'wa-btn-danger' : ''}`}
            disabled={!!busy}
            onClick={() => void toggleBlock()}
          >
            {busy === 'block' ? 'Aguarde…' : current.active ? 'Bloquear loja' : 'Desbloquear loja'}
          </button>
        )}
      </div>

      <h3 className="text-sm font-semibold">Reajuste</h3>
      {pendingFee ? (
        <div className="wa-row !justify-start gap-3 text-sm">
          <span>
            Nova mensalidade de <strong>{currency.format(Number(current.pendingMonthlyFee))}</strong> a partir de{' '}
            <strong>{formatBillingDay(current.pendingFeeFrom)}</strong> (hoje: {currency.format(Number(current.monthlyFee || 0))}).
          </span>
          <button type="button" className="wa-btn wa-btn-ghost" disabled={!!busy} onClick={() => void cancelFee()}>
            Cancelar reajuste
          </button>
        </div>
      ) : (
        <>
          <div className="grid gap-x-3 sm:grid-cols-3">
            <label className="wa-field">
              <span className="wa-label">Nova mensalidade (R$)</span>
              <input className="wa-input" inputMode="decimal" value={newFee} onChange={(e) => setNewFee(e.target.value)} onBlur={() => setNewFee(moneyStepField(newFee))} />
            </label>
            <label className="wa-field">
              <span className="wa-label">Vale a partir de</span>
              <input className="wa-input" type="date" value={newFeeFrom} onChange={(e) => setNewFeeFrom(e.target.value)} />
            </label>
            <div className="wa-field justify-end">
              <button type="button" className="wa-btn wa-btn-ghost" disabled={!!busy} onClick={() => void scheduleFee()}>
                {busy === 'fee' ? 'Agendando…' : 'Agendar reajuste'}
              </button>
            </div>
          </div>
          <p className="wa-hint text-xs text-[var(--text-muted)]">
            O valor muda sozinho na data escolhida; até lá, as cobranças usam a mensalidade atual.
          </p>
        </>
      )}

      <h3 className="text-sm font-semibold">Registrar pagamento</h3>
      {current.gatewaySubscriptionId && (
        <p className="wa-alert text-sm">
          Esta loja paga pela fatura do Asaas: pagamentos feitos nela entram sozinhos. Registre aqui só o que foi pago
          fora do Asaas (dinheiro, acordo) — a fatura em aberto no Asaas será marcada como <strong>recebida</strong>, para não
          cobrar o lojista de novo. Para testar no sandbox, use <strong>Simular pagamento</strong> no cartão do Asaas acima.
        </p>
      )}
      <div className="grid gap-x-3 sm:grid-cols-2 lg:grid-cols-4">
        <label className="wa-field">
          <span className="wa-label">Data</span>
          <input className="wa-input" type="date" value={payDate} onChange={(e) => setPayDate(e.target.value)} />
        </label>
        <label className="wa-field">
          <span className="wa-label">Meses pagos</span>
          <select className="wa-input" value={payMonths} onChange={(e) => setPayMonths(Number(e.target.value))}>
            {[1, 2, 3, 6, 12].map((m) => (
              <option key={m} value={m}>
                {m === 1 ? '1 mês' : `${m} meses`}
              </option>
            ))}
          </select>
        </label>
        <label className="wa-field">
          <span className="wa-label">Valor (R$)</span>
          <input
            className="wa-input"
            inputMode="decimal"
            value={payAmount}
            onChange={(e) => {
              setAmountTouched(true)
              setPayAmount(e.target.value)
            }}
            onBlur={() => setPayAmount(moneyStepField(payAmount))}
          />
        </label>
        <label className="wa-field">
          <span className="wa-label">Forma</span>
          <select className="wa-input" value={payMethod} onChange={(e) => setPayMethod(e.target.value as PaymentMethod)}>
            {PAYMENT_METHODS.map((m) => (
              <option key={m.value} value={m.value}>
                {m.label}
              </option>
            ))}
          </select>
        </label>
        <label className="wa-field sm:col-span-2 lg:col-span-4">
          <span className="wa-label">Observação</span>
          <input
            className="wa-input"
            placeholder="Comprovante, combinado, permuta…"
            maxLength={200}
            value={payNote}
            onChange={(e) => setPayNote(e.target.value)}
          />
        </label>
      </div>
      {preview && (
        <p className="wa-hint text-xs text-[var(--text-muted)]">
          Quita a partir de <strong>{monthKeyLabel(preview.start)}</strong>
          {payMonths > 1 ? ` (${payMonths} meses)` : ''} · próximo vencimento{' '}
          <strong>{formatBillingDay(`${preview.next}T12:00:00Z`)}</strong>. Desbloqueia a loja se ela foi bloqueada por atraso.
        </p>
      )}
      <button type="button" className="wa-btn wa-btn-primary" disabled={!!busy} onClick={() => void registerPayment()}>
        {busy === 'pay' ? 'Registrando…' : 'Registrar pagamento'}
      </button>

      <h3 className="text-sm font-semibold">Pagamentos</h3>
      {payments.length === 0 ? (
        <p className="text-xs text-[var(--text-muted)]">Nenhum pagamento registrado.</p>
      ) : (
        <ul className="wa-payments text-sm">
          {payments.map((p, i) => {
            const reversed = Boolean(p.reversedAt)
            const label = `${currency.format(Number(p.amount || 0))} de ${formatBillingDay(p.paidAt)}`
            return (
              <li key={p.id ?? `${p.paidAt}-${i}`} className={`wa-payment ${reversed ? 'is-reversed' : ''}`}>
                <span className="wa-payment-date">{formatBillingDay(p.paidAt)}</span>
                <span className="wa-payment-amount">{currency.format(Number(p.amount || 0))}</span>
                <span className="wa-payment-info">
                  {[competenceLabel(p), methodLabel(p.method), p.source === 'asaas' ? null : p.note].filter(Boolean).join(' · ') || '—'}
                  {p.source === 'asaas' && <span className="wa-pill ml-1" title="Pago pela fatura do Asaas (lançado automaticamente)">Asaas</span>}
                  {p.source !== 'asaas' && p.externalId && <span className="wa-pill ml-1" title="Registrado aqui; a fatura do Asaas foi marcada como recebida">Fatura Asaas quitada</span>}
                  {reversed && (
                    <em className="block text-xs">
                      Estornado em {formatBillingDay(p.reversedAt)}
                      {p.reversalReason ? ` · ${p.reversalReason}` : ''}
                    </em>
                  )}
                </span>
                {/* Pagamento do Asaas: o estorno é feito no Asaas e chega pelo webhook (estornar aqui não devolve o dinheiro). */}
                {!reversed && p.id && p.source !== 'asaas' && (
                  <button
                    type="button"
                    className="wa-btn wa-btn-ghost wa-btn-sm"
                    disabled={!!busy}
                    onClick={() => void reversePayment(p.id!, label)}
                  >
                    {busy === `rev-${p.id}` ? 'Estornando…' : 'Estornar'}
                  </button>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}

interface Props {
  store: PlatformStore
  onClose: () => void
  onChanged: (store: PlatformStore) => void
}

export default function BillingDialog({ store, onClose, onChanged }: Props) {
  const closeRef = useRef<HTMLButtonElement>(null)
  const [current, setCurrent] = useState(store)

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    closeRef.current?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose()
    }
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      previous?.focus()
    }
  }, [onClose])

  const summary = billingSummary(current)

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-3 sm:p-6"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose()
      }}
    >
      <section
        role="dialog"
        aria-modal="true"
        aria-labelledby="billing-title"
        className="wa-card wa-dialog max-h-[92vh] w-full max-w-2xl overflow-y-auto shadow-2xl"
      >
        <header className="flex items-start justify-between gap-4">
          <div>
            <h2 id="billing-title" className="text-lg font-semibold">
              Cobrança · {current.name}
            </h2>
            <p className="mt-1 flex flex-wrap items-center gap-2 text-xs text-[var(--text-muted)]">
              <span className={billingPillClass(summary.tone)}>{summary.label}</span>
              {current.lastPaymentAt && <span>Último pagamento: {formatBillingDay(current.lastPaymentAt)}</span>}
            </p>
          </div>
          <button ref={closeRef} type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>
            Fechar
          </button>
        </header>
        <BillingPanel
          store={store}
          onChanged={(updated) => {
            setCurrent(updated)
            onChanged(updated)
          }}
        />
      </section>
    </div>
  )
}
