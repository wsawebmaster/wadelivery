'use client'

import Link from 'next/link'
import { pageLink, storePanelUrl } from '@/lib/store-links'
import { useRouter } from 'next/navigation'
import { useCallback, useEffect, useState, type ReactNode } from 'react'
import AdminShell from './AdminShell'
import AuditTimeline from './AuditTimeline'
import { BillingPanel, billingPillClass, billingSummary, formatBillingDay } from './BillingDialog'
import { SegmentPanel } from './SegmentDialog'
import { AppearancePanel } from './AppearanceDialog'
import StoreToolsDialog from './StoreToolsDialog'
import StoreUsersPanel from './StoreUsersPanel'
import StoreAccessPanel from './StoreAccessPanel'
import StoreReferralsPanel from './StoreReferralsPanel'
import { useConfirmDialog } from './ConfirmDialog'
import {
  deletePlatformStore,
  fetchPlatformOverview,
  fetchPlatformStore,
  fetchStoreAudit,
  getApiBaseUrl,
  purgePlatformStore,
  setPlatformStoreBlocked,
  updatePlatformStore,
  uploadPlatformLogo,
  type AuditEntry,
  type PlatformStore,
  type PlatformStoreActivity,
} from '@/lib/admin-api'
import { segmentLabel } from '@/lib/segments'
import { findPlan } from '@/lib/plans'
import { storeCampaign, storeChannel } from '@/lib/marketing'
import { todaySaoPaulo } from '@/lib/order-period'
import { setPlatformClientSince } from '@/lib/admin-api'

const number = new Intl.NumberFormat('pt-BR')

const SECTIONS = [
  ['resumo', 'Resumo'],
  ['dados', 'Dados'],
  ['acesso', 'Acesso'],
  ['cobranca', 'Cobrança'],
  ['segmento', 'Segmento'],
  ['card', 'Exibição e card'],
  ['usuarios', 'Usuários'],
  ['logo', 'Logo'],
  ['historico', 'Histórico'],
  ['risco', 'Zona de risco'],
] as const

/** Limites = tamanho das colunas de platform_stores; o telefone usa a máscara do WhatsApp. */
const FIELDS: { key: string; label: string; wide?: boolean; type?: string; maxLength: number; placeholder?: string; mask?: (v: string) => string }[] = [
  { key: 'name', label: 'Nome da loja', wide: true, maxLength: 200 },
  { key: 'contactName', label: 'Contato', maxLength: 200 },
  { key: 'phone', label: 'Telefone / WhatsApp', type: 'tel', maxLength: 19, placeholder: '(00) 00000-0000', mask: maskWhatsapp },
  { key: 'email', label: 'E-mail', type: 'email', maxLength: 200 },
  { key: 'cnpj', label: 'CPF / CNPJ', maxLength: 18 },
  { key: 'razaoSocial', label: 'Razão social', maxLength: 200 },
  { key: 'address', label: 'Endereço', wide: true, maxLength: 300 },
  { key: 'addressNumber', label: 'Número', maxLength: 32 },
  { key: 'cep', label: 'CEP', maxLength: 9 },
  { key: 'city', label: 'Cidade', maxLength: 120 },
  { key: 'state', label: 'UF', maxLength: 2 },
  { key: 'domain', label: 'Domínio próprio', maxLength: 200 },
]

/** WhatsApp: só números, até 13 dígitos (55 + DDD + celular) → "+55 (00) 00000-0000" ou "(00) 00000-0000". */
function maskWhatsapp(value: string): string {
  let d = value.replace(/\D/g, '').replace(/^0+/, '')
  const hasDdi = d.length > 11 && d.startsWith('55')
  d = d.slice(0, hasDdi ? 13 : 11)
  const local = hasDdi ? d.slice(2) : d
  const prefix = hasDdi ? '+55 ' : ''
  if (!local) return hasDdi ? '+55' : ''
  if (local.length <= 2) return `${prefix}(${local}`
  if (local.length <= 6) return `${prefix}(${local.slice(0, 2)}) ${local.slice(2)}`
  if (local.length <= 10) return `${prefix}(${local.slice(0, 2)}) ${local.slice(2, 6)}-${local.slice(6)}`
  return `${prefix}(${local.slice(0, 2)}) ${local.slice(2, 7)}-${local.slice(7)}`
}

