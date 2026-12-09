import { revalidatePath, revalidateTag } from 'next/cache'
import { NextRequest, NextResponse } from 'next/server'
import { SEASONAL_CACHE_TAG, serverApiBase } from '@/lib/seasonal-server'

export const dynamic = 'force-dynamic'

/**
 * Regenera a landing estática depois que o painel Dev muda o Natal (/admin/site).
 * Sem segredo novo: o painel envia o próprio token e a rota só age se a API aceitar esse token
 * na rota do Dev (GET …/platform-stores/site-seasonal, política PlatformDev). Não grava nada.
 */
export async function POST(request: NextRequest) {
  const authorization = request.headers.get('authorization') || ''
  if (!/^Bearer\s+\S+$/i.test(authorization)) {
    return NextResponse.json({ error: 'Não autorizado.' }, { status: 401 })
  }

  let status = 0
  try {
    const res = await fetch(`${serverApiBase()}/api/v1/admin/platform-stores/site-seasonal`, {
      headers: { Authorization: authorization, Accept: 'application/json' },
      cache: 'no-store',
      signal: AbortSignal.timeout(5000),
    })
    status = res.status
  } catch {
    return NextResponse.json({ error: 'API indisponível.' }, { status: 503 })
  }
  if (status === 401 || status === 403) return NextResponse.json({ error: 'Não autorizado.' }, { status: 401 })
  if (status < 200 || status >= 300) return NextResponse.json({ error: 'API indisponível.' }, { status: 503 })

  revalidateTag(SEASONAL_CACHE_TAG)
  revalidatePath('/')
  return NextResponse.json({ revalidated: true })
}
