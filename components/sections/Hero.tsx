import { GradientText } from '@/components/ui/GradientText'
import { Button } from '@/components/ui/Button'
import { Reveal } from './Reveal'
import { CountUp } from './CountUp'
import { PhoneMockup } from './PhoneMockup'

interface HeroProps {
  onOpenLead: () => void
}

export function Hero({ onOpenLead }: HeroProps) {
  return (
    <section className="hero" id="inicio">
      <div className="container hero-grid">
        <div className="hero-content">
          <div className="hero-badge">
            <span className="pulse-dot" />
            Cardápio digital + mesas com QR Code + balcão + telefone
          </div>

          <h1>
            Seu delivery <GradientText>próprio</GradientText>, sem comissão e com controle total
          </h1>

          <p className="hero-sub">
            Cardápio digital no seu nome, controle de mesas com QR Code e garçom, pedidos de balcão e por telefone,
            tudo no mesmo painel. Você deixa de pagar taxas abusivas e passa a mandar nos seus dados, preços e clientes. Teste grátis por 15 dias ou 30 pedidos, sem cartão de crédito.
          </p>

          <div className="hero-actions">
            <Button size="lg" onClick={onOpenLead}>
              Experimentar gratuitamente
              <span className="btn-arrow" aria-hidden="true">&#8594;</span>
            </Button>
            <a href="#planos" className="btn btn-ghost btn-lg">Ver planos</a>
          </div>

          <ul className="hero-trust">
            <li>
              <CountUp target={0} suffix="%" />
              <span className="trust-label">comissão por pedido</span>
            </li>
            <li>
              <CountUp target={2} />
              <span className="trust-label">min para você no ar</span>
            </li>
            <li>
              <CountUp target={1} suffix="&#215;" />
              <span className="trust-label">dono dos seus dados</span>
            </li>
          </ul>
        </div>

        <Reveal delay={150} className="hero-visual">
          <PhoneMockup />
          <div className="float-card float-card-a" data-reveal-delay="350">
            <span className="float-icon">&#128274;</span>
            <div><strong>Novo pedido</strong><small>#1042 — R$ 49,90</small></div>
          </div>
          <div className="float-card float-card-b" data-reveal-delay="500">
            <span className="float-icon">&#128176;</span>
            <div><strong>0% comissão</strong><small>Você fica com tudo</small></div>
          </div>
        </Reveal>
      </div>

      <div className="hero-scroll" aria-hidden="true"><span /></div>
    </section>
  )
}
