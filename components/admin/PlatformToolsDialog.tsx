'use client'

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import {
  backupRemoteStore,
  compareRemoteStore,
  fetchRemoteBackupStores,
  type BackupCompareResult,
  type BackupRunResult,
  type RemoteBackupList,
  type RemoteBackupStore,
} from '@/lib/admin-api'
import { useConfirmDialog } from './ConfirmDialog'

interface PlatformToolsDialogProps {
  onClose: () => void
  /** Chamado depois de um backup que alterou o local (a lista de lojas recarrega). */
  onChanged: () => void
}

type RowState =
  | { kind: 'running'; label: string }
  | { kind: 'error'; message: string }
  | { kind: 'compare'; value: BackupCompareResult }
  | { kind: 'backup'; value: BackupRunResult }

const TABLE_LABELS: Record<string, string> = {
  categories: 'Categorias',
  ingredients: 'Ingredientes',
  products: 'Produtos',
  product_ingredients: 'Ingredientes dos produtos',
  store_tables: 'Mesas',
  orders: 'Pedidos',
  store_onboarding: 'Configuração inicial',
}

const money = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

function day(value: string | null | undefined) {
  if (!value) return '—'
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleDateString('pt-BR', { timeZone: 'America/Sao_Paulo' })
}

function localLabel(store: RemoteBackupStore): { text: string; tone: 'new' | 'own' | 'ok' } {
  if (store.match.ownBackend) return { text: 'Backend próprio · do remoto vem a cobrança', tone: 'own' }
  if (store.match.platformId || store.match.storeId) {
    return { text: `No local${store.match.storeId ? ` (loja ${store.match.storeId})` : ''}`, tone: 'ok' }
  }
  return { text: 'Não existe no local · será criada', tone: 'new' }
}

