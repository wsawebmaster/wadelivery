/**
 * Etapas do checklist "Complete sua loja" do painel do lojista, na mesma ordem e com os mesmos ids
 * de `apps/admin/app.js` (onboardingItems) e de `OnboardingProgress.Steps` no catalog-api.
 * Ao mudar uma etapa, atualize os três lugares.
 */
export const ONBOARDING_PHASES = [
  { id: 'sell', title: 'Pronto para vender' },
  { id: 'menu', title: 'Cardápio' },
  { id: 'brand', title: 'Sua cara' },
  { id: 'first', title: 'Primeiro pedido' },
] as const

export const ONBOARDING_STEPS: { id: string; phase: (typeof ONBOARDING_PHASES)[number]['id']; label: string }[] = [
  { id: 'map', phase: 'sell', label: 'Localizar o endereço no mapa' },
  { id: 'delivery', phase: 'sell', label: 'Configurar a taxa de entrega' },
  { id: 'hours', phase: 'sell', label: 'Revisar o horário' },
  { id: 'pix', phase: 'sell', label: 'Cadastrar a chave Pix' },
  { id: 'samples', phase: 'menu', label: 'Revisar os produtos de exemplo' },
  { id: 'example', phase: 'menu', label: 'Cadastrar produtos próprios' },
  { id: 'photos', phase: 'menu', label: 'Produtos com foto' },
  { id: 'logo', phase: 'brand', label: 'Enviar o logo' },
  { id: 'alerts', phase: 'first', label: 'Ativar alertas de pedido' },
  { id: 'testorder', phase: 'first', label: 'Pedido de teste' },
  { id: 'share', phase: 'first', label: 'Divulgar o link' },
]

export function onboardingStepLabel(id: string | null | undefined): string {
  return ONBOARDING_STEPS.find((s) => s.id === id)?.label ?? (id || '—')
}
