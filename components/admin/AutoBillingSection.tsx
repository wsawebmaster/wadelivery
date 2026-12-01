'use client'

import { useEffect, useState, type ReactNode } from 'react'
import {
  disableAutoBilling,
  enableAutoBilling,
  getAutoBillingStatus,
  simulateAutoBillingPayment,
  syncAutoBilling,
  type AutoBillingStatus,
  type PlatformStore,
} from '@/lib/admin-api'
import { findPlan } from '@/lib/plans'

const STATUS_LABEL: Record<string, { text: string, tone: 'ok' | 'warn' | 'error' | 'muted' }> = {
  active: { text: 'Assinatura ativa', tone: 'ok' },
  requested: { text: 'Aguardando criação', tone: 'warn' },
  pending_document: { text: 'Falta CPF/CNPJ', tone: 'warn' },
  failed: { text: 'Falhou', tone: 'error' },
  canceled: { text: 'Cancelada', tone: 'muted' },
  disabled: { text: 'Desligada nesta loja', tone: 'muted' },
}

const PILL: Record<string, string> = { ok: 'wa-pill is-active', warn: 'wa-pill is-setup', error: 'wa-pill is-error', muted: 'wa-pill' }

let statusCache: Promise<AutoBillingStatus | null> | null = null

/** Situação global (uma consulta por página). Erro = trata como desligada. */
function loadStatus() {
  statusCache ??= getAutoBillingStatus().catch(() => null)
  return statusCache
}

/** Texto curto para a lista (null quando não há nada a mostrar). */
export function autoBillingLabel(store: PlatformStore): { text: string, tone: string } | null {
  const s = store.autoBillingStatus
  if (!s || s === 'canceled') return null
  const info = STATUS_LABEL[s]
  return info ? { text: `Asaas: ${info.text.charAt(0).toLowerCase()}${info.text.slice(1)}`, tone: info.tone } : null
}

/**
 * Cobrança automática (Asaas) na Cobrança da loja: situação da assinatura, fatura em aberto e ações.
 * O Asaas cobra (Pix, boleto ou cartão); os pagamentos entram sozinhos no histórico abaixo.
 */
