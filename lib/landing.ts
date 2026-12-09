/**
 * Conteúdo da landing (`/`): textos curtos das seções, comparativo, reativação e FAQ.
 * Planos ficam em `lib/plans.ts` (espelho de `PlanCatalog` no catalog-api) e não são duplicados aqui.
 * Ao mudar uma funcionalidade citada aqui, confirme que ela existe no produto (AGENTS.md).
 */
import { STORE_PLANS, TRIAL_DAYS, TRIAL_ORDER_LIMIT, planPriceLabel } from './plans'

/* ---------- Links configuráveis (NEXT_PUBLIC_* são embutidas no build) ---------- */

export const landingLinks = {
  signup: '/criar-loja',
  /** Ex.: https://wa.me/5516999999999. Sem valor, o botão flutuante e os links de WhatsApp somem. */
  whatsapp: process.env.NEXT_PUBLIC_WHATSAPP_URL || '',
  terms: '/termos',
  privacy: '/privacidade',
} as const

export const company = {
  name: 'WaDelivery',
  /** CNPJ ou MEI exibido no rodapé. Sem valor, a linha some. */
  document: process.env.NEXT_PUBLIC_COMPANY_DOCUMENT || '',
  /** E-mail de suporte no rodapé e nas páginas legais. Sem valor, a linha some. */
  supportEmail: process.env.NEXT_PUBLIC_SUPPORT_EMAIL || '',
} as const

/* ---------- Vídeo de demonstração (YouTube, carregado só no clique) ---------- */

const youtubeId = (value: string | undefined) => (value && /^[A-Za-z0-9_-]{11}$/.test(value.trim()) ? value.trim() : '')

/**
 * IDs do YouTube (os 11 caracteres depois de `v=` ou de `/shorts/`). `horizontalId` (16:9) no computador e
 * `verticalId` (9:16, Short) no celular; com só um deles, ele vale para todas as telas. Sem nenhum, a seção some.
 */
export const demoVideo = {
  horizontalId: youtubeId(process.env.NEXT_PUBLIC_DEMO_VIDEO_ID),
  verticalId: youtubeId(process.env.NEXT_PUBLIC_DEMO_SHORT_ID),
  posterHorizontal: '/video/demo-16x9.jpg',
  posterVertical: '/video/demo-9x16.jpg',
  eyebrow: 'Veja funcionando',
  title: 'O WaDelivery em',
  titleHighlight: '1\u00a0minuto',
  description: 'Do link do cardápio ao pedido pronto no WhatsApp e no painel, com as telas reais do sistema.',
  playLabel: 'Assistir ao vídeo de demonstração (1 minuto, abre o player do YouTube)',
} as const

/** Link do WhatsApp com mensagem pronta; '' quando `NEXT_PUBLIC_WHATSAPP_URL` não está definida. */
export function whatsappLink(text: string): string {
  if (!landingLinks.whatsapp) return ''
  try {
    const url = new URL(landingLinks.whatsapp)
    url.searchParams.set('text', text)
    return url.toString()
  } catch {
    return landingLinks.whatsapp
  }
}

/* ---------- Navegação ---------- */

export interface NavLink {
  href: `#${string}`
  label: string
}

export const navLinks: NavLink[] = [
  { href: '#como-funciona', label: 'Como funciona' },
  { href: '#canais', label: 'Canais' },
  { href: '#reativacao', label: 'Reativação' },
  { href: '#planos', label: 'Planos' },
  { href: '#faq', label: 'FAQ' },
]

/* ---------- Oferta ---------- */

export const offer = {
  primaryCta: 'Criar meu cardápio grátis',
  secondaryCta: 'Ver como funciona',
  microcopy: `Teste grátis por ${TRIAL_DAYS} dias ou ${TRIAL_ORDER_LIMIT} pedidos · Sem cartão de crédito · Cardápio pronto em minutos`,
} as const

/* ---------- Antes vs. Depois ---------- */

export const beforeAfter = {
  without: [
    'Pedido anotado à mão no WhatsApp',
    'Demora no pico e cliente perdido',
    'Erro de adicional, troco e endereço',
    'Comissão de 12% a 30% por pedido',
    'Cliente ligando para saber do pedido',
  ],
  with: [
    'Cliente monta o pedido sozinho pelo link',
    'Pedido pronto no painel e no WhatsApp',
    'Itens, endereço e pagamento completos',
    '0% de comissão: a venda fica no seu caixa',
    'Status do pedido em tempo real',
  ],
} as const

/* ---------- Como funciona ---------- */

export interface Step {
  title: string
  description: string
}

