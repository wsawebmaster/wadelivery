import { GradientText } from '@/components/ui/GradientText'
import { faqs } from '@/lib/landing'
import { Reveal } from './Reveal'

export function FAQ() {
  return (
    <section className="section" id="faq" aria-labelledby="faqTitle">
      <div className="container container-narrow">
        <Reveal className="section-head">
          <span className="eyebrow">Dúvidas</span>
          <h2 id="faqTitle">Perguntas <GradientText>frequentes</GradientText></h2>
        </Reveal>

        <Reveal className="faq">
          {faqs.map((faq) => (
            <details key={faq.question} className="faq-item">
              <summary>{faq.question}</summary>
              <p>{faq.answer}</p>
            </details>
          ))}
        </Reveal>
      </div>
    </section>
  )
}