export default function AutoBillingSection({
  store,
  busy,
  run,
  onResult,
}: {
  store: PlatformStore
  busy: string | null
  run: (key: string, task: () => Promise<void>) => Promise<void>
  onResult: (updated: PlatformStore, text: string) => void
}) {
  const [status, setStatus] = useState<AutoBillingStatus | null | undefined>(undefined)
  useEffect(() => {
    let alive = true
    void loadStatus().then((s) => { if (alive) setStatus(s) })
    return () => { alive = false }
  }, [])

  if (status === undefined) return null
  const paidPlan = (findPlan(store.plan)?.monthlyFee ?? 0) > 0
  const info = store.autoBillingStatus ? STATUS_LABEL[store.autoBillingStatus] : null
  const hasSubscription = Boolean(store.gatewaySubscriptionId)

  const tone = status?.keyMissing ? 'error' : !status?.enabled ? 'muted' : info?.tone ?? (paidPlan && !store.courtesy ? 'warn' : 'muted')

  // Cartão em destaque no topo da Cobrança: situação da assinatura, fatura e ações.
  const card = (title: string, pill: ReactNode, children: ReactNode, actions?: ReactNode) => (
    <section className={`wa-autobilling is-${tone}`} aria-label="Cobrança automática">
      <div className="wa-autobilling-head">
        <span className="wa-autobilling-icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><rect x="2" y="5" width="20" height="14" rx="2" /><path d="M2 10h20" /><path d="M6 15h4" /></svg>
        </span>
        <span className="wa-autobilling-title">
          <strong>{title}</strong>
          {pill}
        </span>
        {actions && <span className="wa-autobilling-actions">{actions}</span>}
      </div>
      <div className="wa-autobilling-body">{children}</div>
    </section>
  )

  if (status?.keyMissing) {
    return card('Cobrança automática', <span className={PILL.error}>Chave vazia</span>, (
      <p className="text-sm" role="alert">
        Ligada, mas a chave do Asaas chegou vazia ao servidor. No <code>.env</code> do Docker, a chave começa com
        {' '}<code>$</code> e precisa ficar entre aspas simples: <code>PAYMENTS_ASAAS_API_KEY=&apos;$aact_…&apos;</code>
        {' '}(o mesmo vale para o token do webhook). Depois reinicie o ambiente.
      </p>
    ))
  }

  if (!status?.enabled) {
    return card('Cobrança automática', <span className={PILL.muted}>Desligada</span>, (
      <p className="text-sm text-[var(--text-muted)]">
        Desligada no servidor. Para o Asaas cobrar as mensalidades (Pix, boleto ou cartão) e dar baixa sozinho, configure
        {' '}<code>PAYMENTS_ENABLED</code>, <code>PAYMENTS_ASAAS_API_KEY</code> e <code>PAYMENTS_ASAAS_WEBHOOK_TOKEN</code>.
        Enquanto isso, registre os pagamentos mais abaixo.
      </p>
    ))
  }

  const pill = info
    ? <span className={PILL[info.tone]}>{info.text}</span>
    : <span className={PILL.muted}>{store.courtesy ? 'Aguardando fim do teste' : paidPlan ? 'Ainda não criada' : 'Fora da cobrança automática'}</span>

  const actions = (
    <>
      <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={!!busy}
        onClick={() => void run('auto-sync', async () => onResult(await syncAutoBilling(store.id), 'Sincronizado com o Asaas.'))}>
        {busy === 'auto-sync' ? 'Sincronizando…' : 'Sincronizar agora'}
      </button>
      {status.sandbox && hasSubscription && (
        <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={!!busy}
          title="Sandbox: marca a fatura em aberto como paga no Asaas e traz o pagamento, como se o lojista tivesse pago"
          onClick={() => void run('auto-sim', async () => onResult(await simulateAutoBillingPayment(store.id), 'Pagamento simulado no Asaas e conciliado.'))}>
          {busy === 'auto-sim' ? 'Simulando…' : 'Simular pagamento'}
        </button>
      )}
      {(store.autoBillingStatus === 'disabled' || (!paidPlan && !hasSubscription && store.autoBillingStatus !== 'requested')) ? (
        <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={!!busy}
          onClick={() => void run('auto-on', async () => onResult(await enableAutoBilling(store.id), 'Cobrança automática ligada para esta loja.'))}>
          {busy === 'auto-on' ? 'Ligando…' : 'Ligar nesta loja'}
        </button>
      ) : (
        <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm wa-btn-danger" disabled={!!busy}
          onClick={() => void run('auto-off', async () => onResult(await disableAutoBilling(store.id), 'Cobrança automática desligada; a assinatura no Asaas foi cancelada.'))}>
          {busy === 'auto-off' ? 'Desligando…' : 'Desligar nesta loja'}
        </button>
      )}
    </>
  )

  return card(`Cobrança automática · Asaas${status.sandbox ? ' (sandbox)' : ''}`, pill, (
    <>
      {!info && (
        <p className="text-sm text-[var(--text-muted)]">
          {store.courtesy
            ? 'A assinatura é criada quando o teste ou a cortesia terminar.'
            : paidPlan ? 'Será criada na próxima sincronização.' : 'Plano antigo: use "Ligar nesta loja" para cobrar pelo Asaas.'}
        </p>
      )}
      {store.autoBillingError && <p className="text-sm text-[var(--danger,#dc2626)]" role="alert">{store.autoBillingError}</p>}
      {store.autoBillingStatus === 'pending_document' && (
        <p className="text-sm text-[var(--text-muted)]">
          O Asaas exige CPF/CNPJ. O lojista informa no painel dele (aviso de cobrança ou aba Assinatura) ou você preenche em Dados da loja.
        </p>
      )}
      <p className="wa-autobilling-meta text-xs text-[var(--text-muted)]">
        {store.nextInvoiceUrl && (
          <a className="font-semibold text-[var(--text)] hover:underline" href={store.nextInvoiceUrl} target="_blank" rel="noopener noreferrer">Ver fatura em aberto</a>
        )}
        {store.autoBillingCheckedAt && (
          <span>Conferido com o Asaas em {new Date(store.autoBillingCheckedAt).toLocaleString('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}</span>
        )}
        <span>Mudanças de plano, mensalidade, ciclo ou desconto atualizam a assinatura; pagamentos e estornos do Asaas entram sozinhos no histórico.</span>
      </p>
    </>
  ), actions)
}
