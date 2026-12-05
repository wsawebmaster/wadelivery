import { GradientText } from '@/components/ui/GradientText'
import { Button } from '@/components/ui/Button'
import { offer } from '@/lib/landing'
import { Reveal } from './Reveal'
import { PhoneMockup } from './PhoneMockup'

interface HeroProps {
  onOpenLead: () => void
}

export function Hero({ onOpenLead }: HeroProps) {
  return (
    <section className="hero" id="inicio" aria-labelledby="heroTitle">
      <div className="container hero-grid">
        <div className="hero-content">
          <div className="hero-badge">
            <span className="pulse-dot" />
            Cardápio Digital · Mesas QR Code · Balcão e Telefone
          </div>

          <h1 id="heroTitle">
            Receba pedidos prontos no painel e no WhatsApp — com <GradientText>0% de comissão</GradientText>.
          </h1>

          <p className="hero-sub">
            Seu cliente monta o pedido sozinho no cardápio digital e você recebe tudo organizado no painel,
            no WhatsApp e na impressão da cozinha, sem anotar pedido à mão.
          </p>

          <div className="hero-actions">
            <Button size="lg" onClick={onOpenLead}>
              {offer.primaryCta}
              <span className="btn-arrow" aria-hidden="true">&#8594;</span>
            </Button>
            <a href="#como-funciona" className="btn btn-ghost btn-lg">{offer.secondaryCta}</a>
          </div>

          <p className="hero-microcopy">{offer.microcopy}</p>
        </div>

        <Reveal delay={150} className="hero-visual">
          <PhoneMockup />
          <div className="float-card float-card-a" data-reveal-delay="350">
            <span className="float-icon" aria-hidden="true">&#128203;</span>
            <div><strong>Pedido pronto</strong><small>Painel e WhatsApp</small></div>
          </div>
          <div className="float-card float-card-b" data-reveal-delay="500">
            <span className="float-icon" aria-hidden="true">&#128176;</span>
            <div><strong>0% comissão</strong><small>Você fica com tudo</small></div>
          </div>
        </Reveal>
      </div>

      <div className="hero-scroll" aria-hidden="true"><span /></div>
    </section>
  )
}
