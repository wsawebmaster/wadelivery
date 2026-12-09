/**
 * Ambientação de Natal da landing (faixa no topo, gorro na logo e neve na primeira dobra).
 *
 * Quem decide: o painel Dev (/admin/site, chave landing.christmas no catalog-api). Sem escolha
 * gravada — ou com a API fora do ar — vale o padrão do site: ligado, a não ser que o build tenha
 * NEXT_PUBLIC_CHRISTMAS_THEME=false.
 *
 * Para remover de vez: apague components/seasonal/, styles/christmas.css, este arquivo,
 * lib/seasonal-server.ts, a busca em app/page.tsx e as linhas marcadas com "Natal" em
 * LandingClient, Navbar e Footer (o painel /admin/site pode ficar para os próximos temas).
 */
export const CHRISTMAS_DEFAULT = process.env.NEXT_PUBLIC_CHRISTMAS_THEME !== 'false'

export const CHRISTMAS_BANNER_TEXT = 'Oferta de Fim de Ano: Comece grátis e entre 2027 com 0% de comissão'

/** Escolha do Dev (true/false) ou, sem escolha (null), o padrão do site. */
export function resolveChristmas(saved: boolean | null | undefined): boolean {
  return typeof saved === 'boolean' ? saved : CHRISTMAS_DEFAULT
}
