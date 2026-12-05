import { GradientText } from '@/components/ui/GradientText'
import { beforeAfter } from '@/lib/landing'
import { Reveal } from './Reveal'

export function BeforeAfter() {
  return (
    <section className="section" id="antes-depois" aria-labelledby="beforeAfterTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Antes vs. Depois</span>
          <h2 id="beforeAfterTitle">O que muda no seu <GradientText>dia a dia</GradientText></h2>
        </Reveal>

        <div className="compare-sides">
          <Reveal className="compare-side compare-side-bad">
            <article className="card compare-side-card">
              <p className="compare-side-label">Sem WaDelivery</p>
              <h3>Atendimento no improviso</h3>
              <ul className="compare-side-list">
                {beforeAfter.without.map((item) => (
                  <li key={item}><span className="compare-mark bad" aria-hidden="true">&#10005;</span><span>{item}</span></li>
                ))}
              </ul>
            </article>
          </Reveal>

          <Reveal className="compare-side compare-side-good" delay={120}>
            <article className="card compare-side-card">
              <p className="compare-side-label">Com WaDelivery</p>
              <h3>Operação organizada</h3>
              <ul className="compare-side-list">
                {beforeAfter.with.map((item) => (
                  <li key={item}><span className="compare-mark ok" aria-hidden="true">&#10003;</span><span>{item}</span></li>
                ))}
              </ul>
            </article>
          </Reveal>
        </div>
      </div>
    </section>
  )
}
