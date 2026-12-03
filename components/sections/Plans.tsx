import Link from 'next/link'
import { GradientText } from '@/components/ui/GradientText'
import { STORE_PLANS, planLimitLabel, planPriceLabel } from '@/lib/plans'
import { Reveal } from './Reveal'

/** Seção de planos (#planos): Teste Grátis (15 dias ou 30 pedidos) e planos pagos por volume. */
export function Plans() {
  return (
    <section className="section" id="planos">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Planos</span>
          <h2>Teste <GradientText>grátis</GradientText> e escolha o plano do seu tamanho</h2>
          <p>
            Comece sem pagar nada e receba pedidos prontos no painel administrativo e no WhatsApp. Todos os planos
            têm todos os recursos e 0% de comissão; a diferença é só o volume de pedidos por mês.
          </p>
        </Reveal>

        <Reveal className="plans-grid">
          {STORE_PLANS.map((plan) => (
            <article key={plan.id} className={`plan-card${plan.highlight ? ' is-highlight' : ''}`} aria-label={`Plano ${plan.name}`}>
              {plan.highlight && <span className="plan-badge">Mais escolhido</span>}
              <h3 className="plan-name">{plan.name}</h3>
              <p className="plan-price">
                <strong>{planPriceLabel(plan)}</strong>
                {plan.monthlyFee > 0 && <span>/mês</span>}
              </p>
              <p className="plan-limit">{planLimitLabel(plan)}</p>
              <p className="plan-tagline">{plan.tagline}</p>
              <p className="plan-includes">{plan.includes}</p>
              <div className="plan-cta">
              <Link
                href={`/criar-loja?plano=${plan.id}`}
                className={`btn ${plan.highlight || plan.monthlyFee === 0 ? 'btn-primary' : 'btn-ghost'} btn-lg btn-block`}
              >
                {plan.monthlyFee === 0 ? 'Testar grátis' : 'Escolher plano'}
              </Link>
              <small className="plan-note">
                {plan.monthlyFee === 0 ? 'Sem cartão de crédito' : 'Começa com o teste grátis'}
              </small>
              </div>
            </article>
          ))}
        </Reveal>

        <Reveal className="incluso-strip">
          <span>&#128176; Zero comissão por pedido</span>
          <span>&#128275; Sem fidelidade</span>
          <span>&#128179; Teste sem cartão de crédito</span>
          <span>&#128200; Passou do limite do plano? Seus pedidos continuam chegando</span>
        </Reveal>
      </div>
    </section>
  )
}