export const steps: Step[] = [
  { title: 'Cadastre sua loja', description: 'Nome, segmento e visual. O cardápio já nasce com produtos de exemplo para você editar.' },
  { title: 'Compartilhe o link', description: 'No WhatsApp, Instagram, Google e no QR Code das mesas.' },
  { title: 'Receba pedidos prontos', description: 'No painel, no WhatsApp e na impressora da cozinha.' },
]

/* ---------- Canais ---------- */

export interface Channel {
  icon: string
  title: string
  description: string
  points: string[]
}

export const channels: Channel[] = [
  {
    icon: '🛵',
    title: 'Delivery',
    description: 'Cardápio com sua marca. O cliente pede sem baixar aplicativo.',
    points: ['Taxa calculada pelo endereço', 'Repetir o último pedido'],
  },
  {
    icon: '🍽️',
    title: 'Mesas com QR Code + Garçom',
    description: 'O cliente pede pelo QR da mesa ou o garçom lança no painel.',
    points: ['Comanda única por mesa', 'Conta com divisão e gorjeta'],
  },
  {
    icon: '🛒',
    title: 'Balcão',
    description: 'Pedido no caixa em segundos, para consumir no local ou levar.',
    points: ['Mesmo cardápio e preços', 'Comanda impressa na cozinha'],
  },
  {
    icon: '📞',
    title: 'Telefone',
    description: 'Digite parte do número e o histórico do cliente aparece.',
    points: ['Último endereço à mão', '"Repetir pedido" em um toque'],
  },
]

/* ---------- Reativação de clientes ---------- */

export interface ReactivationSegment {
  days: 30 | 60 | 90
  /** Quantidade fictícia, só para a ilustração. */
  sampleCount: number
}

export const reactivation: {
  segments: ReactivationSegment[]
  steps: Step[]
  sampleMessage: string
} = {
  segments: [
    { days: 30, sampleCount: 42 },
    { days: 60, sampleCount: 27 },
    { days: 90, sampleCount: 18 },
  ],
  steps: [
    { title: 'Veja quem sumiu', description: 'O painel lista quem não pede há 30, 60 ou 90 dias.' },
    { title: 'Envie com 1 clique', description: 'O WhatsApp abre com a mensagem pronta, com nome e prato favorito.' },
    { title: 'Venda de novo', description: 'Pedidos recorrentes da base que você já tem, sem pagar anúncio.' },
  ],
  sampleMessage:
    'Oi, Ana! Faz 34 dias que você não pede seu X-Bacon 😋 Bateu saudade? Peça pelo link: wadelivery.com.br/sua-loja',
}

/* ---------- Comparativo ---------- */

export interface ComparisonRow {
  label: string
  us: string
  them: string
}

export const comparisonRows: ComparisonRow[] = [
  { label: 'Comissão por pedido', us: '0%', them: '12% a 30%' },
  { label: 'Custo', us: `Mensalidade fixa a partir de ${planPriceLabel(STORE_PLANS[1])}`, them: 'Cresce a cada venda' },
  { label: 'Dados e contato dos clientes', us: 'Seus', them: 'Ficam com a plataforma' },
  { label: 'Reativar clientes no WhatsApp', us: 'Lista pronta', them: 'Não atende' },
  { label: 'Mesa, balcão e telefone', us: 'No mesmo painel', them: 'Só delivery' },
  { label: 'Marca e preço do cardápio', us: 'Você define', them: 'Regras da plataforma' },
]

/* ---------- FAQ ---------- */

export interface FaqItem {
  question: string
  answer: string
}

export const faqs: FaqItem[] = [
  {
    question: 'Como recebo os pedidos?',
    answer: 'No painel administrativo, no WhatsApp e, se quiser, com impressão automática da comanda ao confirmar.',
  },
  {
    question: 'O cliente precisa baixar aplicativo?',
    answer: 'Não. O cardápio abre direto no navegador pelo link da sua loja.',
  },
  {
    question: 'Como funciona o pagamento?',
    answer: 'O cliente escolhe Pix, cartão ou dinheiro (com troco) no pedido e paga na entrega ou na retirada. Sem intermediário e sem taxa sobre a venda.',
  },
  {
    question: 'Funciona com impressora térmica e calcula o frete?',
    answer: 'Sim. Imprime em impressora térmica (ESC/POS) pelo Chrome ou Edge. O frete é calculado pela distância (taxa por km com mínima e raio máximo) ou como taxa fixa.',
  },
  {
    question: 'E se eu passar do limite de pedidos do plano?',
    answer: 'Seus pedidos não param de chegar. O painel avisa e você ajusta o plano conforme o negócio cresce.',
  },
  {
    question: 'Posso usar junto com iFood ou outros apps?',
    answer: 'Sim. Muitos lojistas usam em paralelo e migram os clientes aos poucos para o canal próprio.',
  },
]
