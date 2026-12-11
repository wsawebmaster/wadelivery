import { LandingClient } from '@/components/LandingClient'
import { fetchSeasonalChoices } from '@/lib/seasonal-server'
import { seasonalThemeFor } from '@/lib/seasonal'

// 100% estática: gerada no build e de novo só quando o painel Dev muda um tema sazonal
// (/admin/site → POST /api/revalidate/seasonal). Nenhuma visita espera por consulta à API.
// O tema sazonal vem pronto para a data da geração e o navegador confere a data de hoje
// (useSeasonalTheme), então o automático troca sozinho no dia certo.
export const dynamic = 'force-static'

export default async function Home() {
  const choices = await fetchSeasonalChoices()
  return <LandingClient seasonalChoices={choices} seasonal={seasonalThemeFor(choices)} />
}
