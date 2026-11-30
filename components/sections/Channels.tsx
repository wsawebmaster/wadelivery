import { GradientText } from '@/components/ui/GradientText'
import { Reveal } from './Reveal'

/** Os canais de venda atendidos pelo mesmo painel (o diferencial do WaDelivery). */
const channels = [
  {
    icon: '&#128241;',
    title: 'Cardápio digital próprio',
    description: 'Link com o nome da sua loja (wadelivery.com.br/sua-loja), sua logo e suas cores. O cliente pede delivery ou retirada sem baixar aplicativo.',
    points: ['Taxa de entrega calculada pelo endereço', 'Acompanhamento do pedido em tempo real', 'Repetir o último pedido em um toque'],
  },
  {
    icon: '&#127869;&#65039;',
    title: 'Mesas com QR Code e garçom',
    description: 'Cada mesa tem seu QR Code: o cliente pede sozinho pelo celular ou chama o garçom, que lança o pedido pelo painel. Tudo cai na mesma comanda.',
    points: ['Cartão do QR pronto para imprimir', 'Mesas livres e ocupadas na tela', 'Fechamento da conta com divisão e gorjeta'],
  },
  {
    icon: '&#128722;',
    title: 'Balcão',
    description: 'Pedido no caixa em segundos, com a opção “consumir no local” ou “para viagem” e impressão automática da comanda.',
    points: ['Busca do cliente pelo nome ou telefone', 'Mesmo cardápio e preços do online', 'Comanda impressa para a cozinha'],
  },
  {
    icon: '&#128222;',
    title: 'Pedidos por telefone',
    description: 'Atendeu o telefone? Digite parte do número e o histórico do cliente aparece. “Repetir pedido” monta tudo com os preços de hoje.',
    points: ['Último endereço do cliente à mão', 'Entrega ou retirada', 'Sem anotar nada no papel'],
  },
]

export function Channels() {
  return (
    <section className="section" id="canais">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Um sistema, todos os canais</span>
          <h2>Delivery, mesa, balcão e telefone <GradientText>no mesmo painel</GradientText></h2>
          <p>Cardápio digital próprio + controle de mesas com QR Code e garçom + balcão + telefone. Pedidos de todos os canais chegam juntos, com os mesmos preços e a mesma cozinha.</p>
        </Reveal>

        <div className="features-grid channels-grid">
          {channels.map((channel, i) => (
            <Reveal key={channel.title} delay={i * 80}>
              <article className="card feature-card channel-card">
                <span className="card-icon" dangerouslySetInnerHTML={{ __html: channel.icon }} />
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
