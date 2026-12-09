import { resolveChristmas } from '@/lib/seasonal'

/** Etiqueta do cache do Next com a escolha do Dev (limpa por /api/revalidate/seasonal). */
export const SEASONAL_CACHE_TAG = 'site-seasonal'

export function serverApiBase(): string {
  return (process.env.API_BASE_URL || process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5100').replace(/\/$/, '')
}

/**
 * Natal ligado? Lê GET /api/v1/site/seasonal (público, só leitura) quando a landing é gerada:
 * no build e quando o painel Dev salva (regeneração sob demanda). O visitante nunca espera por isso.
 * Qualquer falha — API fora do ar, backend antigo sem a rota, demora acima de 3 s — usa o padrão do site.
 */
export async function fetchChristmasEnabled(): Promise<boolean> {
  try {
    const res = await fetch(`${serverApiBase()}/api/v1/site/seasonal`, {
      cache: 'force-cache',
      next: { tags: [SEASONAL_CACHE_TAG] },
      signal: AbortSignal.timeout(3000),
    })
    if (!res.ok) return resolveChristmas(null)
    const body = (await res.json()) as { christmas?: unknown }
    return resolveChristmas(typeof body.christmas === 'boolean' ? body.christmas : null)
  } catch {
    return resolveChristmas(null)
  }
}
