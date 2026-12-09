/**
 * Temas sazonais da landing: Natal (faixa, gorro na logo e neve) e Réveillon (faixa, brilho
 * dourado na logo e confete dourado), sempre só na primeira dobra e sem interceptar cliques.
 *
 * Quem decide: o painel Dev (/admin/site, chaves landing.christmas e landing.newyear no catalog-api).
 * Sem escolha gravada — ou com a API fora do ar — vale o padrão do site:
 *   Natal ligado, a não ser NEXT_PUBLIC_CHRISTMAS_THEME=false no build;
 *   Réveillon desligado, a não ser NEXT_PUBLIC_NEWYEAR_THEME=true no build.
 * Com os dois ligados a landing mostra o Réveillon (um tema por vez).
 *
 * Para remover: apague components/seasonal/, styles/seasonal.css, este arquivo, lib/seasonal-server.ts,
 * a busca em app/page.tsx e as linhas marcadas "Tema sazonal" em LandingClient, Navbar e Footer.
 */
export type SeasonalTheme = 'christmas' | 'newyear'

export const CHRISTMAS_DEFAULT = process.env.NEXT_PUBLIC_CHRISTMAS_THEME !== 'false'
export const NEWYEAR_DEFAULT = process.env.NEXT_PUBLIC_NEWYEAR_THEME === 'true'

export const SEASONAL_DEFAULTS: Record<SeasonalTheme, boolean> = {
  christmas: CHRISTMAS_DEFAULT,
  newyear: NEWYEAR_DEFAULT,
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

/** Escolha do Dev (true/false) ou, sem escolha (null), o padrão do site. */
export function resolveSeasonal(theme: SeasonalTheme, saved: boolean | null | undefined): boolean {
  return typeof saved === 'boolean' ? saved : SEASONAL_DEFAULTS[theme]
}

/** Tema exibido: um por vez, o Réveillon tem prioridade sobre o Natal. */
export function pickSeasonalTheme(christmas: boolean, newyear: boolean): SeasonalTheme | null {
  if (newyear) return 'newyear'
  if (christmas) return 'christmas'
  return null
}
