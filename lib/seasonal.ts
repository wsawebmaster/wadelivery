/**
 * Temas sazonais da landing: Natal (faixa, gorro na logo e neve) e Réveillon (faixa, brilho
 * dourado na logo e confete dourado), sempre só na primeira dobra e sem interceptar cliques.
 *
 * Quem decide: o painel Dev (/admin/site, chaves landing.christmas e landing.newyear no catalog-api).
 * Sem escolha gravada (ou com a API fora do ar) vale o modo automático, pela data em São Paulo:
 *   Natal de 1º a 25 de dezembro; Réveillon de 26 de dezembro a 1º de janeiro.
 * A landing é estática: ela recebe só as escolhas gravadas e o navegador resolve a data
 * (useSeasonalTheme), então o tema troca sozinho no dia certo sem gerar a página de novo.
 * Com os dois ligados a landing mostra o Réveillon (um tema por vez).
 *
 * Para remover: apague components/seasonal/, styles/seasonal.css, este arquivo, lib/seasonal-server.ts,
 * a busca em app/page.tsx e as linhas marcadas "Tema sazonal" em LandingClient, Navbar e Footer.
 */
export type SeasonalTheme = 'christmas' | 'newyear'

/** Escolhas gravadas no painel: true/false ou null (automático pela data). */
export type SeasonalChoices = { christmas: boolean | null; newYear: boolean | null }

export const SEASONAL_WINDOWS: Record<SeasonalTheme, string> = {
  christmas: '1º a 25 de dezembro',
  newyear: '26 de dezembro a 1º de janeiro',
}

/** Mês (1–12) e dia de hoje no fuso de São Paulo. */
function todayInSaoPaulo(now: Date) {
  const parts = new Intl.DateTimeFormat('en-US', { timeZone: 'America/Sao_Paulo', month: 'numeric', day: 'numeric' }).formatToParts(now)
  const get = (type: string) => Number(parts.find((p) => p.type === type)?.value ?? 0)
  return { month: get('month'), day: get('day') }
}

/** O tema está no período automático na data informada? */
export function inSeasonalWindow(theme: SeasonalTheme, now = new Date()): boolean {
  const { month, day } = todayInSaoPaulo(now)
  if (theme === 'christmas') return month === 12 && day <= 25
  return (month === 12 && day >= 26) || (month === 1 && day === 1)
}

export const SEASONAL_LABELS: Record<SeasonalTheme, string> = {
  christmas: 'Natal',
  newyear: 'Réveillon',
}

/** Faixa do topo de cada tema (só funcionalidades que existem: teste grátis e 0% de comissão). */
export const SEASONAL_BANNERS: Record<SeasonalTheme, { emoji: string; text: string; label: string; storageKey: string }> = {
  christmas: {
    emoji: '🎄',
    text: 'Oferta de Fim de Ano: Comece grátis e entre 2027 com 0% de comissão',
    label: 'Oferta de fim de ano',
    storageKey: 'wa-xmas-banner-closed',
  },
  newyear: {
    emoji: '🥂',
    text: 'Feliz 2027! Comece o ano vendendo com 0% de comissão — teste grátis',
    label: 'Mensagem de Ano-Novo',
    storageKey: 'wa-newyear-banner-closed',
  },
}

/** Escolha do Dev (true/false) ou, sem escolha (null), o modo automático pela data. */
export function resolveSeasonal(theme: SeasonalTheme, saved: boolean | null | undefined, now = new Date()): boolean {
  return typeof saved === 'boolean' ? saved : inSeasonalWindow(theme, now)
}

/** Tema exibido: um por vez, o Réveillon tem prioridade sobre o Natal. */
export function pickSeasonalTheme(christmas: boolean, newyear: boolean): SeasonalTheme | null {
  if (newyear) return 'newyear'
  if (christmas) return 'christmas'
  return null
}

/** Tema que vale agora para as escolhas gravadas. */
export function seasonalThemeFor(choices: SeasonalChoices, now = new Date()): SeasonalTheme | null {
  return pickSeasonalTheme(resolveSeasonal('christmas', choices.christmas, now), resolveSeasonal('newyear', choices.newYear, now))
}