function CompareView({ result }: { result: BackupCompareResult }) {
  const tableDiffs = result.tables.filter((t) => t.local !== t.remote || t.onlyLocal || t.onlyRemote || t.changed)
  const sameTables = result.tables.length - tableDiffs.length
  return (
    <div className="space-y-2 text-xs">
      {!result.existsLocal && <p className="font-semibold">Loja ainda não existe no local: o backup vai criá-la.</p>}
      <p>
        <strong>Pagamentos:</strong> local {result.paymentsLocal} ({money.format(result.paymentsTotalLocal)}) × remoto{' '}
        {result.paymentsRemote} ({money.format(result.paymentsTotalRemote)})
      </p>
      {tableDiffs.length > 0 ? (
        <div className="wa-table-wrap">
          <table className="wa-table">
            <thead>
              <tr>
                <th scope="col">Dados</th>
                <th scope="col">Local</th>
                <th scope="col">Remoto</th>
                <th scope="col">Só no remoto</th>
                <th scope="col">Só no local</th>
                <th scope="col">Diferentes</th>
              </tr>
            </thead>
            <tbody>
              {tableDiffs.map((t) => (
                <tr key={t.table}>
                  <td>{TABLE_LABELS[t.table] ?? t.table}</td>
                  <td>{t.local}</td>
                  <td>{t.remote}</td>
                  <td>{t.onlyRemote}</td>
                  <td>{t.onlyLocal}</td>
                  <td>{t.changed}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <p>Cardápio, mesas e pedidos iguais.</p>
      )}
      {sameTables > 0 && tableDiffs.length > 0 && <p className="text-[var(--text-muted)]">{sameTables} grupo(s) de dados iguais.</p>}
      {result.platform.length > 0 ? (
        <details>
          <summary className="cursor-pointer">Cadastro, cobrança e configuração da loja: {result.platform.length} campo(s) diferente(s)</summary>
          <ul className="mt-1 max-h-48 list-disc space-y-0.5 overflow-y-auto pl-5 text-[var(--text-muted)]">
            {result.platform.map((f) => (
              <li key={f.field}>
                <strong>{f.field}</strong>: local {f.local ?? '—'} · remoto {f.remote ?? '—'}
              </li>
            ))}
          </ul>
        </details>
      ) : (
        result.existsLocal && <p>Cadastro, cobrança e configuração da loja iguais.</p>
      )}
      {result.warnings.map((w, i) => (
        <p key={i} className="text-[var(--text-muted)]">{w}</p>
      ))}
    </div>
  )
}

function BackupView({ result }: { result: BackupRunResult }) {
  return (
    <div className="space-y-1 text-xs">
      <p className="font-semibold text-green-500">
        {result.created ? 'Loja criada no local' : 'Local atualizado'}
        {result.storeId ? ` (loja ${result.storeId})` : ''}
        {result.mode === 'own-backend' ? ' · cardápio e pedidos do backend próprio' : ''}
      </p>
      <p>
        {result.tables.map((t) => `${TABLE_LABELS[t.table] ?? t.table}: ${t.rows}`).join(' · ')}
      </p>
      <p>
        Pagamentos: {result.payments} · Imagens: {result.imagesDownloaded} baixadas, {result.imagesExisting} já existiam
        {result.imagesFailed ? `, ${result.imagesFailed} falharam` : ''}
      </p>
      {result.file && <p className="break-all text-[var(--text-muted)]">Cópia do remoto: data/{result.file}</p>}
      {result.warnings.map((w, i) => (
        <p key={i} className="text-[var(--text-muted)]">{w}</p>
      ))}
    </div>
  )
}

/**
 * Ferramentas de /admin/lojas: lista as lojas do remoto (produção), compara com o local e faz o
 * backup das escolhidas — cardápio, configuração, mesas, pedidos, cobrança e pagamentos. O remoto
 * substitui o que o local tinha daquela loja; loja que não existe no local é criada. O acesso ao
 * remoto (login Dev) fica no .env do catalog-api, nunca no navegador.
 */
export default function PlatformToolsDialog({ onClose, onChanged }: PlatformToolsDialogProps) {
  const closeRef = useRef<HTMLButtonElement>(null)
  const { ask, dialog } = useConfirmDialog()
  const [list, setList] = useState<RemoteBackupList | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [search, setSearch] = useState('')
  const [rows, setRows] = useState<Record<string, RowState>>({})
  const [busy, setBusy] = useState(false)
  const [summary, setSummary] = useState<string | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      setList(await fetchRemoteBackupStores())
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível consultar o remoto.')
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    closeRef.current?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !busy && !dialog) onClose()
    }
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      previous?.focus()
    }
  }, [onClose, busy, dialog])

  const visible = useMemo(() => {
    const q = search.trim().toLowerCase()
    const stores = list?.stores ?? []
    if (!q) return stores
    return stores.filter((s) => `${s.remote.name} ${s.remote.slug ?? ''}`.toLowerCase().includes(q))
  }, [list, search])

  const allVisibleSelected = visible.length > 0 && visible.every((s) => selected.has(s.remote.id))

  function toggle(id: string) {
    setSelected((cur) => {
      const next = new Set(cur)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

  function toggleAll() {
    setSelected((cur) => {
      const next = new Set(cur)
      if (allVisibleSelected) visible.forEach((s) => next.delete(s.remote.id))
      else visible.forEach((s) => next.add(s.remote.id))
      return next
    })
  }

  const chosen = (list?.stores ?? []).filter((s) => selected.has(s.remote.id))

  async function runAll(kind: 'compare' | 'backup') {
    if (busy || chosen.length === 0) return
    if (kind === 'backup') {
      const creating = chosen.filter((s) => !s.match.platformId && !s.match.storeId).length
      const own = chosen.filter((s) => s.match.ownBackend).length
      const ok = await ask({
        title: `Fazer backup de ${chosen.length} loja(s)?`,
        danger: true,
        confirmLabel: 'Baixar do remoto',
        message: (
          <div className="space-y-2 text-sm">
            <p>
              O que o local tem dessas lojas — cardápio, configuração, mesas, pedidos, cadastro, cobrança e pagamentos — será
              <strong> substituído pelo remoto</strong>. Usuários e senhas locais são mantidos.
            </p>
            {creating > 0 && <p>{creating} loja(s) não existem no local e serão criadas.</p>}
            {own > 0 && <p>{own} loja(s) com backend próprio (como a Fabin): do remoto vem só a cobrança; cardápio e pedidos vêm do backend dela, sem apagar nada local.</p>}
            <p>Uma cópia do que veio do remoto fica em data/backups/remoto.</p>
          </div>
        ),
      })
      if (ok === null) return
    }

    setBusy(true)
    setSummary(null)
    let done = 0
    let failed = 0
    for (const store of chosen) {
      const id = store.remote.id
      setRows((cur) => ({ ...cur, [id]: { kind: 'running', label: kind === 'compare' ? 'Comparando…' : 'Baixando…' } }))
      try {
        const state: RowState =
          kind === 'compare'
            ? { kind: 'compare', value: await compareRemoteStore(id) }
            : { kind: 'backup', value: await backupRemoteStore(id) }
        setRows((cur) => ({ ...cur, [id]: state }))
        done++
      } catch (err) {
        failed++
        setRows((cur) => ({ ...cur, [id]: { kind: 'error', message: err instanceof Error ? err.message : 'Falhou.' } }))
      }
    }
    setBusy(false)
    const verb = kind === 'compare' ? 'comparada(s)' : 'com backup concluído'
    setSummary(`${done} loja(s) ${verb}${failed ? `, ${failed} com erro` : ''}.`)
    if (kind === 'backup' && done > 0) {
      onChanged()
      void load()
    }
  }

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-3 sm:p-6"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget && !busy) onClose()
      }}
    >
      <section
        role="dialog"
        aria-modal="true"
        aria-labelledby="platform-tools-title"
        className="wa-card wa-dialog max-h-[92vh] w-full max-w-5xl overflow-y-auto shadow-2xl"
      >
        <header className="mb-3 flex items-start justify-between gap-4">
          <div>
            <h2 id="platform-tools-title" className="text-lg font-semibold">Ferramentas · backup do remoto</h2>
            <p className="text-xs text-[var(--text-muted)]">
              Escolha as lojas do remoto para comparar com o local ou baixar tudo (cardápio, configuração, mesas, pedidos,
              cobrança e pagamentos).
              {list?.remoteBaseUrl ? ` Remoto: ${list.remoteBaseUrl}` : ''}
            </p>
          </div>
          <button ref={closeRef} type="button" className="wa-btn wa-btn-ghost" onClick={onClose} disabled={busy}>
            Fechar
          </button>
        </header>

        {error && (
          <div className="wa-alert is-error mb-3" role="alert">
            <p>{error}</p>
          </div>
        )}

        <div className="mb-3 flex flex-wrap items-center gap-2">
          <input
            type="search"
            className="wa-input"
            style={{ maxWidth: 260 }}
            placeholder="Buscar loja ou slug"
            aria-label="Buscar loja do remoto"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            disabled={!list}
          />
          <button type="button" className="wa-btn wa-btn-ghost" onClick={() => void load()} disabled={loading || busy}>
            {loading ? 'Consultando…' : '↻ Recarregar'}
          </button>
          <span className="text-xs text-[var(--text-muted)]">{selected.size} selecionada(s)</span>
          <span className="ml-auto flex flex-wrap gap-2">
            <button type="button" className="wa-btn wa-btn-ghost" disabled={busy || chosen.length === 0} onClick={() => void runAll('compare')}>
              Comparar selecionadas
            </button>
            <button type="button" className="wa-btn wa-btn-primary" disabled={busy || chosen.length === 0} onClick={() => void runAll('backup')}>
              Fazer backup das selecionadas
            </button>
          </span>
        </div>

        {summary && <p className="wa-alert is-ok mb-3" role="status">{summary}</p>}

        {loading && !list ? (
          <p className="text-sm text-[var(--text-muted)]">Consultando as lojas do remoto…</p>
        ) : list && list.stores.length === 0 ? (
          <p className="text-sm text-[var(--text-muted)]">O remoto não tem lojas.</p>
        ) : list ? (
          <div className="wa-table-wrap">
            <table className="wa-table">
              <thead>
                <tr>
                  <th scope="col" style={{ width: 36 }}>
                    <input type="checkbox" aria-label="Selecionar todas as lojas visíveis" checked={allVisibleSelected} onChange={toggleAll} disabled={busy} />
                  </th>
                  <th scope="col">Loja no remoto</th>
                  <th scope="col">Plano · situação</th>
                  <th scope="col">Pagamentos (remoto)</th>
                  <th scope="col">Pedidos (remoto)</th>
                  <th scope="col">No local</th>
                </tr>
              </thead>
              <tbody>
                {visible.map((s) => {
                  const r = s.remote
                  const local = localLabel(s)
                  const state = rows[r.id]
                  return (
                    <FragmentRow key={r.id} colSpan={6} state={state}>
                      <td>
                        <input
                          type="checkbox"
                          aria-label={`Selecionar ${r.name}`}
                          checked={selected.has(r.id)}
                          onChange={() => toggle(r.id)}
                          disabled={busy}
                        />
                      </td>
                      <td>
                        <strong className="block">{r.name}</strong>
                        <span className="text-xs text-[var(--text-muted)]">
                          {r.slug ? `/${r.slug}` : 'sem loja ligada'}
                          {r.deletedAt ? ' · excluída' : !r.active ? ' · inativa' : ''}
                        </span>
                      </td>
                      <td className="text-xs">
                        {r.plan ?? '—'} · {r.status}
                        <span className="block text-[var(--text-muted)]">vence {day(r.nextDueAt)}</span>
                      </td>
                      <td className="text-xs">
                        {r.payments} · {money.format(r.paymentsTotal)}
                        <span className="block text-[var(--text-muted)]">
                          último {day(r.lastPaymentAt)}
                          {s.local ? ` · local ${s.local.payments}` : ''}
                        </span>
                      </td>
                      <td className="text-xs">
                        {r.orders}
                        <span className="block text-[var(--text-muted)]">
                          {s.local ? `local ${s.local.orders}` : `último ${day(r.lastOrderAt)}`}
                        </span>
                      </td>
                      <td className="text-xs">
                        <span className={`wa-pill ${local.tone === 'ok' ? 'is-active' : ''}`}>{local.text}</span>
                      </td>
                    </FragmentRow>
                  )
                })}
              </tbody>
            </table>
          </div>
        ) : null}
        {dialog}
      </section>
    </div>
  )
}

/** Linha da loja + linha de resultado (comparação, backup ou erro) logo abaixo. */
function FragmentRow({ children, colSpan, state }: { children: ReactNode; colSpan: number; state?: RowState }) {
  return (
    <>
      <tr>{children}</tr>
      {state && (
        <tr>
          <td colSpan={colSpan} className="bg-[var(--surface)]">
            {state.kind === 'running' && <p className="text-xs text-[var(--text-muted)]" role="status">{state.label}</p>}
            {state.kind === 'error' && <p className="text-xs text-[var(--error)]" role="alert">{state.message}</p>}
            {state.kind === 'compare' && <CompareView result={state.value} />}
            {state.kind === 'backup' && <BackupView result={state.value} />}
          </td>
        </tr>
      )}
    </>
  )
}
