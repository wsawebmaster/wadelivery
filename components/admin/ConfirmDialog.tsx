'use client'

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'

export interface ConfirmOptions {
  title: string
  message?: ReactNode
  confirmLabel?: string
  cancelLabel?: string
  /** Ação destrutiva: botão vermelho e foco inicial em "Cancelar". */
  danger?: boolean
  /** Campo opcional (motivo, confirmação digitada…). */
  input?: {
    label: string
    placeholder?: string
    /** Exige exatamente este texto (ex.: nome da loja) para liberar o botão. */
    mustEqual?: string
  }
}

interface Pending extends ConfirmOptions {
  resolve: (value: string | null) => void
}

/**
 * Confirmação em modal no lugar de window.confirm/prompt.
 * `ask` resolve null ao cancelar, ou o texto digitado ('' sem campo) ao confirmar.
 *
 *   const { ask, dialog } = useConfirmDialog()
 *   if ((await ask({ title: 'Bloquear loja?', danger: true })) === null) return
 *   …
 *   return <>{…}{dialog}</>
 */
export function useConfirmDialog() {
  const [pending, setPending] = useState<Pending | null>(null)

  const ask = useCallback(
    (options: ConfirmOptions) => new Promise<string | null>((resolve) => setPending({ ...options, resolve })),
    [],
  )

  const close = useCallback(
    (value: string | null) => {
      pending?.resolve(value)
      setPending(null)
    },
    [pending],
  )

  const dialog = pending ? <ConfirmModal key={pending.title} options={pending} onClose={close} /> : null
  return { ask, dialog }
}

function ConfirmModal({ options, onClose }: { options: Pending; onClose: (value: string | null) => void }) {
  const { title, message, confirmLabel = 'Confirmar', cancelLabel = 'Cancelar', danger = false, input } = options
  const [text, setText] = useState('')
  const inputRef = useRef<HTMLInputElement>(null)
  const cancelRef = useRef<HTMLButtonElement>(null)
  const confirmRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    ;(input ? inputRef.current : danger ? cancelRef.current : confirmRef.current)?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      // Só esta modal fecha (um diálogo aberto por baixo continua).
      e.stopImmediatePropagation()
      onClose(null)
    }
    window.addEventListener('keydown', onKey, true)
    return () => {
      window.removeEventListener('keydown', onKey, true)
      previous?.focus()
    }
  }, [danger, input, onClose])

  const blocked = Boolean(input?.mustEqual) && text.trim() !== input?.mustEqual?.trim()

  return (
    <div
      className="fixed inset-0 z-[60] flex items-center justify-center bg-black/70 p-3 sm:p-6"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose(null)
      }}
    >
      <form
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="confirm-dialog-title"
        className="wa-card wa-dialog w-full max-w-md shadow-2xl"
        onSubmit={(e) => {
          e.preventDefault()
          if (!blocked) onClose(text.trim())
        }}
      >
        <h2 id="confirm-dialog-title" className="text-lg font-semibold">
          {title}
        </h2>
        {message && <div className="mt-2 space-y-2 text-sm text-[var(--text-muted)]">{message}</div>}
        {input && (
          <label className="wa-field mt-3">
            <span className="wa-label">{input.label}</span>
            <input
              ref={inputRef}
              className="wa-input"
              value={text}
              placeholder={input.placeholder}
              maxLength={200}
              onChange={(e) => setText(e.target.value)}
            />
          </label>
        )}
        <div className="wa-actions mt-4 justify-end">
          <button ref={cancelRef} type="button" className="wa-btn wa-btn-ghost" onClick={() => onClose(null)}>
            {cancelLabel}
          </button>
          <button
            ref={confirmRef}
            type="submit"
            disabled={blocked}
            className={`wa-btn ${danger ? 'wa-btn-danger-solid' : 'wa-btn-primary'}`}
          >
            {confirmLabel}
          </button>
        </div>
      </form>
    </div>
  )
}
