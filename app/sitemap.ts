import type { MetadataRoute } from 'next'
import { externalStoreRedirect } from '@/lib/external-stores'
import { SITE_URL } from '@/lib/site-url'
import { serverApiBase } from '@/lib/seasonal-server'
import { RESERVED_SLUGS } from '@/lib/tenant-hosts'

/** Regenera o sitemap no máximo a cada 1 h (loja nova entra sem novo deploy). */
export const revalidate = 3600

const SLUG_RE = /^[a-z0-9](?:[a-z0-9-]{0,62}[a-z0-9])?$/

type PublicStore = { slug?: unknown; updatedAt?: unknown }

/**
 * Cardápios das lojas ativas: GET /api/v1/site/stores (público, só slug e data). Qualquer falha — API fora do
 * ar, backend antigo sem a rota, demora acima de 5 s — devolve lista vazia e o sitemap segue com as páginas fixas.
 */
async function fetchPublicStores(): Promise<MetadataRoute.Sitemap> {
  try {
    const res = await fetch(`${serverApiBase()}/api/v1/site/stores`, {
      next: { revalidate },
      signal: AbortSignal.timeout(5000),
    })
    if (!res.ok) return []
    const data = (await res.json()) as { items?: PublicStore[] }
    const seen = new Set<string>()
    const entries: MetadataRoute.Sitemap = []
    for (const item of Array.isArray(data.items) ? data.items : []) {
      const slug = typeof item.slug === 'string' ? item.slug.trim().toLowerCase() : ''
      if (!SLUG_RE.test(slug) || RESERVED_SLUGS.includes(slug) || seen.has(slug)) continue
      // Loja que roda fora da plataforma (Fabin com FABIN_PUBLIC_URL): /{slug} só redireciona, não entra.
      if (externalStoreRedirect(`/${slug}`, new URLSearchParams())) continue
      seen.add(slug)
      const updated = typeof item.updatedAt === 'string' ? new Date(item.updatedAt) : null
      entries.push({
        url: `${SITE_URL}/${slug}`,
        lastModified: updated && !Number.isNaN(updated.getTime()) ? updated : undefined,
        changeFrequency: 'daily',
        priority: 0.7,
      })
    }
    return entries
  } catch {
    return []
  }
}

/**
 * /sitemap.xml para o Google: páginas públicas do site + cardápios das lojas ativas. Painéis e login ficam de
 * fora (também no robots); /termos e /privacidade entram quando tiverem o texto oficial (hoje são provisórias).
 */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const lastModified = new Date()
  return [
    { url: `${SITE_URL}/`, lastModified, changeFrequency: 'weekly', priority: 1 },
    { url: `${SITE_URL}/criar-loja`, lastModified, changeFrequency: 'monthly', priority: 0.8 },
    ...(await fetchPublicStores()),
  ]
}
