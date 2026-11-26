'use client'

import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import { FormEvent, useEffect, useState } from 'react'
import { getApiBaseUrl } from '@/lib/admin-api'
import styles from './StoreSignupForm.module.css'

type LinkState = 'loading' | 'valid' | 'expired' | 'used' | 'invalid' | 'unavailable'

interface LinkInfo {
  state: LinkState
  storeName?: string | null
  storeSlug?: string | null
  email?: string | null
}

const MIN_PASSWORD = 6

/**
 * Tela do link "Confirmar e criar senha" enviado por e-mail no cadastro da loja.
 * Confirma o e-mail e troca a senha temporária pela senha escolhida pelo lojista.
 */
export function EmailConfirmForm() {
  const token = useSearchParams().get('token') ?? ''
  const [info, setInfo] = useState<LinkInfo>({ state: 'loading' })
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const [done, setDone] = useState<{ slug: string, username: string } | null>(null)

  useEffect(() => {
    if (!token) {
      setInfo({ state: 'invalid' })
      return
    }
    let cancelled = false
    fetch(`${getApiBaseUrl()}/api/v1/auth/email-confirmation?token=${encodeURIComponent(token)}`, { cache: 'no-store' })
      .then(async (res) => (res.ok ? ((await res.json()) as LinkInfo) : { state: 'unavailable' as const }))
      .catch(() => ({ state: 'unavailable' as const }))
      .then((result) => { if (!cancelled) setInfo(result) })
    return () => { cancelled = true }
  }, [token])

  async function submit(event: FormEvent) {
    event.preventDefault()
    setError('')
    if (password.length < MIN_PASSWORD) {
      setError(`A senha precisa ter pelo menos ${MIN_PASSWORD} caracteres.`)
      return
    }
    if (password !== confirm) {
      setError('As senhas não conferem. Digite a mesma senha nos dois campos.')
      return
    }
    setSaving(true)
    try {
      const res = await fetch(`${getApiBaseUrl()}/api/v1/auth/email-confirmation`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ token, newPassword: password }),
      })
      const body = await res.json().catch(() => ({})) as { error?: string, state?: LinkState, storeSlug?: string, username?: string }
      if (!res.ok) {
        if (body.state === 'expired' || body.state === 'used' || body.state === 'invalid') {
          setInfo((current) => ({ ...current, state: body.state as LinkState }))
        }
        setError(body.error || 'Não foi possível salvar a senha. Tente novamente.')
        return
      }
      setDone({ slug: body.storeSlug || info.storeSlug || '', username: body.username || '' })
    } catch {
      setError('Não foi possível conectar. Verifique a internet e tente novamente.')
    } finally {
      setSaving(false)
    }
  }

  const adminHref = (slug?: string | null) => (slug ? `/${slug}/admin` : '/')

  if (done) {
    return (
      <main className={styles.page}>
        <section className={`${styles.panel} ${styles.successPanel}`} aria-live="polite">
          <span className={styles.successIcon} aria-hidden="true">✓</span>
          <p className={styles.eyebrow}>E-mail confirmado</p>
          <h1>Senha criada!</h1>
          <p className={styles.muted}>
            Use o e-mail {done.username ? <strong>{done.username}</strong> : null} e a senha que você acabou de criar
            para entrar no painel. A senha temporária deixou de valer.
          </p>
          <a className={styles.primaryButton} href={adminHref(done.slug)} style={{ marginTop: 20 }}>
            Entrar no painel da loja
          </a>
        </section>
      </main>
    )
  }

  if (info.state !== 'valid') {
    const messages: Record<Exclude<LinkState, 'valid'>, { title: string, text: string }> = {
      loading: { title: 'Verificando o link…', text: '' },
      expired: { title: 'Este link expirou', text: 'Entre no painel com a senha temporária e use “Reenviar e-mail” no aviso do topo para receber um link novo.' },
      used: { title: 'Este link já foi usado', text: 'O e-mail já foi confirmado. Entre no painel com a senha que você criou.' },
      invalid: { title: 'Link inválido', text: 'Confira se o endereço foi copiado inteiro do e-mail. Se precisar, peça um novo pelo painel da loja.' },
      unavailable: { title: 'Não foi possível verificar o link', text: 'Tente novamente em instantes.' },
    }
    const message = messages[info.state]
    return (
      <main className={styles.page}>
        <section className={`${styles.panel} ${styles.successPanel}`} aria-live="polite" aria-busy={info.state === 'loading'}>
          <p className={styles.eyebrow}>Confirmação de e-mail</p>
          <h1>{message.title}</h1>
          {message.text && <p className={styles.muted}>{message.text}</p>}
          {info.state !== 'loading' && (
            <a className={styles.secondaryButton} href={adminHref(info.storeSlug)} style={{ marginTop: 20 }}>
              {info.storeSlug ? 'Ir para o painel da loja' : 'Voltar para o início'}
            </a>
          )}
        </section>
      </main>
    )
  }

  return (
    <main className={styles.page}>
      <section className={styles.panel}>
        <p className={styles.eyebrow}>Confirmação de e-mail</p>
        <h1 className={styles.pageTitle}>Crie a senha do painel</h1>
        <p className={styles.muted}>
          Loja <strong>{info.storeName}</strong>{info.email ? <> · {info.email}</> : null}. Ao salvar, o e-mail fica
          confirmado e a senha temporária do cadastro deixa de valer.
        </p>
        <form className={styles.formGrid} onSubmit={submit} noValidate>
          <label className={styles.fullWidth}>
            Nova senha
            <input
              type={showPassword ? 'text' : 'password'}
              autoComplete="new-password"
              value={password}
              minLength={MIN_PASSWORD}
              maxLength={128}
              onChange={(event) => setPassword(event.target.value)}
              autoFocus
              required
            />
            <small>Mínimo de {MIN_PASSWORD} caracteres.</small>
          </label>
          <label className={styles.fullWidth}>
            Repita a nova senha
            <input
              type={showPassword ? 'text' : 'password'}
              autoComplete="new-password"
              value={confirm}
              maxLength={128}
              onChange={(event) => setConfirm(event.target.value)}
              required
            />
          </label>
          <label className={styles.fullWidth} style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <input
              type="checkbox"
              checked={showPassword}
              onChange={(event) => setShowPassword(event.target.checked)}
              style={{ width: 'auto', minHeight: 0 }}
            />
            Mostrar senha
          </label>
          {error && <p className={`${styles.error} ${styles.fullWidth}`} role="alert">{error}</p>}
          <div className={`${styles.actions} ${styles.fullWidth}`}>
            <Link href="/" className={styles.secondaryButton}>Cancelar</Link>
            <button type="submit" className={styles.primaryButton} disabled={saving}>
              {saving ? 'Salvando…' : 'Confirmar e criar senha'}
            </button>
          </div>
        </form>
      </section>
    </main>
  )
}
