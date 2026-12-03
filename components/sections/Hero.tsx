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
            Cardápio digital + pedidos no painel e no WhatsApp + mesas com QR Code + balcão + telefone
          </div>

          <h1>
            Receba pedidos <GradientText>prontos</GradientText> no painel e no WhatsApp
          </h1>

          <p className="hero-sub">
            Pare de perder tempo anotando pedido no WhatsApp. Com o WaDelivery, o cliente monta o pedido
            sozinho no seu cardápio digital e você recebe tudo pronto e organizado no painel administrativo
            e no WhatsApp — com 0% de comissão e controle total dos seus clientes.
          </p>

          <div className="hero-actions">
            <Button size="lg" onClick={onOpenLead}>
              Criar meu cardápio grátis
              <span className="btn-arrow" aria-hidden="true">&#8594;</span>
            </Button>
            <a href="#como-funciona" className="btn btn-ghost btn-lg">Ver como funciona</a>
          </div>

          <p className="hero-microcopy">Teste grátis por 15 dias ou 30 pedidos · Sem cartão de crédito · Sem comissão</p>

          <ul className="hero-trust">
            <li>
              <CountUp target={0} suffix="%" />
              <span className="trust-label">comissão por pedido</span>
            </li>
            <li>
              <span className="trust-text">Painel + WhatsApp</span>
              <span className="trust-label">pedidos prontos e organizados</span>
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
            <span className="float-icon">&#128203;</span>
            <div><strong>Pedido pronto</strong><small>Painel e WhatsApp</small></div>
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
