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
          <h2>Comece grátis hoje</h2>
          <p>Monte seu cardápio digital e teste grátis por 15 dias ou 30 pedidos, o que vier primeiro. Depois, planos a partir de R$ 100/mês. Sem cartão de crédito, sem comissão e sem fidelidade.</p>
          <Button size="xl" onClick={onOpenLead}>
            Experimentar gratuitamente
            <span className="btn-arrow" aria-hidden="true">&#8594;</span>
          </Button>
          <small>Cadastro em 2 minutos &#183; Suporte próximo de você</small>
        </Reveal>
      </div>
    </section>
  )
}
