import { GradientText } from '@/components/ui/GradientText'
import { Reveal } from './Reveal'

const faqs = [
  {
    question: 'Como recebo os pedidos?',
    answer: 'O cliente monta o pedido no seu cardápio digital e você recebe o pedido já pronto e organizado no painel administrativo da loja e também no WhatsApp.',
  },
  {
    question: 'Meu cliente precisa baixar algum aplicativo?',
    answer: 'Não. O cardápio abre pelo link no navegador do celular, sem precisar baixar aplicativo ou criar senha.',
  },
  {
    question: 'Preciso saber programar para usar a plataforma?',
    answer: 'Não. Todo o processo é visual: você cadastra produtos, preços, fotos e configurações pelo painel, sem precisar de equipe técnica.',
  },
  {
    question: 'Realmente não pago comissão por pedido?',
    answer: 'Correto. Você não paga comissão por venda. Paga apenas a mensalidade do plano escolhido depois do teste grátis, sem taxa escondida.',
  },
  {
    question: 'Quanto custa?',
    answer: 'Você testa grátis por 15 dias ou 30 pedidos (o que vier primeiro), sem cartão de crédito. Depois escolhe o Essencial (até 80 pedidos/mês, R$ 100), o Crescimento (até 200 pedidos/mês, R$ 150) ou o Pro Ilimitado (R$ 230). Todos têm todos os recursos, 0% de comissão e sem fidelidade.',
  },
  {
    question: 'E se eu passar do limite de pedidos do plano?',
    answer: 'Seus pedidos continuam chegando normalmente: nada é bloqueado. O painel avisa quando você chega perto do limite e sugere o plano adequado para o mês seguinte.',
  },
  {
    question: 'Posso usar junto com iFood e outros aplicativos?',
    answer: 'Pode. Muitas lojas usam o WaDelivery como canal próprio para vender sem comissão e manter os marketplaces como complementares.',
  },
]

export function FAQ() {
  return (
    <section className="section" id="faq">
      <div className="container container-narrow">
        <Reveal className="section-head">
          <span className="eyebrow">Dúvidas frequentes</span>
          <h2>Perguntas <GradientText>frequentes</GradientText></h2>
        </Reveal>

        <Reveal className="faq">
          {faqs.map((faq, i) => (
            <details key={i} className="faq-item">
              <summary>{faq.question}</summary>
              <p>{faq.answer}</p>
            </details>
          ))}
        </Reveal>
      </div>
    </section>
  )
}
