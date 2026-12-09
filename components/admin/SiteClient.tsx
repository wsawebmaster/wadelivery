'use client'

import { useEffect, useState } from 'react'
import AdminShell from './AdminShell'
import { fetchSiteSeasonal, updateSiteSeasonal, type SiteSeasonal } from '@/lib/admin-api'
import { CHRISTMAS_DEFAULT } from '@/lib/seasonal'
import { getAdminSession } from '@/lib/admin-session'

type Choice = 'on' | 'off' | 'default'

const CHOICES: { value: Choice; label: string }[] = [
  { value: 'on', label: 'Ligado' },
  { value: 'off', label: 'Desligado' },
  { value: 'default', label: 'Padrão do site' },
]

const toChoice = (christmas: boolean | null): Choice => (christmas === true ? 'on' : christmas === false ? 'off' : 'default')
const fromChoice = (choice: Choice): boolean | null => (choice === 'on' ? true : choice === 'off' ? false : null)

function when(iso: string | null) {
  if (!iso) return ''
  const d = new Date(iso)
  return Number.isNaN(d.getTime())
    ? ''
    : d.toLocaleString('pt-BR', { timeZone: 'America/Sao_Paulo', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

/**
 * A landing é estática: depois de salvar, pede ao Next para regenerá-la (rota protegida pelo token
 * do Dev) e já abre a página uma vez, para a nova versão ficar pronta antes do próximo visitante.
 */
async function refreshLanding(): Promise<boolean> {
  const token = getAdminSession()?.token
  if (!token) return false
  try {
    const res = await fetch('/api/revalidate/seasonal', { method: 'POST', headers: { Authorization: `Bearer ${token}` } })
    if (!res.ok) return false
    await fetch('/', { cache: 'no-store' }).catch(() => undefined)
    return true
  } catch {
    return false
  }
}

/** /admin/site: temas sazonais da landing (hoje, o Natal: faixa da oferta, gorro na logo e neve). */
export default function SiteClient() {
  const [data, setData] = useState<SiteSeasonal | null>(null)
  const [busy, setBusy] = useState<Choice | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const [refreshing, setRefreshing] = useState(false)

  useEffect(() => {
    fetchSiteSeasonal()
      .then(setData)
      .catch((err) => setError(err instanceof Error ? err.message : 'Não foi possível carregar a configuração do site.'))
  }, [])

  const current = data ? toChoice(data.christmas) : null
  const active = data ? (data.christmas ?? CHRISTMAS_DEFAULT) : null

  async function refreshNow() {
    setError(null)
    setMessage(null)
    setRefreshing(true)
    const ok = await refreshLanding()
    setRefreshing(false)
    if (ok) setMessage('Landing atualizada.')
    else setError('Não foi possível atualizar a landing agora.')
  }

  async function choose(choice: Choice) {
    if (!data || choice === current) return
    setError(null)
    setMessage(null)
    setBusy(choice)
    try {
      const saved = await updateSiteSeasonal({ christmas: fromChoice(choice) })
      setData(saved)
      setMessage(
        (await refreshLanding())
          ? 'Salvo. A landing já foi atualizada.'
          : 'Salvo, mas não foi possível atualizar a landing agora. Use "Atualizar a landing agora" abaixo.',
      )
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível salvar.')
    } finally {
      setBusy(null)
    }
  }

  return (
    <AdminShell title="Site" subtitle="Temas sazonais da landing (wadelivery.com.br)">
      <section className="wa-card wa-panel" aria-labelledby="site-christmas-title">
        <div className="wa-panel-head">
          <h2 className="wa-panel-title" id="site-christmas-title">🎄 Natal na landing</h2>
          {active !== null && (
            <span className={`wa-pill ${active ? 'is-active' : ''}`}>{active ? 'No ar' : 'Desligado'}</span>
          )}
        </div>
        <p className="text-sm text-[var(--text-muted)]">
          Faixa &quot;Oferta de Fim de Ano&quot; no topo, gorro de Natal no ícone da marca (cabeçalho e rodapé) e neve
          suave na primeira dobra. Não muda o cardápio das lojas nem o painel.
        </p>

        {error && <p className="wa-alert is-error">{error}</p>}
        {message && <p className="wa-alert is-ok">{message}</p>}

        <div className="flex flex-wrap gap-2" role="radiogroup" aria-label="Natal na landing">
          {CHOICES.map((c) => (
            <button
              key={c.value}
              type="button"
              role="radio"
              aria-checked={current === c.value}
              className={`wa-chip ${current === c.value ? 'is-active' : ''}`}
              disabled={!data || !data.editable || busy !== null}
              onClick={() => choose(c.value)}
            >
              {busy === c.value ? 'Salvando…' : c.label}
            </button>
          ))}
          <button
            type="button"
            className="wa-btn wa-btn-ghost"
            disabled={!data || busy !== null || refreshing}
            onClick={refreshNow}
            title="A landing é estática: gera de novo a página com a escolha atual"
          >
            {refreshing ? 'Atualizando…' : 'Atualizar a landing agora'}
          </button>
        </div>

        <p className="text-xs text-[var(--text-muted)]">
          {!data
            ? 'Carregando…'
            : !data.editable
              ? 'Sem PostgreSQL a escolha não pode ser gravada: vale o padrão do site.'
              : current === 'default'
                ? `Padrão do site: ${CHRISTMAS_DEFAULT ? 'ligado' : 'desligado'} (variável NEXT_PUBLIC_CHRISTMAS_THEME do build).`
                : `Escolhido aqui${data.updatedAt ? ` em ${when(data.updatedAt)}` : ''}. "Padrão do site" devolve a decisão à variável NEXT_PUBLIC_CHRISTMAS_THEME (hoje ${CHRISTMAS_DEFAULT ? 'ligado' : 'desligado'}).`}
        </p>
      </section>
    </AdminShell>
  )
}
