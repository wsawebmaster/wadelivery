/**
 * Planos da plataforma. Mesma tabela de `PlanCatalog` no catalog-api (ids, limites e preços): ao
 * mudar um plano, atualize os dois. Todos os recursos estão em todos os planos.
 *
 * - Teste Grátis (id `starter`): 15 dias ou 30 pedidos, o que vier primeiro. Depois a loja passa
 *   para o Essencial (mensalidade pendente), a menos que já tenha escolhido outro plano.
 * - Planos pagos: limite de pedidos por mês; passar do limite só gera aviso (nenhum pedido é recusado).
 */
export interface StorePlan {
  id: 'starter' | 'essencial' | 'crescimento' | 'pro'
  name: string
  /** Pagos: pedidos por mês (mês-calendário). Teste Grátis: pedidos durante o teste. null = sem limite. */
  orderLimit: number | null
  /** Mensalidade em reais. */
  monthlyFee: number
  /** Só no Teste Grátis: duração em dias. */
  trialDays?: number
  tagline: string
  /** Recursos inclusos (tabela oficial). */
  includes: string
  highlight?: boolean
}

export const TRIAL_DAYS = 15
export const TRIAL_ORDER_LIMIT = 30

export const STORE_PLANS: StorePlan[] = [
  { id: 'starter', name: 'Teste Grátis', orderLimit: TRIAL_ORDER_LIMIT, monthlyFee: 0, trialDays: TRIAL_DAYS, tagline: 'Para testar na prática antes de decidir.', includes: 'Tudo liberado desde o primeiro dia, sem cartão de crédito.' },
  { id: 'essencial', name: 'Essencial', orderLimit: 80, monthlyFee: 100, tagline: 'Para quem está começando ou vende no fim de semana.', includes: 'Tudo liberado + 0% de comissão + suporte próximo.' },
  { id: 'crescimento', name: 'Crescimento', orderLimit: 200, monthlyFee: 150, tagline: 'Para lanchonetes e hamburguerias ativas que querem sair das taxas dos marketplaces.', includes: 'Tudo liberado + 0% de comissão + suporte próximo.', highlight: true },
  { id: 'pro', name: 'Pro Ilimitado', orderLimit: null, monthlyFee: 230, tagline: 'Para alto volume, sem se preocupar com limite.', includes: 'Tudo liberado + 0% de comissão + suporte próximo.' },
]

export const FREE_PLAN = STORE_PLANS[0]
/** Plano em que a loja entra quando o teste termina sem outra escolha. */
export const AFTER_TRIAL_PLAN = STORE_PLANS[1]

export function findPlan(id?: string | null): StorePlan | undefined {
  const key = String(id || '').trim().toLowerCase()
  return STORE_PLANS.find((p) => p.id === key)
}

export function isTrialPlan(plan?: StorePlan | null): boolean {
  return plan?.trialDays != null
}

export function planLimitLabel(plan: StorePlan): string {
  if (isTrialPlan(plan)) return `${plan.trialDays} dias ou ${plan.orderLimit} pedidos (o que vier primeiro)`
  return plan.orderLimit == null ? `Acima de ${STORE_PLANS[2].orderLimit} pedidos por mês, sem limite` : `Até ${plan.orderLimit} pedidos por mês`
}

export function planPriceLabel(plan: StorePlan): string {
  return plan.monthlyFee === 0
    ? 'R$ 0'
    : plan.monthlyFee.toLocaleString('pt-BR', { style: 'currency', currency: 'BRL', minimumFractionDigits: 0 })
}