/**
 * "Cliente desde": data informada pelo Dev (ex.: loja que já era cliente antes da plataforma) ou, sem ela,
 * a do cadastro. Salva sozinha (PATCH …/client-since), sem depender dos demais dados cadastrais.
 */
function ClientSinceEditor({ store, onChanged }: { store: PlatformStore; onChanged: (s: PlatformStore) => void }) {
  const [editing, setEditing] = useState(false)
  const [value, setValue] = useState(store.clientSince ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const shown = store.clientSince
    ? store.clientSince.split('-').reverse().join('/')
    : `${dateTime(store.createdAt).split(' ')[0].replace(',', '')} (data do cadastro)`

  async function save(next: string) {
    setBusy(true)
    setError(null)
    try {
      onChanged(await setPlatformClientSince(store.id, next))
      setEditing(false)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível salvar.')
    } finally {
      setBusy(false)
    }
  }

  if (!editing) {
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        {shown}
        <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => { setValue(store.clientSince ?? ''); setEditing(true) }}>
          Alterar
        </button>
      </span>
    )
  }
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <input
        type="date"
        className="wa-input"
        aria-label="Cliente desde"
        value={value}
        max={todaySaoPaulo()}
        onChange={(e) => setValue(e.target.value)}
      />
      <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={busy || !value} onClick={() => void save(value)}>
        {busy ? 'Salvando…' : 'Salvar'}
      </button>
      {store.clientSince && (
        <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={busy} onClick={() => void save('')}>
          Usar a data do cadastro
        </button>
      )}
      <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={busy} onClick={() => setEditing(false)}>
        Cancelar
      </button>
      {error && <span className="wa-text-warn">{error}</span>}
    </span>
  )
}

function dateTime(value?: string | null) {
  if (!value) return '—'
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })
}

