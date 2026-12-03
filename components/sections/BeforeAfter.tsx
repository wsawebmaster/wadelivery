import { GradientText } from '@/components/ui/GradientText'
import { Reveal } from './Reveal'

const without = [
  'Clientes pedindo cardápio em áudio ou PDF desatualizado no WhatsApp.',
  'Demora para responder no horário de pico e pedidos perdidos para quem responde primeiro.',
  'Erros ao anotar adicionais, troco, endereço e forma de pagamento.',
  'Comissões de 12% a 30% por pedido nas plataformas de marketplace.',
  'Cliente sem saber o status do pedido e ligando para a loja.',
]

const withUs = [
  'Link único do seu cardápio digital para WhatsApp, Instagram e Google.',
  'O cliente monta o pedido sozinho, com adicionais, observações e endereço.',
  'Pedido já chega pronto e organizado no painel administrativo e no WhatsApp.',
  '0% de comissão por pedido: o valor da venda fica no seu caixa.',
  'Cliente acompanha o status do pedido em tempo real, sem precisar ligar.',
]

export function BeforeAfter() {
  return (
    <section className="section" id="antes-depois">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Na prática</span>
          <h2>O que muda no seu <GradientText>dia a dia</GradientText></h2>
          <p>Menos correria no atendimento, menos erro e mais controle sobre cada venda.</p>
        </Reveal>

        <div className="compare-sides" role="list" aria-label="Comparação antes e depois do WaDelivery">
          <Reveal className="compare-side compare-side-bad">
            <article className="card compare-side-card">
              <p className="compare-side-label">Sem WaDelivery</p>
              <h3>Atendimento no improviso</h3>
              <ul className="compare-side-list">
                {without.map((item) => (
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
                {withUs.map((item) => (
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
