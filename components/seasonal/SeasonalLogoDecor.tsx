import type { SeasonalTheme } from '@/lib/seasonal'
import { ChristmasHat } from './ChristmasHat'
import { NewYearSparkle } from './NewYearSparkle'

/** Enfeite do ícone da marca (cabeçalho e rodapé) conforme o tema sazonal. */
export function SeasonalLogoDecor({ theme }: { theme: SeasonalTheme | null }) {
  if (theme === 'christmas') return <ChristmasHat />
  if (theme === 'newyear') return <NewYearSparkle />
  return null
}
