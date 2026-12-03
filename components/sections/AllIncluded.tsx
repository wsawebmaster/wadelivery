import { GradientText } from '@/components/ui/GradientText'
import { Reveal } from './Reveal'

const items = [
  {
    title: 'Pedidos prontos no painel e no WhatsApp',
    description: 'O pedido chega completo para a loja, com itens, adicionais, endereço e pagamento.',
  },
  {
    title: 'Cardápio Digital',
    description: 'Com a sua marca, fotos e preços que você atualiza na hora.',
  },
  {
    title: 'Impressão Automática',
    description: 'A comanda pode ser enviada para a impressora da cozinha ao confirmar o pedido.',
  },
  {
    title: 'Mesas com QR Code e Garçom',
    description: 'Pedido pelo celular na mesa ou pelo garçom, com comanda única e fechamento da conta.',
  },
  {
    title: 'Balcão e Telefone',
    description: 'Cliente encontrado pelo telefone e “Repetir pedido” em um toque.',
  },
  {
    title: 'Relatório de Vendas',
    description: 'Faturamento, canais, horários de pico e produtos mais vendidos, sem planilha.',
  },
  {
    title: 'Reativação de Clientes',
    description: 'Quem não pede há 30, 60 ou 90 dias, com mensagem pronta no WhatsApp.',
  },
  {
    title: 'Acompanhamento do Pedido',
    description: 'O cliente vê o status do pedido em tempo real no cardápio digital.',
  },
]

export function AllIncluded() {
  return (
    <section className="section section-alt" id="tudo-incluso">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Tudo incluso</span>
          <h2>Tudo isso faz parte do seu <GradientText>delivery</GradientText></h2>
          <p>Pedido confirmado em menos de 1 minuto, sem módulo extra e sem taxa escondida: tudo liberado desde o primeiro dia, em todos os planos.</p>
        </Reveal>

        <Reveal className="incluso-grid">
          <ul className="incluso-grid">
            {items.map((item, i) => (
              <li key={i} className="incluso-item">
                <span className="incluso-check" aria-hidden="true">&#10003;</span>
                <div className="incluso-text">
                  <strong>{item.title}</strong>
                  <small>{item.description}</small>
                </div>
              </li>
            ))}
          </ul>
        </Reveal>

        <Reveal className="incluso-strip">
          <span>&#128176; Zero comissão por venda</span>
          <span>&#128274; Seus clientes e seus dados são seus</span>
          <span>&#9889;&#65039; Cardápio no ar em minutos</span>
        </Reveal>
      </div>
    </section>
  )
}
