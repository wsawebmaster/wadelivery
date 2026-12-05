import { GradientText } from '@/components/ui/GradientText'
import { channels } from '@/lib/landing'
import { Reveal } from './Reveal'

/** Os canais de venda atendidos pelo mesmo painel (o diferencial do WaDelivery). */
export function Channels() {
  return (
    <section className="section" id="canais" aria-labelledby="channelsTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Um sistema, todos os canais</span>
          <h2 id="channelsTitle">Todos os canais no <GradientText>mesmo painel</GradientText></h2>
        </Reveal>

        <div className="features-grid channels-grid">
          {channels.map((channel, i) => (
            <Reveal key={channel.title} delay={i * 80}>
              <article className="card feature-card channel-card">
                <span className="card-icon" aria-hidden="true">{channel.icon}</span>
                <h3>{channel.title}</h3>
                <p>{channel.description}</p>
                <ul className="channel-points">
                  {channel.points.map((point) => (
                    <li key={point}>{point}</li>
                  ))}
                </ul>
              </article>
            </Reveal>
          ))}
        </div>
      </div>
    </section>
  )
}
