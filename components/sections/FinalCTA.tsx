import { Button } from '@/components/ui/Button'
import { Reveal } from './Reveal'

interface FinalCTAProps {
  onOpenLead: () => void
}

export function FinalCTA({ onOpenLead }: FinalCTAProps) {
  return (
    <section className="section cta-final">
      <div className="container">
        <Reveal className="cta-box">
          <span className="cta-emoji" aria-hidden="true">&#127881;</span>
          <h2>Pronto para receber pedidos sem complicação?</h2>
          <p>Monte seu cardápio digital e comece a receber pedidos já prontos no painel administrativo e no WhatsApp. Teste grátis por 15 dias ou 30 pedidos, sem cartão de crédito, sem comissão e sem fidelidade.</p>
          <Button size="xl" onClick={onOpenLead}>
            Criar meu cardápio grátis
            <span className="btn-arrow" aria-hidden="true">&#8594;</span>
          </Button>
          <small>Cadastro rápido &#183; Sem cartão de crédito &#183; 0% de comissão</small>
        </Reveal>
      </div>
    </section>
  )
}
