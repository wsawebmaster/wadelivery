import { GradientText } from '@/components/ui/GradientText'
import { Button } from '@/components/ui/Button'
import { reactivation } from '@/lib/landing'
import { Reveal } from './Reveal'

interface ReactivationProps {
  onOpenLead: () => void
}

/** Destaque da reativação de clientes (painel do lojista → Dashboard → Reativação de clientes). */
export function Reactivation({ onOpenLead }: ReactivationProps) {
  return (
    <section className="section section-alt" id="reativacao" aria-labelledby="reactivationTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Reativação de clientes</span>
          <h2 id="reactivationTitle">Traga de volta quem <GradientText>parou de pedir</GradientText></h2>
          <p>Mais faturamento com a base que você já tem, sem depender de anúncio caro.</p>
        </Reveal>

        <div className="react-grid">
          <Reveal>
            <ol className="react-steps">
              {reactivation.steps.map((step, i) => (
                <li key={step.title}>
                  <span className="react-step-num" aria-hidden="true">{i + 1}</span>
                  <div>
                    <h3>{step.title}</h3>
                    <p>{step.description}</p>
                  </div>
                </li>
              ))}
            </ol>
            <Button size="lg" onClick={onOpenLead}>
              Quero reativar meus clientes
              <span className="btn-arrow" aria-hidden="true">&#8594;</span>
            </Button>
          </Reveal>

          <Reveal delay={150}>
            <div
              className="react-panel"
              role="img"
              aria-label="Exemplo do painel: clientes separados por 30, 60 e 90 dias sem pedir e mensagem pronta para enviar no WhatsApp"
            >
              <div className="react-segments" aria-hidden="true">
                {reactivation.segments.map((segment) => (
                  <div key={segment.days} className="react-segment">
                    <strong>{segment.sampleCount}</strong>
                    <small>Sem pedir há {segment.days}+ dias</small>
                  </div>
                ))}
              </div>
              <div className="react-message" aria-hidden="true">
                <small>Mensagem pronta</small>
                <p>{reactivation.sampleMessage}</p>
                <span className="react-send">Enviar no WhatsApp</span>
              </div>
            </div>
          </Reveal>
        </div>
      </div>
    </section>
  )
}
