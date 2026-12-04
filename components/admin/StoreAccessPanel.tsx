'use client'

import { useCallback, useEffect, useRef, useState } from 'react'
import { fetchStoreUsers, resetStoreUserPassword, type PlatformStore, type StoreUser } from '@/lib/admin-api'
import { whatsappUrl } from '@/lib/billing-reminder'
import { storePanelUrl } from '@/lib/store-links'
import { generateTemporaryPassword } from './StoreUsersPanel'
import { useConfirmDialog } from './ConfirmDialog'
import { useSupportAccess } from './useSupportAccess'
import { canOpenSupportAccess } from '@/lib/support-access'

const ADMIN_ROLES = ['AdminLoja', 'Admin']
const ROLE_LABEL: Record<string, string> = { AdminLoja: 'Proprietário', Admin: 'Administrador' }

function when(value?: string | null) {
  if (!value) return null
  const d = new Date(value)
  return Number.isNaN(d.getTime())
    ? null
    : d.toLocaleString('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

/** Texto enviado ao lojista com o endereço, o login e (se gerada) a senha temporária. */
export function accessMessage(store: Pick<PlatformStore, 'name' | 'contactName'>, url: string | null, username: string, password?: string) {
  const greeting = `Olá${store.contactName ? `, ${String(store.contactName).split(' ')[0]}` : ''}! Aqui é da WaDelivery.`
  return [
    greeting,
    `Seguem os dados de acesso ao painel da ${store.name}:`,
    url ? `Painel: ${url}` : null,
    `Usuário: ${username}`,
    password ? `Senha temporária: ${password}` : null,
    password ? 'No primeiro acesso você define a sua própria senha.' : null,
  ].filter(Boolean).join('\n')
}

/**
 * Copia texto. A API de área de transferência só funciona em HTTPS/localhost; pela rede local
 * (http://192.168…) usa o método antigo com um campo temporário.
 */
async function copyText(text: string) {
  if (navigator.clipboard && window.isSecureContext) {
    try {
      await navigator.clipboard.writeText(text)
      return
    } catch {
      // cai no método alternativo (ex.: janela sem foco)
    }
  }
  const area = document.createElement('textarea')
  area.value = text
  area.setAttribute('readonly', '')
  area.style.position = 'fixed'
  area.style.opacity = '0'
  document.body.appendChild(area)
  area.select()
  const ok = document.execCommand('copy')
  area.remove()
  if (!ok) throw new Error('copy failed')
}

interface Credentials {
  username: string
  password: string
}

/**
 * Acesso ao painel administrativo da loja: endereço, logins de administrador e último acesso.
 * A senha atual não pode ser exibida (fica criptografada); gera-se uma temporária, mostrada uma vez.
 */
export default function StoreAccessPanel({ store, onAction }: { store: PlatformStore; onAction?: () => void }) {
  const url = storePanelUrl(store)
  const { ask, dialog } = useConfirmDialog()
  const support = useSupportAccess()
  const [users, setUsers] = useState<StoreUser[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<number | null>(null)
  const [credentials, setCredentials] = useState<Credentials | null>(null)
  const [copied, setCopied] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setUsers(await fetchStoreUsers(store.id))
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Falha ao carregar os usuários.')
    }
  }, [store.id])

  useEffect(() => {
    void load()
  }, [load])

  async function copy(key: string, text: string) {
    try {
      await copyText(text)
      setCopied(key)
      setTimeout(() => setCopied((c) => (c === key ? null : c)), 2000)
    } catch {
      setError('Não foi possível copiar. Selecione o texto e copie manualmente.')
    }
  }

  async function newPassword(user: StoreUser) {
    if (busy !== null) return
    const answer = await ask({
      title: 'Gerar senha temporária?',
      message: <p>A senha atual de <strong>{user.username}</strong> deixa de funcionar. A nova aparece uma única vez.</p>,
      confirmLabel: 'Gerar senha',
      danger: true,
    })
    if (answer === null) return
    setBusy(user.id)
    setError(null)
    try {
      const password = generateTemporaryPassword()
      await resetStoreUserPassword(store.id, user.id, password)
      setCredentials({ username: user.username, password })
      onAction?.()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível gerar a senha.')
    } finally {
      setBusy(null)
    }
  }

  const admins = (users ?? []).filter((u) => ADMIN_ROLES.includes(u.role))
  const lastAccess = when(store.lastAccessAt)
  const credentialsText = credentials ? accessMessage(store, url, credentials.username, credentials.password) : ''
  const credentialsWhatsapp = credentials ? whatsappUrl(store.phone, credentialsText) : null

  return (
    <div className="wa-form-section">
      {dialog}
      {support.dialog}
      {(error || support.error) && <p className="wa-alert is-error">{error ?? support.error}</p>}
      <div className="wa-actions">
        <button
          type="button"
          className="wa-btn wa-btn-primary"
          disabled={!canOpenSupportAccess(store) || support.busyId !== null}
          title={canOpenSupportAccess(store) ? 'Abre o painel da loja já logado como administrador, sem digitar senha (sessão de 2 horas, registrada no histórico).' : 'Esta loja ainda não tem painel vinculado.'}
          onClick={() => void support.open(store)}
        >
          {support.busyId === store.id ? 'Abrindo…' : 'Entrar no painel (suporte)'}
        </button>
      </div>

      <dl className="wa-dl">
        <dt>Endereço do painel</dt>
        <dd className="wa-dd-wrap">
          {url ? (
            <span className="flex flex-wrap items-center justify-end gap-2">
              <code className="wa-access-url">{url}</code>
              <a href={url} target="_blank" rel="noreferrer" className="wa-btn wa-btn-ghost wa-btn-sm">Abrir ↗</a>
              <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void copy('url', url)}>
                {copied === 'url' ? 'Copiado ✓' : 'Copiar'}
              </button>
            </span>
          ) : (
            <span className="text-[var(--text-muted)]">Loja sem endereço de painel cadastrado.</span>
          )}
        </dd>
        <dt>Último acesso do dono</dt>
        <dd>{lastAccess ?? <span className="text-[var(--text-muted)]">Nunca acessou o painel</span>}</dd>
      </dl>

      {credentials && (
        <div className="wa-alert is-ok wa-credentials" role="status">
          <strong>Nova senha gerada. Envie agora: ela aparece só uma vez.</strong>
          <span>Usuário: <code>{credentials.username}</code></span>
          <span>Senha temporária: <code>{credentials.password}</code></span>
          <span className="text-xs">No primeiro acesso o lojista define a própria senha.</span>
          <div className="wa-actions">
            <button type="button" className="wa-btn wa-btn-ghost" onClick={() => void copy('cred', credentialsText)}>
              {copied === 'cred' ? 'Copiado ✓' : 'Copiar acesso'}
            </button>
            {credentialsWhatsapp && (
              <a href={credentialsWhatsapp} target="_blank" rel="noreferrer" className="wa-btn wa-btn-ghost">
                Enviar pelo WhatsApp
              </a>
            )}
            <button type="button" className="wa-btn wa-btn-ghost" onClick={() => setCredentials(null)}>
              Ocultar
            </button>
          </div>
        </div>
      )}

      <h3 className="text-sm font-semibold">Logins com acesso de administrador</h3>
      {users === null ? (
        <p className="text-sm text-[var(--text-muted)]">Carregando…</p>
      ) : admins.length === 0 ? (
        <p className="wa-alert is-warn">Nenhum administrador nesta loja: crie um em “Usuários da loja” para o dono acessar o painel.</p>
      ) : (
        <ul className="text-sm">
          {admins.map((u) => (
            <li key={u.id} className="wa-row">
              <span className="min-w-0">
                <code className="font-semibold">{u.username}</code>
                <span className="block truncate text-xs text-[var(--text-muted)]">
                  {[u.displayName, ROLE_LABEL[u.role] ?? u.role].filter(Boolean).join(' · ')}
                </span>
              </span>
              <span className="flex shrink-0 flex-wrap justify-end gap-2">
                <button
                  type="button"
                  className="wa-btn wa-btn-ghost wa-btn-sm"
                  onClick={() => void copy(`user-${u.id}`, accessMessage(store, url, u.username))}
                  title="Copia o endereço e o usuário (sem senha)"
                >
                  {copied === `user-${u.id}` ? 'Copiado ✓' : 'Copiar acesso'}
                </button>
                <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={busy !== null} onClick={() => void newPassword(u)}>
                  {busy === u.id ? 'Gerando…' : 'Gerar senha temporária'}
                </button>
              </span>
            </li>
          ))}
        </ul>
      )}
      <p className="wa-hint text-xs text-[var(--text-muted)]">
        Por segurança a senha atual não pode ser exibida (é guardada criptografada). Para passar o acesso ao lojista, gere
        uma senha temporária: ela aparece uma única vez e é trocada por ele no primeiro acesso.
      </p>
    </div>
  )
}

/** Diálogo "Acesso ao painel" na lista de lojas. */
export function StoreAccessDialog({ store, onClose }: { store: PlatformStore; onClose: () => void }) {
  const closeRef = useRef<HTMLButtonElement>(null)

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
        aria-labelledby="access-title"
        className="wa-card wa-dialog max-h-[92vh] w-full max-w-2xl overflow-y-auto shadow-2xl"
      >
        <header className="flex items-start justify-between gap-4">
          <h2 id="access-title" className="text-lg font-semibold">
            Acesso ao painel · {store.name}
          </h2>
          <button ref={closeRef} type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>
            Fechar
          </button>
        </header>
        <StoreAccessPanel store={store} />
      </section>
    </div>
  )
}
