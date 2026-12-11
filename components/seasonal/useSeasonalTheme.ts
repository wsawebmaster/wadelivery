'use client'

import { useEffect, useState } from 'react'
import { seasonalThemeFor, type SeasonalChoices, type SeasonalTheme } from '@/lib/seasonal'

/**
 * Tema sazonal na landing estática. Começa com o tema calculado quando a página foi gerada
 * (igual no servidor e na hidratação) e, já no navegador, confere a data de hoje: o modo
 * automático troca sozinho no dia certo sem gerar a página de novo.
 */
export function useSeasonalTheme(choices: SeasonalChoices | undefined, initial: SeasonalTheme | null): SeasonalTheme | null {
  const [theme, setTheme] = useState<SeasonalTheme | null>(initial)
  const known = choices !== undefined
  const christmas = choices?.christmas ?? null
  const newYear = choices?.newYear ?? null

  useEffect(() => {
    if (!known) return
    setTheme(seasonalThemeFor({ christmas, newYear }))
  }, [known, christmas, newYear])

  return theme
}
