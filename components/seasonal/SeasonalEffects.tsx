import type { SeasonalTheme } from '@/lib/seasonal'
import { ChristmasSnow } from './ChristmasSnow'
import { NewYearConfetti } from './NewYearConfetti'

/** Efeito de fundo da primeira dobra conforme o tema sazonal (neve no Natal, confete no Réveillon). */
export function SeasonalEffects({ theme }: { theme: SeasonalTheme | null }) {
  if (theme === 'christmas') return <ChristmasSnow />
  if (theme === 'newyear') return <NewYearConfetti />
  return null
}
