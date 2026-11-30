'use client'

import { useEffect, useRef, useState } from 'react'
import { fetchStoreAppearance, updateStoreAppearance, type MenuLayout, type PlatformStore, type StoreAppearance } from '@/lib/admin-api'
import { CardModelPicker, CardModelPreview, cardModelLabel } from '@/components/sections/CardModelPicker'
import pickerStyles from '@/components/sections/CardModelPicker.module.css'

const modelLabel = cardModelLabel

const MENU_LAYOUTS: { value: MenuLayout; label: string; hint: string }[] = [
  { value: 'vertical', label: 'Rolagem vertical', hint: 'Todas as categorias em sequência; as abas levam até cada seção.' },
  { value: 'horizontal', label: 'Carrossel horizontal', hint: 'Uma categoria por vez, deslizando para o lado (como a Fabin).' },
]
const menuLayoutLabel = (value: string) => MENU_LAYOUTS.find((m) => m.value === value)?.label ?? value

/** Modelo de card do cardápio da loja: seletor visual + prévia com as cores da loja (diálogo e página da loja). */
export function AppearancePanel({ store, onDone }: { store: PlatformStore; onDone?: () => void }) {
  const [appearance, setAppearance] = useState<StoreAppearance | null>(null)
  const [model, setModel] = useState('')
  const [layout, setLayout] = useState<MenuLayout>('vertical')
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  useEffect(() => {
    let alive = true
    setLoading(true)
    fetchStoreAppearance(store.id)
      .then((a) => {
        if (!alive) return
        setAppearance(a)
        setModel(a.tipoCard)
        setLayout(a.menuLayout)
      })
      .catch((err) => alive && setError(err instanceof Error ? err.message : 'Não foi possível carregar a aparência.'))
      .finally(() => alive && setLoading(false))
    return () => {
      alive = false
    }
  }, [store.id])

  async function save() {
    if (busy || !appearance) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const cardChanged = appearance.editable && model !== appearance.tipoCard
      const layoutChanged = layout !== appearance.menuLayout
      const updated = await updateStoreAppearance(store.id, {
        ...(cardChanged ? { tipoCard: model } : {}),
        ...(layoutChanged ? { menuLayout: layout } : {}),
      })
      setAppearance(updated)
      setModel(updated.tipoCard)
      setLayout(updated.menuLayout)
      const parts = [
        cardChanged ? `card "${modelLabel(updated.tipoCard)}"` : '',
        layoutChanged ? `exibição "${menuLayoutLabel(updated.menuLayout)}"` : '',
      ].filter(Boolean)
      setMessage(`Salvo: ${parts.join(' e ')}. O cardápio público pode levar até 1 minuto para atualizar.`)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível salvar a aparência.')
    } finally {
      setBusy(false)
    }
  }

  if (loading) return <p className="text-sm text-[var(--text-muted)]">Carregando aparência…</p>
  if (!appearance) return <p className="wa-alert is-error">{error ?? 'Aparência indisponível.'}</p>

  const colors = {
    primary: appearance.corPrimaria || '#1f6feb',
    surface: appearance.corSecundaria || '#ffffff',
    background: appearance.corFundo || '#f3f4f6',
    text: appearance.corTexto || '#2c3e50',
  }

  return (
    <div className="wa-form-section">
      {error && <p className="wa-alert is-error">{error}</p>}
      {message && <p className="wa-alert is-ok">{message}</p>}
      {!appearance.editable && (
        <p className="wa-alert is-warn">Esta loja mantém o visual original do cardápio: o modelo de card não é usado nela. A exibição dos produtos pode ser alterada.</p>
      )}

      <h3 className="text-sm font-semibold">Exibição dos produtos</h3>
      <div className={pickerStyles.picker} role="radiogroup" aria-label="Exibição dos produtos">
        {MENU_LAYOUTS.map((m) => (
          <button
            key={m.value}
            type="button"
            role="radio"
            aria-checked={layout === m.value}
            onClick={() => setLayout(m.value)}
            className={`${pickerStyles.option} ${layout === m.value ? pickerStyles.optionSelected : ''}`}
          >
            <span className={pickerStyles.optionText}>
              <strong>{m.label}</strong>
              <small>{m.hint}</small>
            </span>
          </button>
        ))}
      </div>
      {!appearance.menuLayoutCustom && (
        <p className="text-xs text-[var(--text-faint)]">Esta loja usa a exibição padrão ({menuLayoutLabel(appearance.menuLayout).toLowerCase()}).</p>
      )}

      <h3 className="mt-2 text-sm font-semibold">Modelo do card</h3>

      <p className="text-sm text-[var(--text-muted)]">
        Atual: <strong className="text-[var(--text)]">{modelLabel(appearance.tipoCard)}</strong>. A prévia usa as cores da loja.
      </p>
      <CardModelPicker value={model} onChange={(m) => appearance.editable && setModel(m)} />
      <h3 className="mt-2 text-sm font-semibold">Prévia</h3>
      <CardModelPreview model={model} colors={colors} buttonStyle={appearance.estiloBotao ?? 'arredondado'} layout={appearance.layoutCardapio ?? 'grade'} />

      <div className="wa-actions">
        <button
          type="button"
          className="wa-btn wa-btn-primary"
          disabled={busy || ((!appearance.editable || model === appearance.tipoCard) && layout === appearance.menuLayout)}
          onClick={() => void save()}
        >
          {busy ? 'Salvando…' : 'Salvar aparência'}
        </button>
        {onDone && (
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onDone}>
            {message ? 'Concluir' : 'Cancelar'}
          </button>
        )}
      </div>
    </div>
  )
}

/** Diálogo "Aparência do card" na lista de lojas da plataforma. */
export default function AppearanceDialog({ store, onClose }: { store: PlatformStore; onClose: () => void }) {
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
        aria-labelledby="appearance-title"
        className="wa-card wa-dialog max-h-[92vh] w-full max-w-3xl overflow-y-auto shadow-2xl"
      >
        <header className="flex items-start justify-between gap-4">
          <h2 id="appearance-title" className="text-lg font-semibold">
            Exibição e card dos produtos · {store.name}
          </h2>
          <button ref={closeRef} type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>
            Fechar
          </button>
        </header>
        <AppearancePanel store={store} onDone={onClose} />
      </section>
    </div>
  )
}
