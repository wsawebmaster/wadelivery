import { NextRequest, NextResponse } from 'next/server'

export const dynamic = 'force-dynamic'

/**
 * Localização aproximada do visitante da landing (aba Marketing do painel Dev), sem pedir permissão:
 * a Vercel já calcula país, estado e cidade pelo IP e entrega em cabeçalhos. Nada é gravado aqui; o
 * navegador repassa os três valores ao contador (que só soma por dia). Fora da Vercel (local) vem vazio.
 */
export function GET(request: NextRequest) {
  const read = (name: string) => {
    const raw = request.headers.get(name)
    if (!raw) return null
    try {
      return decodeURIComponent(raw).slice(0, 60)
    } catch {
      return null
    }
  }
  return NextResponse.json(
    {
      country: read('x-vercel-ip-country'),
      region: read('x-vercel-ip-country-region'),
      city: read('x-vercel-ip-city'),
    },
    { headers: { 'Cache-Control': 'private, no-store' } },
  )
}
