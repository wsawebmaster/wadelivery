import { Button } from '@/components/ui/Button'
import { offer } from '@/lib/landing'
import { Reveal } from './Reveal'

interface FinalCTAProps {
  onOpenLead: () => void
}

export function FinalCTA({ onOpenLead }: FinalCTAProps) {
  return (
    <section className="section cta-final" aria-labelledby="finalCtaTitle">
      <div className="container">
        <Reveal className="cta-box">
          <span className="cta-emoji" aria-hidden="true">&#127881;</span>
          <h2 id="finalCtaTitle">Seu cardápio no ar hoje, sem comissão</h2>
          <p>Cadastre a loja, compartilhe o link e receba o primeiro pedido pronto no painel.</p>
          <Button size="xl" onClick={onOpenLead}>
            {offer.primaryCta}
            <span className="btn-arrow" aria-hidden="true">&#8594;</span>
          </Button>
          <small>{offer.microcopy}</small>
        </Reveal>
      </div>
    </section>
  )
}
