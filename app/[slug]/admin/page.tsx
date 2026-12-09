import type { Metadata } from 'next'
import { headers } from 'next/headers'
import { notFound } from 'next/navigation'
import { browserApiBase, hostnameFromHostHeader } from '@/lib/api-base'
import StoreAdminFrame from '@/components/admin/StoreAdminFrame'
import { resolvePublicTenant } from '@/lib/public-tenant'
import { RESERVED_SLUGS } from '@/lib/tenant-hosts'
import { segmentEmoji } from '@/lib/segments'
import { emojiIconDataUri } from '@/lib/storefront-ssr'

export const dynamicParams = true

interface PageProps {
  params: Promise<{ slug: string }>
}

/** Endereço do ícone da loja visível ao navegador (localhost da API vira o host da página no celular). */
async function storeIconHref(iconUrl: string | null): Promise<string | null> {
  const raw = (iconUrl || '').trim()
  if (!raw) return null
  if (/^https?:\/\//i.test(raw)) return raw
  if (!raw.startsWith('/uploads/')) return null
  const configured = process.env.NEXT_PUBLIC_API_BASE_URL || process.env.API_BASE_URL || 'http://localhost:5100'
  const h = await headers()
  const base = browserApiBase(configured, hostnameFromHostHeader(h.get('x-forwarded-host') || h.get('host')))
  return `${base}${raw}`
}

export async function generateMetadata({ params }: PageProps): Promise<Metadata> {
  const { slug } = await params
  const lookup = await resolvePublicTenant(slug)
  const icon = lookup.status === 'found' ? await storeIconHref(lookup.tenant.iconUrl) : null
  return {
    title: lookup.status === 'found' ? `Painel — ${lookup.tenant.name}` : 'Painel da loja — WaDelivery',
    robots: { index: false, follow: false },
    // Ícone da loja na aba do painel; o painel atualiza ao vivo quando o ícone muda.
    // Sem ícone próprio, o emoji do segmento (o mesmo que o painel aplica ao carregar).
    ...(icon
      ? { icons: { icon: [{ url: icon }], apple: [{ url: icon }] } }
      : lookup.status === 'found'
        ? { icons: { icon: [{ url: emojiIconDataUri(segmentEmoji(lookup.tenant.segment)), type: 'image/svg+xml' }] } }
        : {}),
  }
}

/** Painel do proprietário da loja: /{slug}/admin. A plataforma (todas as lojas) fica em /admin. */
export default async function StoreAdminPage({ params }: PageProps) {
  const { slug } = await params
  if (RESERVED_SLUGS.includes(slug.toLowerCase())) notFound()

  const lookup = await resolvePublicTenant(slug)
  if (lookup.status === 'not-found') notFound()
  if (lookup.status !== 'found') {
    return (
      <main className="tenant-api-error" role="alert">
        <h1>Não foi possível carregar o painel</h1>
        <p>A API está indisponível no momento. Tente novamente em instantes.</p>
        <a href={`/${encodeURIComponent(slug)}/admin`}>Tentar novamente</a>
      </main>
    )
  }

  return <StoreAdminFrame slug={lookup.tenant.slug} storeName={lookup.tenant.name} />
}
