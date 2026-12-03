import { GradientText } from '@/components/ui/GradientText'
import { Reveal } from './Reveal'

const solutions = [
  {
    icon: '&#128203;',
    title: 'Pedidos prontos no painel e no WhatsApp',
    description: 'O cliente monta o pedido sozinho e você recebe tudo organizado no painel administrativo e no WhatsApp da loja, pronto para produzir.',
  },
  {
    icon: '&#128722;',
    title: 'Cardápio digital próprio',
    description: 'Seu cardápio online com o nome, logo e identidade da sua marca. Atualize preços e produtos na hora, sem precisar de ninguém.',
  },
  {
    icon: '&#127869;&#65039;',
    title: 'Mesas, balcão e telefone',
    description: 'Pedidos por QR Code na mesa, garçom, balcão e telefone no mesmo painel, com histórico do cliente e repetição de pedido.',
  },
  {
    icon: '&#128205;',
    title: 'Taxa de entrega automática',
    description: 'A taxa é calculada conforme o endereço e a configuração da sua loja, evitando negociação manual a cada pedido.',
  },
  {
    icon: '&#128424;&#65039;',
    title: 'Impressão e produção ágil',
    description: 'Ao confirmar o pedido, a comanda pode ser impressa automaticamente para a cozinha, reduzindo atraso e erro.',
  },
  {
    icon: '&#128200;',
    title: 'Relatórios de vendas',
    description: 'Veja faturamento, canais, horários de pico e produtos que mais vendem para tomar decisões com base em dados.',
  },
  {
    icon: '&#128172;',
    title: 'Reativação de clientes',
    description: 'Identifique quem não pede há 30, 60 ou 90 dias e envie uma mensagem pronta pelo WhatsApp com um clique.',
  },
  {
    icon: '&#128674;',
    title: 'Acompanhamento do pedido',
    description: 'O cliente acompanha o status do pedido em tempo real pelo cardápio digital, reduzindo ligações e mensagens.',
  },
  {
    icon: '&#128274;',
    title: 'Seus dados, seu controle',
    description: 'Histórico e informações dos seus clientes são seus. Sem comissão por pedido, sem taxa escondida e sem fidelidade.',
  },
]

export function Solutions() {
  return (
    <section className="section section-alt" id="recursos">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">A solução</span>
          <h2>Tudo o que o seu delivery precisa, <GradientText>num só lugar</GradientText></h2>
          <p>Uma plataforma completa — do cardápio digital ao painel operacional.</p>
        </Reveal>

        <div className="features-grid">
          {solutions.map((solution, i) => (
            <Reveal key={i} delay={i * 80}>
              <article className="card feature-card">
                <span className="card-icon" dangerouslySetInnerHTML={{ __html: solution.icon }} />
                <h3>{solution.title}</h3>
                <p>{solution.description}</p>
              </article>
            </Reveal>
          ))}
        </div>
      </div>
    </section>
  )
}
