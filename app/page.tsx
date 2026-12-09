import { LandingClient } from '@/components/LandingClient'
import { fetchChristmasEnabled } from '@/lib/seasonal-server'

// 100% estática: gerada no build e de novo só quando o painel Dev muda o Natal
// (/admin/site → POST /api/revalidate/seasonal). Nenhuma visita espera por consulta à API.
export const dynamic = 'force-static'

export default async function Home() {
  const christmas = await fetchChristmasEnabled()
  return <LandingClient christmas={christmas} />
}
