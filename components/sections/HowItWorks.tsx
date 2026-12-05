import { GradientText } from '@/components/ui/GradientText'
import { steps } from '@/lib/landing'
import { Reveal } from './Reveal'

export function HowItWorks() {
  return (
    <section className="section section-alt" id="como-funciona" aria-labelledby="howTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Como funciona</span>
          <h2 id="howTitle">Do cadastro ao primeiro pedido em <GradientText>3 passos</GradientText></h2>
        </Reveal>

        <div className="steps">
          {steps.map((step, i) => (
            <Reveal key={step.title} delay={i * 120}>
              <article className="step">
                <span className="step-num">{String(i + 1).padStart(2, '0')}</span>
                <h3>{step.title}</h3>
                <p>{step.description}</p>
              </article>
            </Reveal>
          ))}
        </div>
      </div>
    </section>
  )
}
