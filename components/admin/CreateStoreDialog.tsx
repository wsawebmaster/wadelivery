'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { createPlatformStoreFull, type DevCreateStoreInput, type DevCreateStoreResult } from '@/lib/admin-api'
import { STORE_SEGMENTS } from '@/lib/segments'
import { AFTER_TRIAL_PLAN, STORE_PLANS, TRIAL_DAYS, TRIAL_ORDER_LIMIT } from '@/lib/plans'
import { RESERVED_SLUGS } from '@/lib/tenant-hosts'
import { storePanelUrl } from '@/lib/store-links'
import { isMoneyStep, moneyStepField, moneyStepMessage } from '@/lib/money-step'

const UFS = ['AC', 'AL', 'AM', 'AP', 'BA', 'CE', 'DF', 'ES', 'GO', 'MA', 'MG', 'MS', 'MT', 'PA', 'PB', 'PE', 'PI', 'PR', 'RJ', 'RN', 'RO', 'RR', 'RS', 'SC', 'SE', 'SP', 'TO']

/** Mesma regra do cadastro público (/criar-loja). */
function slugify(value: string) {
  return value
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '')
    .slice(0, 80)
    .replace(/-+$/g, '')
}

function formatCep(digits: string) {
  return digits.length > 5 ? `${digits.slice(0, 5)}-${digits.slice(5)}` : digits
}

const EMPTY: DevCreateStoreInput = {
  name: '',
  slug: '',
  segment: 'lanchonete',
  plan: '',
  phone: '',
  email: '',
  cep: '',
  address: '',
  number: '',
  district: '',
  city: '',
  state: '',
  deliveryFee: '5,00',
  maxDeliveryKm: '5',
}

/** Validação rápida no navegador (o servidor confere tudo de novo). */
function clientError(f: DevCreateStoreInput): string | null {
  if (f.name.trim().length < 2) return 'Informe o nome da loja.'
  if (!/^[a-z0-9](?:[a-z0-9-]{1,78}[a-z0-9])$/.test(f.slug)) return 'Endereço da loja inválido: 3 a 80 letras minúsculas, números e hífen.'
  if ((RESERVED_SLUGS as readonly string[]).includes(f.slug)) return 'Este endereço é reservado pela plataforma. Escolha outro.'
  const phone = f.phone.replace(/\D/g, '')
  if (phone.length < 10 || phone.length > 15) return 'Informe o WhatsApp da loja com DDD.'
  if (!/^\S+@\S+\.\S+$/.test(f.email.trim())) return 'Informe um e-mail válido: ele é o login do dono.'
  if (f.cep.replace(/\D/g, '').length !== 8) return 'Informe o CEP da loja.'
  if (!f.address.trim() || !f.number.trim()) return 'Informe o endereço e o número da loja.'
  if (!f.city.trim() || !UFS.includes(f.state)) return 'Informe a cidade e a UF.'
  if (!f.deliveryFee.trim() || !isMoneyStep(f.deliveryFee)) return moneyStepMessage('Taxa de entrega')
  return null
}

interface Props {
  onClose: () => void
  /** Loja criada: a lista recarrega. */
  onCreated: (result: DevCreateStoreResult) => void
}

