import { LandingClient } from '@/components/LandingClient'
import { fetchSeasonalTheme } from '@/lib/seasonal-server'

// 100% estática: gerada no build e de novo só quando o painel Dev muda um tema sazonal
// (/admin/site → POST /api/revalidate/seasonal). Nenhuma visita espera por consulta à API.
export const dynamic = 'force-static'

export default async function Home() {
  const seasonal = await fetchSeasonalTheme()
  return <LandingClient seasonal={seasonal} />
}
