/** Segmentos aceitos pela plataforma (mesma lista e cor principal de SegmentPalettes no catalog-api). */
export const STORE_SEGMENTS = [
  { value: 'lanchonete', label: 'Lanchonete', color: '#ea580c' },
  { value: 'hamburgueria', label: 'Hamburgueria', color: '#dc2626' },
  { value: 'pizzaria', label: 'Pizzaria', color: '#b91c1c' },
  { value: 'marmitaria', label: 'Marmitaria', color: '#15803d' },
  { value: 'acai', label: 'Açaí', color: '#7e22ce' },
  { value: 'salgaderia', label: 'Salgaderia', color: '#b45309' },
  { value: 'confeitaria', label: 'Confeitaria', color: '#db2777' },
  { value: 'acougue', label: 'Açougue', color: '#9f1239' },
  { value: 'gas', label: 'Gás e água', color: '#0369a1' },
] as const

export type StoreSegment = (typeof STORE_SEGMENTS)[number]['value']

const DEFAULT_COLOR = '#1f6feb'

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