/** "Criar loja" no painel Dev: o mesmo cadastro do /criar-loja (modo rápido), sem CAPTCHA nem cota por IP. */
export default function CreateStoreDialog({ onClose, onCreated }: Props) {
  const [fields, setFields] = useState<DevCreateStoreInput>(EMPTY)
  const [slugEdited, setSlugEdited] = useState(false)
  const [cepStatus, setCepStatus] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [created, setCreated] = useState<DevCreateStoreResult | null>(null)
  const [copied, setCopied] = useState(false)
  const firstRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    firstRef.current?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !busy) onClose()
    }
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      previous?.focus()
    }
  }, [onClose, busy])

  function update<K extends keyof DevCreateStoreInput>(key: K, value: DevCreateStoreInput[K]) {
    setFields((cur) => ({ ...cur, [key]: value }))
  }

  async function onCep(value: string) {
    const digits = value.replace(/\D/g, '').slice(0, 8)
    update('cep', formatCep(digits))
    if (digits.length !== 8) {
      setCepStatus('')
      return
    }
    setCepStatus('Buscando endereço…')
    try {
      const res = await fetch(`https://viacep.com.br/ws/${digits}/json/`)
      if (!res.ok) throw new Error('cep')
      const data = (await res.json()) as { erro?: boolean; logradouro?: string; bairro?: string; localidade?: string; uf?: string }
      if (data.erro) {
        setCepStatus('CEP não encontrado. Preencha o endereço à mão.')
        return
      }
      setFields((cur) => ({
        ...cur,
        address: data.logradouro || cur.address,
        district: data.bairro || cur.district,
        city: data.localidade || cur.city,
        state: (data.uf || cur.state).toUpperCase(),
      }))
      setCepStatus('')
    } catch {
      setCepStatus('Não foi possível buscar o CEP. Preencha o endereço à mão.')
    }
  }

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (busy) return
    const input = { ...fields, deliveryFee: moneyStepField(fields.deliveryFee), email: fields.email.trim().toLowerCase() }
    const problem = clientError(input)
    if (problem) {
      setError(problem)
      return
    }
    setBusy(true)
    setError(null)
    try {
      const result = await createPlatformStoreFull(input)
      setCreated(result)
      onCreated(result)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível criar a loja.')
    } finally {
      setBusy(false)
    }
  }

  async function copyAccess() {
    if (!created) return
    const r = created.result
    try {
      await navigator.clipboard.writeText(`Painel: ${r.adminUrl}\nLogin: ${r.adminUsername}\nSenha temporária: ${r.temporaryPassword}`)
      setCopied(true)
    } catch {
      setCopied(false)
    }
  }

  const paidPlans = STORE_PLANS.filter((p) => p.monthlyFee > 0)

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-3 sm:p-6"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget && !busy && !created) onClose()
      }}
    >
      <section
        role="dialog"
        aria-modal="true"
        aria-labelledby="create-store-title"
        className="wa-card wa-dialog max-h-[92vh] w-full max-w-2xl overflow-y-auto shadow-2xl"
      >
        <header className="flex items-start justify-between gap-4">
          <div>
            <h2 id="create-store-title" className="text-lg font-semibold">
              {created ? 'Loja criada' : 'Criar loja'}
            </h2>
            <p className="text-xs text-[var(--text-muted)]">
              {created
                ? 'A senha temporária aparece só agora: copie e envie ao lojista.'
                : 'Mesmo cadastro do site: cardápio de exemplo do segmento, logo padrão, garçom e acesso do dono.'}
            </p>
          </div>
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose} disabled={busy}>
            Fechar
          </button>
        </header>

        {created ? (
          <div className="wa-form-section">
            <ul className="wa-alert is-ok wa-summary">
              <li>
                <strong>{created.store?.name ?? fields.name}</strong> criada no endereço <code>/{created.result.slug}</code>.
              </li>
              <li>
                {created.result.trialDenied
                  ? 'O documento, WhatsApp ou e-mail já usou o Teste Grátis: a loja nasceu no plano pago, com a mensalidade vencendo hoje.'
                  : `Começa no Teste Grátis (${TRIAL_DAYS} dias ou ${TRIAL_ORDER_LIMIT} pedidos).`}
              </li>
              {created.result.emailSent && <li>O dono recebeu o e-mail para confirmar o endereço e criar a senha.</li>}
            </ul>
            {created.result.deliveryWarning && <p className="wa-alert is-warn">{created.result.deliveryWarning}</p>}

            <div className="grid gap-x-3 sm:grid-cols-2">
              <label className="wa-field">
                <span className="wa-label">Login do dono</span>
                <input className="wa-input" readOnly value={created.result.adminUsername} onFocus={(e) => e.target.select()} />
              </label>
              <label className="wa-field">
                <span className="wa-label">Senha temporária</span>
                <input className="wa-input font-mono" readOnly value={created.result.temporaryPassword} onFocus={(e) => e.target.select()} />
              </label>
            </div>
            <p className="wa-hint text-xs text-[var(--text-muted)]">
              No primeiro acesso o painel pede para trocar a senha. Depois de fechar, ela não aparece de novo (dá para gerar
              outra em Acesso ao painel, na página da loja).
            </p>

            <div className="wa-actions">
              <button type="button" className="wa-btn wa-btn-primary" onClick={() => void copyAccess()}>
                {copied ? 'Copiado ✓' : 'Copiar acesso'}
              </button>
              <a
                className="wa-btn wa-btn-ghost"
                href={(created.store && storePanelUrl(created.store)) || `/${created.result.slug}/admin`}
                target="_blank"
                rel="noopener noreferrer"
              >
                Abrir painel da loja ↗
              </a>
              <a className="wa-btn wa-btn-ghost" href={`/${created.result.slug}`} target="_blank" rel="noopener noreferrer">
                Ver cardápio ↗
              </a>
              <button
                type="button"
                className="wa-btn wa-btn-ghost"
                onClick={() => {
                  setCreated(null)
                  setCopied(false)
                  setFields(EMPTY)
                  setSlugEdited(false)
                }}
              >
                Criar outra
              </button>
            </div>
          </div>
        ) : (
          <form className="wa-form-section" onSubmit={(e) => void submit(e)} noValidate>
            {error && (
              <p className="wa-alert is-error" role="alert">
                {error}
              </p>
            )}

            <h3 className="text-sm font-semibold">Loja</h3>
            <div className="grid gap-x-3 sm:grid-cols-2">
              <label className="wa-field">
                <span className="wa-label">Nome da loja</span>
                <input
                  ref={firstRef}
                  className="wa-input"
                  value={fields.name}
                  maxLength={120}
                  onChange={(e) => {
                    const name = e.target.value
                    setFields((cur) => ({ ...cur, name, slug: slugEdited ? cur.slug : slugify(name) }))
                  }}
                />
              </label>
              <label className="wa-field">
                <span className="wa-label">Endereço do cardápio</span>
                <input
                  className="wa-input"
                  value={fields.slug}
                  maxLength={80}
                  onChange={(e) => {
                    setSlugEdited(true)
                    update('slug', slugify(e.target.value))
                  }}
                />
                <span className="text-xs text-[var(--text-muted)]">wadelivery.com.br/{fields.slug || 'nome-da-loja'}</span>
              </label>
              <label className="wa-field">
                <span className="wa-label">Segmento</span>
                <select className="wa-input" value={fields.segment} onChange={(e) => update('segment', e.target.value)}>
                  {STORE_SEGMENTS.map((s) => (
                    <option key={s.value} value={s.value}>
                      {s.label}
                    </option>
                  ))}
                </select>
              </label>
              <label className="wa-field">
                <span className="wa-label">Plano depois do teste</span>
                <select className="wa-input" value={fields.plan} onChange={(e) => update('plan', e.target.value)}>
                  <option value="">{AFTER_TRIAL_PLAN.name} (padrão)</option>
                  {paidPlans
                    .filter((p) => p.id !== AFTER_TRIAL_PLAN.id)
                    .map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.name}
                      </option>
                    ))}
                </select>
                <span className="text-xs text-[var(--text-muted)]">
                  Nasce no Teste Grátis. Para outro plano agora, use Cobrança na página da loja.
                </span>
              </label>
            </div>

            <h3 className="text-sm font-semibold">Dono</h3>
            <div className="grid gap-x-3 sm:grid-cols-2">
              <label className="wa-field">
                <span className="wa-label">WhatsApp da loja</span>
                <input className="wa-input" inputMode="tel" value={fields.phone} maxLength={20} placeholder="(11) 91234-5678" onChange={(e) => update('phone', e.target.value)} />
              </label>
              <label className="wa-field">
                <span className="wa-label">E-mail (login do painel)</span>
                <input className="wa-input" type="email" value={fields.email} maxLength={64} onChange={(e) => update('email', e.target.value)} />
              </label>
            </div>

            <h3 className="text-sm font-semibold">Endereço</h3>
            <div className="grid gap-x-3 sm:grid-cols-4">
              <label className="wa-field">
                <span className="wa-label">CEP</span>
                <input className="wa-input" inputMode="numeric" value={fields.cep} onChange={(e) => void onCep(e.target.value)} />
              </label>
              <label className="wa-field sm:col-span-2">
                <span className="wa-label">Rua</span>
                <input className="wa-input" value={fields.address} maxLength={200} onChange={(e) => update('address', e.target.value)} />
              </label>
              <label className="wa-field">
                <span className="wa-label">Número</span>
                <input className="wa-input" value={fields.number} maxLength={32} onChange={(e) => update('number', e.target.value)} />
              </label>
              <label className="wa-field">
                <span className="wa-label">Bairro</span>
                <input className="wa-input" value={fields.district} maxLength={120} onChange={(e) => update('district', e.target.value)} />
              </label>
              <label className="wa-field sm:col-span-2">
                <span className="wa-label">Cidade</span>
                <input className="wa-input" value={fields.city} maxLength={120} onChange={(e) => update('city', e.target.value)} />
              </label>
              <label className="wa-field">
                <span className="wa-label">UF</span>
                <select className="wa-input" value={fields.state} onChange={(e) => update('state', e.target.value)}>
                  <option value="">—</option>
                  {UFS.map((uf) => (
                    <option key={uf} value={uf}>
                      {uf}
                    </option>
                  ))}
                </select>
              </label>
            </div>
            {cepStatus && <p className="text-xs text-[var(--text-muted)]" role="status">{cepStatus}</p>}

            <h3 className="text-sm font-semibold">Entrega</h3>
            <div className="grid gap-x-3 sm:grid-cols-2">
              <label className="wa-field">
                <span className="wa-label">Taxa fixa de entrega (R$)</span>
                <input
                  className="wa-input"
                  inputMode="decimal"
                  value={fields.deliveryFee}
                  onChange={(e) => update('deliveryFee', e.target.value)}
                  onBlur={() => update('deliveryFee', moneyStepField(fields.deliveryFee))}
                />
              </label>
              <label className="wa-field">
                <span className="wa-label">Entrega até (km)</span>
                <input className="wa-input" inputMode="decimal" value={fields.maxDeliveryKm} onChange={(e) => update('maxDeliveryKm', e.target.value)} />
              </label>
            </div>
            <p className="wa-hint text-xs text-[var(--text-muted)]">
              Cores, Pix, horários e taxa por km o lojista ajusta no painel dele. Sem CAPTCHA e fora da cota de cadastros;
              a regra de um Teste Grátis por documento, WhatsApp ou e-mail continua valendo.
            </p>

            <div className="wa-actions">
              <button type="submit" className="wa-btn wa-btn-primary" disabled={busy}>
                {busy ? 'Criando… (pode levar alguns segundos)' : 'Criar loja'}
              </button>
              <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose} disabled={busy}>
                Cancelar
              </button>
            </div>
          </form>
        )}
      </section>
    </div>
  )
}
