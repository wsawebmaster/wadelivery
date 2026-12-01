'use client'

import { useEffect, useState } from 'react'
import { fetchBillingDefaults, updateBillingDefaults, type BillingDefaults } from '@/lib/admin-api'
import { isMoneyStep, moneyStepField, moneyStepMessage } from '@/lib/money-step'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

const parseMoney = (value: string) => Number(String(value).trim().replace(/\./g, '').replace(',', '.'))

/**
 * Padrões da cobrança das lojas novas (aba Financeiro): dias de teste grátis (cortesia) e
 * mensalidade. Só valem para os próximos cadastros; cada loja continua ajustável em "Cobrança".
 */
export default function BillingDefaultsPanel() {
  const [data, setData] = useState<BillingDefaults | null>(null)
  const [trial, setTrial] = useState('')
  const [fee, setFee] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  const apply = (d: BillingDefaults) => {
    setData(d)
    setTrial(String(d.trialDays))
    setFee(moneyStepField(d.monthlyFee))
  }

  useEffect(() => {
    fetchBillingDefaults()
      .then(apply)
      .catch((err) => setError(err instanceof Error ? err.message : 'Não foi possível carregar os padrões.'))
  }, [])

  const save = async () => {
    setError(null)
    setMessage(null)
    const trialDays = Number(trial)
    const monthlyFee = parseMoney(fee)
    if (!Number.isInteger(trialDays) || trialDays < 0 || trialDays > 365) {
      setError('Teste grátis: informe de 0 a 365 dias.')
      return
    }
    if (!Number.isFinite(monthlyFee) || monthlyFee < 0) {
      setError('Informe uma mensalidade válida.')
      return
    }
    if (!isMoneyStep(monthlyFee)) {
      setError(moneyStepMessage('Mensalidade padrão'))
      return
    }
    setBusy(true)
    try {
      apply(await updateBillingDefaults({ trialDays, monthlyFee }))
      setMessage('Padrões salvos. Valem para as próximas lojas cadastradas.')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível salvar os padrões.')
    } finally {
      setBusy(false)
    }
  }

  const dirty = data !== null && (Number(trial) !== data.trialDays || parseMoney(fee) !== data.monthlyFee)

  return (
    <section className="wa-card wa-panel" aria-labelledby="billing-defaults-title">
      <div className="wa-panel-head">
        <h2 className="wa-panel-title" id="billing-defaults-title">Padrões para lojas novas</h2>
        <span className="wa-panel-note">
          {data
            ? `Hoje: ${data.trialDays} ${data.trialDays === 1 ? 'dia' : 'dias'} de teste grátis, depois ${currency.format(data.monthlyFee)}/mês`
            : 'Carregando…'}
        </span>
      </div>
      <p className="wa-alert is-warn">
        O cadastro pelo site agora nasce no Teste Grátis (15 dias ou 30 pedidos, depois Essencial de R$ 100) e não usa estes padrões.
        Eles ficam guardados para um eventual retorno do teste grátis por prazo; a troca de plano é feita na cobrança de cada loja.
      </p>
      {error && <p className="wa-alert is-error">{error}</p>}
      {message && <p className="wa-alert is-ok">{message}</p>}
      <div className="grid items-end gap-x-3 sm:grid-cols-[1fr_1fr_auto]">
        <label className="wa-field">
          <span className="wa-label">Teste grátis (dias de cortesia)</span>
          <input
            className="wa-input"
            type="number"
            min={0}
            max={365}
            step={1}
            inputMode="numeric"
            value={trial}
            disabled={!data?.editable}
            onChange={(e) => setTrial(e.target.value)}
          />
        </label>
        <label className="wa-field">
          <span className="wa-label">Mensalidade padrão (R$)</span>
          <input
            className="wa-input"
            inputMode="decimal"
            value={fee}
            disabled={!data?.editable}
            onChange={(e) => setFee(e.target.value)}
            onBlur={() => setFee(moneyStepField(fee))}
          />
        </label>
        <div className="wa-field">
          <button type="button" className="wa-btn wa-btn-primary" disabled={busy || !dirty || !data?.editable} onClick={save}>
            {busy ? 'Salvando…' : 'Salvar padrões'}
          </button>
        </div>
      </div>
      <p className="text-xs text-[var(--text-muted)]">
        {data && !data.editable
          ? 'Sem PostgreSQL os padrões vêm da configuração (Billing:TrialDays e Billing:DefaultMonthlyFee).'
          : 'Lojas já cadastradas não mudam: ajuste cada uma em "Cobrança". Ao fim do teste grátis a loja passa a ter a mensalidade pendente.'}
      </p>
    </section>
  )
}