/** URL de arquivo da API (/uploads/...) acessível pelo navegador. */
function assetUrl(url?: string | null) {
  if (!url) return null
  if (/^https?:\/\//i.test(url)) return url
  return `${getApiBaseUrl()}${url}`
}

/** Links da loja gravados com localhost (desenvolvimento) seguem o host da página. */
function Section({ id, title, children, note }: { id: string; title: string; children: ReactNode; note?: ReactNode }) {
  return (
    <section id={id} className="wa-card wa-detail-section">
      <header className="wa-panel-head">
        <h2 className="wa-panel-title">{title}</h2>
        {note && <span className="wa-panel-note">{note}</span>}
      </header>
      {children}
    </section>
  )
}

/** Canal (campanha, "Como conheceu?" ou site) e detalhes gravados no cadastro. */
function signupOriginLabel(store: PlatformStore): string {
  const channel = storeChannel(store)
  const parts = [channel]
  const campaign = store.signupUtmCampaign ? `campanha ${store.signupUtmCampaign}` : null
  if (campaign && storeCampaign(store)) parts.push(campaign)
  if (store.signupUtmMedium) parts.push(`mídia ${store.signupUtmMedium}`)
  if (store.signupReferrer && !channel.includes(store.signupReferrer)) parts.push(`veio de ${store.signupReferrer}`)
  return parts.join(" · ")
}

export default function StoreDetailClient({ id }: { id: string }) {
  const router = useRouter()
  const { ask, dialog } = useConfirmDialog()
  const [store, setStore] = useState<PlatformStore | null>(null)
  const [activity, setActivity] = useState<PlatformStoreActivity | null>(null)
  const [audit, setAudit] = useState<AuditEntry[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [form, setForm] = useState<Record<string, string>>({})
  const [saving, setSaving] = useState(false)
  const [formMessage, setFormMessage] = useState<string | null>(null)
  const [formError, setFormError] = useState<string | null>(null)
  const [logoBusy, setLogoBusy] = useState(false)
  const [tools, setTools] = useState(false)
  const [segmentKey, setSegmentKey] = useState(0)

  const loadAudit = useCallback(() => {
    fetchStoreAudit(id, 50).then(setAudit).catch(() => setAudit([]))
  }, [id])

  const load = useCallback(async () => {
    setError(null)
    try {
      const s = await fetchPlatformStore(id)
      setStore(s)
      setForm(Object.fromEntries(FIELDS.map((f) => [f.key, f.mask ? f.mask(String(s[f.key] ?? '')) : String(s[f.key] ?? '')])))
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Loja não encontrada.')
    }
    fetchPlatformOverview()
      .then((list) => setActivity(list.find((a) => a.platformStoreId === id) ?? null))
      .catch(() => setActivity(null))
    loadAudit()
  }, [id, loadAudit])

  useEffect(() => {
    void load()
  }, [load])

  /** Atualiza a loja exibida após uma ação e recarrega o histórico. */
  const changed = useCallback(
    (updated: PlatformStore) => {
      setStore((prev) => (prev ? { ...prev, ...updated } : updated))
      loadAudit()
    },
    [loadAudit],
  )

  async function saveData() {
    if (!store || saving) return
    setSaving(true)
    setFormMessage(null)
    setFormError(null)
    try {
      if (!form.name?.trim()) throw new Error('Informe o nome da loja.')
      // PUT é upsert completo: parte do registro atual e aplica só os campos do formulário.
      const body: Record<string, unknown> = { ...store }
      for (const f of FIELDS) body[f.key] = form[f.key]?.trim() ? form[f.key].trim() : null
      body.name = form.name.trim()
      changed(await updatePlatformStore(store.id, body))
      setFormMessage('Dados salvos.')
    } catch (err) {
      setFormError(err instanceof Error ? err.message : 'Não foi possível salvar.')
    } finally {
      setSaving(false)
    }
  }

  async function sendLogo(file: File | undefined) {
    if (!store || !file) return
    setLogoBusy(true)
    setError(null)
    try {
      changed(await uploadPlatformLogo(store.id, file))
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Falha ao enviar o logo.')
    } finally {
      setLogoBusy(false)
    }
  }

  async function toggleBlock() {
    if (!store) return
    const block = store.active
    if (block && (await ask({
      title: `Bloquear "${store.name}"?`,
      message: <p>O cardápio sai do ar e os pedidos são recusados até a loja ser desbloqueada.</p>,
      confirmLabel: 'Bloquear loja',
      danger: true,
    })) === null) return
    try {
      changed(await setPlatformStoreBlocked(store.id, block))
    } catch (err) {
      setError(err instanceof Error ? err.message : 'A operação não foi concluída.')
    }
  }

  async function removeFromPlatform() {
    if (!store) return
    const typed = await ask({
      title: `Excluir "${store.name}"?`,
      message: (
        <>
          <p>A loja é desativada na hora: o cardápio sai do ar e novos pedidos são recusados.</p>
          <p>
            Ela continua na lista como inativa e os dados ficam guardados (cardápio, pedidos, usuários e o endereço
            da loja, que não pode ser usado por outra). Depois de 30 dias as imagens da loja são apagadas pela limpeza
            automática.
          </p>
          <p>Para desfazer antes disso, use “Desbloquear”. Para apagar tudo de vez, use “Excluir definitivamente”.</p>
        </>
      ),
      confirmLabel: 'Excluir loja',
      danger: true,
      // O botão só libera com o nome exato da loja.
      input: { label: 'Digite o nome da loja para confirmar', placeholder: store.name, mustEqual: store.name },
    })
    if (typed === null) return
    try {
      await deletePlatformStore(store.id)
      router.push('/admin/lojas')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível excluir.')
    }
  }

  async function purgeStore() {
    if (!store) return
    const typed = await ask({
      title: `Excluir "${store.name}" definitivamente?`,
      message: (
        <>
          <p><strong>Não tem como desfazer.</strong> São apagados agora:</p>
          <ul className="ml-5 list-disc">
            <li>cardápio (categorias, produtos e ingredientes), mesas e todos os pedidos;</li>
            <li>usuários do painel da loja;</li>
            <li>logo, ícone e fotos;</li>
            <li>cobrança e pagamentos registrados na plataforma.</li>
          </ul>
          <p>O endereço da loja fica livre para outra loja. Só o histórico da plataforma é mantido.</p>
        </>
      ),
      confirmLabel: 'Excluir definitivamente',
      danger: true,
      input: { label: 'Digite o nome da loja para confirmar', placeholder: store.name, mustEqual: store.name },
    })
    if (typed === null) return
    try {
      await purgePlatformStore(store.id, typed)
      router.push('/admin/lojas')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível excluir definitivamente.')
    }
  }

  if (!store) {
    return (
      <AdminShell title="Loja" subtitle="Carregando…">
        {error ? <p className="wa-alert is-error">{error}</p> : <p className="text-sm text-[var(--text-muted)]">Carregando loja…</p>}
        <Link href="/admin/lojas" className="wa-btn wa-btn-ghost mt-4">← Voltar para as lojas</Link>
      </AdminShell>
    )
  }

  const summary = billingSummary(store)
  const menuUrl = pageLink(store.frontUrl)
  const adminUrl = storePanelUrl(store)
  const logo = assetUrl(store.logoUrl)
  const isDefaultLogo = /\/logo-padrao-/.test(String(store.logoUrl || ''))
  const hasStoreId = typeof store.storeId === 'number' && store.storeId > 0

  return (
    <AdminShell
      title={store.name}
      subtitle={[segmentLabel(store.segment), store.city && store.state ? `${store.city}/${store.state}` : null].filter(Boolean).join(' · ')}
      actions={
        <div className="flex flex-wrap gap-2">
          <Link href="/admin/lojas" className="wa-btn wa-btn-ghost">← Lojas</Link>
          {menuUrl && <a href={menuUrl} target="_blank" rel="noreferrer" className="wa-btn wa-btn-ghost">Cardápio ↗</a>}
          {adminUrl && <a href={adminUrl} target="_blank" rel="noreferrer" className="wa-btn wa-btn-primary">Painel da loja ↗</a>}
        </div>
      }
    >
      {dialog}
      <div className="wa-detail-head">
        {logo ? <img src={logo} alt="" className="wa-detail-logo" /> : <span className="wa-detail-logo is-empty" aria-hidden="true">🏪</span>}
        <div className="min-w-0">
          <p className="flex flex-wrap items-center gap-2">
            <span className={billingPillClass(summary.tone)}>{summary.label}</span>
            <span className={store.active ? 'wa-pill is-active' : 'wa-pill is-error'}>{store.active ? 'Ativa' : 'Fora do ar'}</span>
            {store.plan && <span className="wa-pill">{findPlan(store.plan) ? `Plano ${findPlan(store.plan)!.name}` : store.plan}</span>}
            {findPlan(store.requestedPlan) && (
              <a href="#cobranca" className="wa-pill is-setup">Pediu o {findPlan(store.requestedPlan)!.name}</a>
            )}
          </p>
          <nav className="wa-detail-nav" aria-label="Seções da loja">
            {SECTIONS.map(([key, label]) => (
              <a key={key} href={`#${key}`}>{label}</a>
            ))}
          </nav>
        </div>
      </div>

      {error && <p className="wa-alert is-error mb-4">{error}</p>}

      <div className="wa-detail-grid">
        <Section id="resumo" title="Resumo">
          <dl className="wa-dl">
            <dt>Cadastrada em</dt>
            <dd>{dateTime(store.createdAt)}</dd>
            <dt>Cliente desde</dt>
            <dd><ClientSinceEditor store={store} onChanged={changed} /></dd>
            <dt>Origem do cadastro</dt>
            <dd>{signupOriginLabel(store)}</dd>
            <dt>Último acesso do dono</dt>
            <dd>{store.lastAccessAt ? dateTime(store.lastAccessAt) : 'Nunca acessou'}</dd>
            <dt>Pedidos (30 dias / total)</dt>
            <dd>{activity ? `${number.format(activity.orders30d)} / ${number.format(activity.ordersTotal)}` : '—'}</dd>
            <dt>Último pedido</dt>
            <dd>{activity?.lastOrderAt ? dateTime(activity.lastOrderAt) : '—'}</dd>
            <dt>Acessos ao cardápio (30 dias)</dt>
            <dd>{activity ? number.format(activity.menuViews30d) : '—'}</dd>
            <dt>Produtos próprios</dt>
            <dd>
              {activity ? number.format(activity.ownProducts) : '—'}
              {activity && activity.sampleProducts > 0 ? ` (+${activity.sampleProducts} de exemplo)` : ''}
            </dd>
            <dt>Mensalidade</dt>
            <dd>{Number(store.monthlyFee || 0).toLocaleString('pt-BR', { style: 'currency', currency: 'BRL' })}</dd>
            <dt>Próximo vencimento</dt>
            <dd>{formatBillingDay(store.nextDueAt)}</dd>
          </dl>
        </Section>

        <Section id="dados" title="Dados cadastrais">
          <div className="wa-form-section">
            {formError && <p className="wa-alert is-error">{formError}</p>}
            {formMessage && <p className="wa-alert is-ok">{formMessage}</p>}
            <div className="grid gap-x-3 sm:grid-cols-2">
              {FIELDS.map((f) => (
                <label key={f.key} className={`wa-field ${f.wide ? 'sm:col-span-2' : ''}`}>
                  <span className="wa-label">{f.label}</span>
                  <input
                    className="wa-input"
                    type={f.type ?? 'text'}
                    maxLength={f.maxLength}
                    placeholder={f.placeholder}
                    inputMode={f.type === 'tel' ? 'tel' : undefined}
                    value={form[f.key] ?? ''}
                    onChange={(e) => setForm({ ...form, [f.key]: f.mask ? f.mask(e.target.value) : e.target.value })}
                  />
                </label>
              ))}
            </div>
            <div className="wa-actions">
              <button type="button" className="wa-btn wa-btn-primary" disabled={saving} onClick={() => void saveData()}>
                {saving ? 'Salvando…' : 'Salvar dados'}
              </button>
            </div>
          </div>
        </Section>

        <Section id="acesso" title="Acesso ao painel da loja" note="endereço, logins e senha temporária">
          <StoreAccessPanel store={store} onAction={loadAudit} />
        </Section>

        <Section id="cobranca" title="Cobrança" note={store.lastPaymentAt ? `último pagamento ${formatBillingDay(store.lastPaymentAt)}` : undefined}>
          {(store.trialDeniedReason || store.repeatSuspect) && (
            <p className="wa-form-section text-sm" role="note">
              {store.trialDeniedReason ? (
                <>
                  <strong className="wa-text-warn">Teste repetido:</strong> o{' '}
                  {store.trialDeniedReason === 'document' ? 'documento' : store.trialDeniedReason === 'phone' ? 'WhatsApp' : 'e-mail'} do
                  cadastro já tinha usado o Teste Grátis, então a loja nasceu no plano pago.{' '}
                  {store.trialDeniedFrom && (
                    <Link href={`/admin/lojas/${store.trialDeniedFrom}`} className="font-semibold hover:underline">Ver a loja anterior</Link>
                  )}{' '}
                  <span className="text-[var(--text-muted)]">(se ela foi excluída, o link não abre). Para dar o teste mesmo assim, aplique &quot;Teste Grátis&quot; em Plano por volume.</span>
                </>
              ) : (
                <>
                  <strong>Possível repetição de teste:</strong>{' '}
                  <span className="text-[var(--text-muted)]">mesmo endereço ou IP de outro cadastro recente. O teste foi mantido; confira se é a mesma pessoa.</span>
                </>
              )}
            </p>
          )}
          <BillingPanel key={`billing-${store.id}`} store={store} onChanged={changed} showBlock={false} />
        </Section>

        <Section id="indicacoes" title="Indicações" note="indique e ganhe: 1 mês grátis quando a indicada paga">
          <StoreReferralsPanel key={`referrals-${store.id}`} storeId={store.id} onRewarded={() => void load()} />
        </Section>

        <Section id="segmento" title="Segmento" note={`atual: ${segmentLabel(store.segment)}`}>
          <SegmentPanel key={`segment-${segmentKey}`} store={store} onChanged={changed} onDone={() => setSegmentKey((k) => k + 1)} />
        </Section>

        {typeof store.storeId === 'number' && store.storeId > 0 && (
          <Section id="card" title="Exibição e card dos produtos" note="navegação e modelo usados no cardápio">
            <AppearancePanel store={store} />
          </Section>
        )}

        <Section id="usuarios" title="Usuários da loja">
          {hasStoreId ? (
            <StoreUsersPanel platformId={store.id} panelUrl={adminUrl} onAction={loadAudit} />
          ) : (
            <p className="text-sm text-[var(--text-muted)]">Loja sem vínculo (StoreId) — não há usuários para gerenciar.</p>
          )}
        </Section>

        <Section id="logo" title="Logo" note={isDefaultLogo ? 'logo padrão (gerado pela plataforma)' : store.logoUrl ? 'logo enviado' : 'sem logo'}>
          <div className="wa-form-section flex flex-wrap items-center gap-4">
            {logo ? <img src={logo} alt={`Logo de ${store.name}`} className="wa-detail-logo is-large" /> : <span className="text-sm text-[var(--text-muted)]">Nenhum logo.</span>}
            <label className="wa-btn wa-btn-ghost cursor-pointer">
              {logoBusy ? 'Enviando…' : 'Enviar logo próprio'}
              <input type="file" accept="image/png,image/jpeg,image/webp" className="sr-only" disabled={logoBusy} onChange={(e) => void sendLogo(e.target.files?.[0])} />
            </label>
          </div>
        </Section>

        <Section id="historico" title="Histórico" note="ações da plataforma e rotinas automáticas">
          <AuditTimeline entries={audit} />
        </Section>

        <Section id="risco" title="Zona de risco">
          <div className="wa-form-section">
            <div className="wa-row">
              <span>
                <strong className="block">{store.active ? 'Bloquear loja' : 'Desbloquear loja'}</strong>
                <span className="text-xs text-[var(--text-muted)]">
                  {store.active ? 'Tira o cardápio do ar e recusa pedidos até o desbloqueio.' : 'Volta a publicar o cardápio e aceitar pedidos.'}
                </span>
              </span>
              <button type="button" className={`wa-btn wa-btn-ghost ${store.active ? 'wa-btn-danger' : ''}`} onClick={() => void toggleBlock()}>
                {store.active ? 'Bloquear' : 'Desbloquear'}
              </button>
            </div>
            <div className="wa-row">
              <span>
                <strong className="block">Ferramentas</strong>
                <span className="text-xs text-[var(--text-muted)]">Comparar, backup e sincronização com o ambiente remoto.</span>
              </span>
              <button type="button" className="wa-btn wa-btn-ghost" disabled={!hasStoreId} onClick={() => setTools(true)}>
                Abrir ferramentas
              </button>
            </div>
            <div className="wa-row">
              <span>
                <strong className="block">Excluir loja</strong>
                <span className="text-xs text-[var(--text-muted)]">
                  Desativa a loja (cardápio fora do ar) e mantém os dados. As imagens são apagadas após 30 dias; dá para desfazer com “Desbloquear” até lá.
                </span>
              </span>
              <button type="button" className="wa-btn wa-btn-ghost wa-btn-danger" disabled={store.storeId === 1} onClick={() => void removeFromPlatform()}>
                Excluir
              </button>
            </div>
            <div className="wa-row">
              <span>
                <strong className="block">Excluir definitivamente</strong>
                <span className="text-xs text-[var(--text-muted)]">
                  {store.active
                    ? 'Disponível depois de excluir ou bloquear a loja. Apaga de vez cardápio, pedidos, usuários e imagens e libera o endereço.'
                    : 'Apaga de vez cardápio, pedidos, usuários, imagens e a cobrança, e libera o endereço da loja. Não tem como desfazer.'}
                </span>
              </span>
              <button
                type="button"
                className="wa-btn wa-btn-ghost wa-btn-danger"
                disabled={store.storeId === 1 || store.active}
                title={store.active ? 'Exclua ou bloqueie a loja primeiro' : undefined}
                onClick={() => void purgeStore()}
              >
                Excluir de vez
              </button>
            </div>
          </div>
        </Section>
      </div>

      {tools && hasStoreId && (
        <StoreToolsDialog storeId={store.storeId as number} storeName={store.name} onClose={() => setTools(false)} />
      )}
    </AdminShell>
  )
}
