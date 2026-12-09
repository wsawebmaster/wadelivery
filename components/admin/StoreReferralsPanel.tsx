'use client'

import Link from 'next/link'
import { useCallback, useEffect, useState } from 'react'
import { fetchPlatformReferrals, rewardPlatformReferral, type PlatformReferrals, type ReferralStatus } from '@/lib/admin-api'
import { useConfirmDialog } from './ConfirmDialog'

export const REFERRAL_STATUS: Record<ReferralStatus, { label: string; pill: string }> = {
  'em-teste': { label: 'Em teste', pill: 'wa-pill' },
  'aguardando-pagamento': { label: 'Aguardando 1º pagamento', pill: 'wa-pill is-setup' },
  'credito-pendente': { label: 'Pagou · crédito pendente', pill: 'wa-pill is-setup' },
  'credito-aplicado': { label: 'Crédito aplicado', pill: 'wa-pill is-active' },
  perdida: { label: 'Não seguiu', pill: 'wa-pill is-error' },
}

const day = (value: string | null | undefined) => (value ? new Date(value).toLocaleDateString('pt-BR') : '—')

/**
 * "Indique e ganhe" na página da loja (painel Dev): quem indicou esta loja e as lojas que ela indicou.
 * O crédito (1 mês grátis em quem indicou) é aplicado aqui, à mão, quando a indicada paga a 1ª mensalidade.
 */
export default function StoreReferralsPanel({ storeId, onRewarded }: { storeId: string; onRewarded: () => void }) {
  const { ask, dialog } = useConfirmDialog()
  const [data, setData] = useState<PlatformReferrals | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<string | null>(null)

  const load = useCallback(() => {
    fetchPlatformReferrals(storeId)
      .then((d) => { setData(d); setError(null) })
      .catch(() => setError('Indicações indisponíveis neste ambiente.'))
  }, [storeId])

  useEffect(() => { load() }, [load])

  async function reward(referredId: string, name: string) {
    if (!data || busy) return
    const ok = await ask({
      title: `Aplicar 1 mês grátis por indicar "${name}"?`,
      message: 'Lança um pagamento de R$ 0 de 1 mês nesta loja: o próximo vencimento avança 1 mês e, com a cobrança automática ligada, a fatura em aberto no Asaas é quitada. Para desfazer, estorne o lançamento na Cobrança.',
      confirmLabel: 'Aplicar crédito',
    })
    if (ok === null) return
    setBusy(referredId)
    setError(null)
    try {
      setData(await rewardPlatformReferral(storeId, referredId))
      onRewarded()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível aplicar o crédito.')
    } finally {
      setBusy(null)
    }
  }

  if (!data) {
    return <p className="wa-form-section text-sm text-[var(--text-muted)]">{error ?? 'Carregando…'}</p>
  }

  return (
    <div className="wa-form-section">
      {error && <p className="wa-alert is-error">{error}</p>}
      <p className="mb-3 text-sm">
        {data.referredById ? (
          <>
            Indicada por{' '}
            <Link href={`/admin/lojas/${data.referredById}`} className="font-semibold hover:underline">{data.referredByName ?? 'loja excluída'}</Link>
            {data.suspect && <> · <span className="wa-pill is-error" title="Mesmo documento, WhatsApp ou e-mail da loja que indicou">possível autoindicação</span></>}
          </>
        ) : (
          <span className="text-[var(--text-muted)]">Não veio por indicação.</span>
        )}
      </p>
      {data.referrals.length === 0 ? (
        <p className="text-sm text-[var(--text-muted)]">Ainda não indicou nenhuma loja.</p>
      ) : (
        <>
          {data.canRewardError && data.referrals.some((r) => r.status === 'credito-pendente') && (
            <p className="mb-3 text-xs text-[var(--text-muted)]" role="note">{data.canRewardError}</p>
          )}
          <ul className="space-y-2">
            {data.referrals.map((r) => {
              const status = REFERRAL_STATUS[r.status] ?? { label: r.status, pill: 'wa-pill' }
              return (
                <li key={r.id} className="wa-row">
                  <span className="min-w-0">
                    <Link href={`/admin/lojas/${r.id}`} className="font-semibold hover:underline">{r.name}</Link>
                    <span className="block text-xs text-[var(--text-muted)]">
                      cadastro {day(r.createdAt)}{r.rewardedAt ? ` · crédito em ${day(r.rewardedAt)}` : ''}
                      {r.suspect && <> · <span className="wa-text-warn">possível autoindicação</span></>}
                    </span>
                  </span>
                  <span className="flex shrink-0 items-center gap-2">
                    <span className={status.pill}>{status.label}</span>
                    {r.status === 'credito-pendente' && (
                      <button
                        type="button"
                        className="wa-btn wa-btn-primary"
                        disabled={Boolean(data.canRewardError) || busy !== null}
                        title={data.canRewardError ?? undefined}
                        onClick={() => void reward(r.id, r.name)}
                      >
                        {busy === r.id ? 'Aplicando…' : 'Aplicar 1 mês grátis'}
                      </button>
                    )}
                  </span>
                </li>
              )
            })}
          </ul>
        </>
      )}
      {dialog}
    </div>
  )
}
