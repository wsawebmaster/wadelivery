import type { SeasonalChoices } from '@/lib/seasonal'

/** Etiqueta do cache do Next com a escolha do Dev (limpa por /api/revalidate/seasonal). */
export const SEASONAL_CACHE_TAG = 'site-seasonal'

export function serverApiBase(): string {
  return (process.env.API_BASE_URL || process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5100').replace(/\/$/, '')
}

const asBool = (value: unknown): boolean | null => (typeof value === 'boolean' ? value : null)

/**
 * Escolhas do painel Dev para os temas sazonais. Lê GET /api/v1/site/seasonal (público, só leitura)
 * quando a landing é gerada: no build e quando o painel Dev salva (regeneração sob demanda).
 * O visitante nunca espera. Qualquer falha (API fora do ar, backend antigo sem a rota, demora
 * acima de 3 s) devolve "automático" nos dois temas. Quem resolve a data é o navegador
 * (useSeasonalTheme), para a landing estática trocar de tema sozinha no dia certo.
 */
export async function fetchSeasonalChoices(): Promise<SeasonalChoices> {
  let saved: { christmas?: unknown; newYear?: unknown } = {}
  try {
    const res = await fetch(`${serverApiBase()}/api/v1/site/seasonal`, {
      cache: 'force-cache',
      next: { tags: [SEASONAL_CACHE_TAG] },
      signal: AbortSignal.timeout(3000),
    })
    if (res.ok) saved = (await res.json()) as typeof saved
  } catch {
    // Automático pela data.
  }
  return { christmas: asBool(saved.christmas), newYear: asBool(saved.newYear) }
}
