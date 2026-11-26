'use client'

import type { CSSProperties } from 'react'
import styles from './CardModelPicker.module.css'

/** Modelos de card do cardápio (mesmos valores do catalog-api e do storefront: body.tenant-card-*). */
export const CARD_MODELS = [
  { value: 'moderno', label: 'Moderno', hint: 'Foto 16:10, selo, preço e botão "+ Adicionar" no rodapé. No celular, foto à direita.', isNew: true },
  { value: 'foto-grande', label: 'Foto grande', hint: 'Foto em destaque no topo e texto centralizado.' },
  { value: 'vitrine', label: 'Vitrine', hint: 'Foto de ponta a ponta com o nome sobre ela.' },
  { value: 'lista-horizontal', label: 'Lista horizontal', hint: 'Foto à esquerda, texto e botão ao lado.' },
  { value: 'minimalista', label: 'Minimalista', hint: 'Lista limpa com miniatura à direita.' },
  { value: 'destaque', label: 'Destaque', hint: 'Faixa na cor da loja ao lado do produto.' },
  { value: 'classico', label: 'Clássico', hint: 'Card branco centralizado: foto, botão +, nome, descrição e preço embaixo.' },
] as const

export type CardModel = (typeof CARD_MODELS)[number]['value']

/**
 * Modelos fora da lista de escolha que ainda podem estar gravados em lojas antigas
 * ("Compacto" saiu das opções; o cardápio e a API continuam aceitando).
 */
const LEGACY_CARD_MODEL_LABELS: Record<string, string> = { compacto: 'Compacto' }

/** Nome do modelo de card para exibição (inclui os modelos antigos). */
export function cardModelLabel(value?: string | null): string {
  if (!value) return '—'
  return CARD_MODELS.find((m) => m.value === value)?.label ?? LEGACY_CARD_MODEL_LABELS[value] ?? value
}

export interface CardPreviewColors {
  primary: string
  /** Fundo do card. */
  surface: string
  background: string
  text: string
}

const SAMPLES = [
  { name: 'Rei do Carne & Queijo', description: 'Pão brioche na manteiga, 200g de carne na chapa e dupla camada de queijo derretido.', price: 'R$ 32,90', badge: '👑 Mais pedido', emoji: '🍔' },
  { name: 'Vulcão Cheddar & Bacon', description: 'Hambúrguer artesanal, banho de cheddar cremoso e tiras de bacon crocante.', price: 'R$ 34,90', badge: '', emoji: '🥓' },
]

function radiusFor(buttonStyle: string) {
  if (buttonStyle === 'quadrado') return 4
  if (buttonStyle === 'pilula') return 999
  return 12
}

interface PickerProps {
  value: string
  onChange: (model: CardModel) => void
}

/** Seletor visual do modelo de card (miniatura + nome + descrição curta). */
export function CardModelPicker({ value, onChange }: PickerProps) {
  return (
    <div className={styles.picker} role="radiogroup" aria-label="Modelo de card dos produtos">
      {CARD_MODELS.map((model) => {
        const selected = value === model.value
        return (
          <button
            key={model.value}
            type="button"
            role="radio"
            aria-checked={selected}
            className={`${styles.option} ${selected ? styles.optionSelected : ''}`}
            onClick={() => onChange(model.value)}
          >
            <span className={`${styles.thumb} ${styles[`thumb-${model.value}`]}`} aria-hidden="true">
              <i /><b /><b /><u />
            </span>
            <span className={styles.optionText}>
              <strong>
                {model.label}
                {'isNew' in model && model.isNew && <em className={styles.newTag}>Novo</em>}
              </strong>
              <small>{model.hint}</small>
            </span>
          </button>
        )
      })}
    </div>
  )
}

interface PreviewProps {
  model: string
  colors: CardPreviewColors
  buttonStyle: string
  /** "sem-foto" esconde as fotos (como no cardápio); "com-foto" força. */
  layout: string
}

/** Prévia ao vivo dos cards com o modelo, as cores e o estilo de botão escolhidos. */
export function CardModelPreview({ model, colors, buttonStyle, layout }: PreviewProps) {
  const showPhoto = layout === 'com-foto' || (layout !== 'sem-foto' && model !== 'compacto')
  const vars = {
    '--cp-primary': colors.primary,
    '--cp-surface': colors.surface,
    '--cp-bg': colors.background,
    '--cp-text': colors.text,
    '--cp-radius': `${radiusFor(buttonStyle)}px`,
  } as CSSProperties

  return (
    <div className={styles.previewStage} style={vars} data-model={model}>
      <div className={`${styles.previewGrid} ${styles[`model-${model}`] ?? ''}`}>
        {SAMPLES.map((item) => (
          <article key={item.name} className={styles.card}>
            {showPhoto && (
              <div className={styles.photo} aria-hidden="true">
                <span>{item.emoji}</span>
                {item.badge && <em className={styles.badge}>{item.badge}</em>}
              </div>
            )}
            <div className={styles.body}>
              <strong className={styles.name}>{item.name}</strong>
              <p className={styles.description}>{item.description}</p>
            </div>
            <div className={styles.footer}>
              <div className={styles.price}>
                <small>Valor</small>
                <b>{item.price}</b>
              </div>
              <button type="button" tabIndex={-1} className={styles.add} aria-label={model === 'classico' ? 'Adicionar' : undefined}>
                {model === 'moderno' ? '+ Adicionar' : model === 'classico' ? '+' : 'Adicionar'}
              </button>
            </div>
          </article>
        ))}
      </div>
    </div>
  )
}
