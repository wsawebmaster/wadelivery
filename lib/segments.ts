/** Segmentos aceitos pela plataforma (mesma lista e cor principal de SegmentPalettes no catalog-api). */
const SEGMENT_LIST = [
  { value: 'lanchonete', label: 'Lanchonete', color: '#ea580c' },
  { value: 'hamburgueria', label: 'Hamburgueria', color: '#dc2626' },
  { value: 'pizzaria', label: 'Pizzaria', color: '#b91c1c' },
  { value: 'marmitaria', label: 'Marmitaria', color: '#15803d' },
  { value: 'acai', label: 'Açaí', color: '#7e22ce' },
  { value: 'salgaderia', label: 'Salgaderia', color: '#b45309' },
  { value: 'confeitaria', label: 'Confeitaria', color: '#db2777' },
  { value: 'acougue', label: 'Açougue', color: '#9f1239' },
  { value: 'gas', label: 'Gás e água', color: '#0369a1' },
  { value: 'japones', label: 'Japonês', color: '#be123c' },
  { value: 'pastelaria', label: 'Pastelaria', color: '#a16207' },
  { value: 'esfiharia', label: 'Esfiharia', color: '#c2410c' },
  { value: 'adega', label: 'Adega', color: '#7f1d1d' },
  { value: 'padaria', label: 'Padaria', color: '#78350f' },
] as const

export type StoreSegment = (typeof SEGMENT_LIST)[number]['value']

/** Segmento padrão dos formulários quando nada foi escolhido. */
export const DEFAULT_STORE_SEGMENT: StoreSegment = 'lanchonete'

/** Lista exibida nos formulários: em ordem alfabética pelo nome (sem considerar acentos). */
export const STORE_SEGMENTS: ReadonlyArray<(typeof SEGMENT_LIST)[number]> = [...SEGMENT_LIST].sort((a, b) =>
  a.label.localeCompare(b.label, 'pt-BR', { sensitivity: 'base' }),
)

const DEFAULT_COLOR = '#1f6feb'

/**
 * Emoji do ícone padrão da loja (favicon/atalho) por segmento; sem segmento (Fabin) fica 🍔.
 * Mesma lista em apps/storefront (SEGMENT_ICON_EMOJI) e apps/admin (WELCOME_BY_SEGMENT).
 */
const SEGMENT_EMOJI: Record<string, string> = {
  lanchonete: '🍔', hamburgueria: '🍔', pizzaria: '🍕', marmitaria: '🍱', acai: '🍧', salgaderia: '🥟',
  confeitaria: '🎂', acougue: '🥩', gas: '🔥', japones: '🍣', pastelaria: '🥟', esfiharia: '🫓',
  adega: '🍺', padaria: '🥖',
}
export const DEFAULT_SEGMENT_EMOJI = '🍔'

export function segmentEmoji(value?: string | null): string {
  return SEGMENT_EMOJI[normalizeSegment(value)] ?? DEFAULT_SEGMENT_EMOJI
}

/** Nomes antigos (o Açaí já se chamou "assai"): o histórico guarda o nome usado na época. */
const SEGMENT_ALIASES: Record<string, string> = { assai: 'acai' }

/** Segmento como é gravado: minúsculo, sem espaços e com nomes antigos convertidos (mesma regra do catalog-api). */
export function normalizeSegment(value?: string | null): string {
  const key = String(value || '').trim().toLowerCase()
  return SEGMENT_ALIASES[key] ?? key
}

export function segmentLabel(value?: string | null): string {
  const key = normalizeSegment(value)
  return STORE_SEGMENTS.find((s) => s.value === key)?.label ?? (value ? String(value) : 'Sem segmento')
}

export function segmentColor(value?: string | null): string {
  const key = normalizeSegment(value)
  return STORE_SEGMENTS.find((s) => s.value === key)?.color ?? DEFAULT_COLOR
}
