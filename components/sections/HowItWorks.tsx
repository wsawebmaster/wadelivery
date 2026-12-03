import { GradientText } from '@/components/ui/GradientText'
import { Button } from '@/components/ui/Button'
import { Reveal } from './Reveal'

interface HowItWorksProps {
  onOpenLead: () => void
}

const steps = [
  {
    num: '01',
    title: 'Monte seu cardápio',
    description: 'Cadastre produtos, fotos, preços, adicionais e taxas de entrega pelo painel, sem precisar saber programar.',
  },
  {
    num: '02',
    title: 'Compartilhe seu link',
    description: 'Coloque o link do seu cardápio no WhatsApp, Instagram e onde seus clientes já pedem.',
  },
  {
    num: '03',
    title: 'Receba pedidos prontos',
    description: 'O cliente monta o pedido sozinho e você recebe tudo organizado no painel administrativo e no WhatsApp.',
  },
]

export function HowItWorks({ onOpenLead }: HowItWorksProps) {
  return (
    <section className="section section-alt" id="como-funciona">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Simples assim</span>
          <h2>Do cadastro ao primeiro pedido em <GradientText>3 passos</GradientText></h2>
          <p>Você configura uma vez e passa a receber pedidos prontos, sem anotar tudo na mão.</p>
        </Reveal>

        <div className="steps">
          {steps.map((step, i) => (
            <Reveal key={i} delay={i * 120}>
              <article className="step">
                <span className="step-num">{step.num}</span>
                <h3>{step.title}</h3>
                <p>{step.description}</p>
              </article>
            </Reveal>
          ))}
        </div>

        <Reveal className="section-cta">
          <Button size="lg" onClick={onOpenLead}>
            Criar meu cardápio grátis
            <span className="btn-arrow" aria-hidden="true">&#8594;</span>
          </Button>
        </Reveal>
      </div>
    </section>
  )
}
