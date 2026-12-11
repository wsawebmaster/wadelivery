'use client'

import type { AuditEntry } from '@/lib/admin-api'
import { segmentLabel } from '@/lib/segments'
import { findPlan } from '@/lib/plans'
import { cardModelLabel } from '@/components/sections/CardModelPicker'

const currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

function day(value: unknown) {
  if (typeof value !== 'string' || !value) return ''
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? '' : d.toLocaleDateString('pt-BR', { timeZone: 'UTC' })
}

/** Texto legível de cada ação registrada na auditoria. */
export function describeAudit(entry: AuditEntry): string {
  const d = (entry.details ?? {}) as Record<string, unknown>
  switch (entry.action) {
    case 'store.create': return 'Loja cadastrada na plataforma'
    case 'store.update': return 'Dados cadastrais atualizados'
    case 'store.delete': return `Loja excluída (desativada)${d.name ? ` — ${d.name}` : ''}`
    case 'store.purge': return `Loja excluída definitivamente${d.name ? ` — ${d.name}` : ''}${typeof d.orders === 'number' ? ` (${d.orders} pedido(s), ${d.products ?? 0} produto(s), ${d.users ?? 0} usuário(s))` : ''}`
    case 'store.duplicate': return 'Loja duplicada'
    case 'store.block': return 'Loja bloqueada manualmente'
    case 'store.unblock': return 'Loja desbloqueada'
    case 'store.abandoned': return 'Desativada por abandono (dono não acessou o painel)'
    case 'store.files-purged': return 'Arquivos da loja abandonada apagados'
    case 'payment.register': {
      const amount = typeof d.amount === 'number' ? currency.format(d.amount) : ''
      const months = typeof d.months === 'number' && d.months > 1 ? `${d.months} meses` : ''
      const method = typeof d.method === 'string' ? d.method : ''
      return `Pagamento registrado${[amount, months, method, d.note].filter(Boolean).map((x) => ` · ${x}`).join('')}`
    }
    case 'payment.reverse': return `Pagamento estornado${d.reason ? ` · ${d.reason}` : ''}`
    case 'billing.fee-adjusted': return 'Reajuste da mensalidade aplicado'
    case 'billing.update': {
      const parts: string[] = []
      if (typeof d.monthlyFee === 'number') parts.push(`mensalidade ${currency.format(d.monthlyFee)}`)
      if (d.nextDueAt) parts.push(`vencimento ${day(d.nextDueAt)}`)
      if (d.courtesy === true) parts.push('cortesia')
      if (typeof d.cycle === 'number') parts.push(`ciclo de ${d.cycle} ${d.cycle === 1 ? 'mês' : 'meses'}`)
      if (typeof d.dueDay === 'number') parts.push(d.dueDay > 0 ? `vence todo dia ${d.dueDay}` : 'vencimento livre')
      if (typeof d.discount === 'number' && d.discount > 0) parts.push(`desconto ${d.discount}%`)
      if (typeof d.pendingFee === 'number') parts.push(`reajuste para ${currency.format(d.pendingFee)}${d.pendingFrom ? ` em ${day(d.pendingFrom)}` : ''}`)
      if (d.clearPendingFee === true) parts.push('reajuste cancelado')
      return `Cobrança ajustada${parts.length ? ` · ${parts.join(', ')}` : ''}`
    }
    case 'billing.defaults': {
      const parts = [
        typeof d.trialDays === 'number' ? `teste grátis de ${d.trialDays} ${d.trialDays === 1 ? 'dia' : 'dias'}` : '',
        typeof d.monthlyFee === 'number' ? `mensalidade ${currency.format(d.monthlyFee)}` : '',
      ].filter(Boolean)
      return `Padrões das lojas novas alterados${parts.length ? ` · ${parts.join(', ')}` : ''}`
    }
    case 'site.seasonal': {
      // Registros antigos: { christmas }; novos: { theme, enabled }.
      const name = d.theme === 'newyear' ? 'Réveillon' : 'Natal'
      const value = 'enabled' in d ? d.enabled : d.christmas
      return `${name} da landing ${value === true ? 'ligado' : value === false ? 'desligado' : 'no automático (pela data)'}`
    }
    case 'plan.request': return `Lojista pediu o plano ${findPlan(String(d.to ?? ''))?.name ?? String(d.to ?? '')}${d.from ? ` (estava no ${findPlan(String(d.from))?.name ?? String(d.from)})` : ''}`
    case 'plan.change': {
      const to = findPlan(String(d.to ?? ''))?.name ?? String(d.to ?? '')
      const fee = typeof d.monthlyFee === 'number' ? (d.monthlyFee > 0 ? ` · ${currency.format(d.monthlyFee)}/mês` : ' · grátis') : ''
      return `Plano alterado para ${to}${d.from ? ` (era ${findPlan(String(d.from))?.name ?? String(d.from)})` : ''}${fee}`
    }
    case 'billing.auto-block': return `Bloqueio automático por atraso${typeof d.daysOverdue === 'number' ? ` (${d.daysOverdue} dias)` : ''}`
    case 'billing.auto-unblock': return 'Desbloqueio automático (cobrança regularizada)'
    case 'billing.trial-ended': return `Teste grátis terminou; cobrança iniciada${d.Plan || d.plan ? ` no ${findPlan(String(d.Plan ?? d.plan))?.name ?? String(d.Plan ?? d.plan)}` : ''}`
    case 'billing.trial-orders': return `Teste grátis encerrado ao chegar a ${typeof d.orders === 'number' ? d.orders : 30} pedidos`
    case 'trial.denied': {
      const by = d.reason === 'document' ? 'documento' : d.reason === 'phone' ? 'WhatsApp' : d.reason === 'email' ? 'e-mail' : 'dados'
      const plan = findPlan(String(d.plan ?? ''))?.name ?? String(d.plan ?? '')
      return `Cadastro sem Teste Grátis: ${by} já tinha usado o teste${plan ? ` · nasceu no ${plan}` : ''}`
    }
    case 'billing.auto-start': return `Cobrança automática criada no Asaas${typeof d.value === 'number' ? ` · ${currency.format(d.value)}${typeof d.cycle === 'number' && d.cycle > 1 ? ` a cada ${d.cycle} meses` : '/mês'}` : ''}`
    case 'billing.auto-update': return `Assinatura do Asaas atualizada${typeof d.value === 'number' ? ` · ${currency.format(d.value)}` : ''}`
    case 'billing.auto-cancel': return 'Assinatura do Asaas cancelada'
    case 'billing.auto-failed': return `Cobrança automática falhou${d.error ? ` · ${String(d.error)}` : ''}`
    case 'billing.document': return `Lojista informou o ${String(d.type ?? 'documento')} para a fatura`
    case 'payment.auto': {
      const amount = typeof d.amount === 'number' ? currency.format(d.amount) : ''
      const method = typeof d.method === 'string' ? d.method : ''
      return `Pagamento recebido pelo Asaas${[amount, method].filter(Boolean).map((x) => ` · ${x}`).join('')}`
    }
    case 'payment.mirror': return `Pagamento manual quitou ${typeof d.charges === 'number' && d.charges > 1 ? `${d.charges} faturas` : 'a fatura'} no Asaas (recebido em dinheiro)`
    case 'payment.mirror-undo': return 'Estorno manual reabriu a fatura no Asaas'
    case 'payment.simulate': return `Pagamento simulado no sandbox do Asaas${typeof d.value === 'number' ? ` · ${currency.format(d.value)}` : ''}`
    case 'payment.auto-reverse': return `Pagamento estornado no Asaas${d.status === 'REFUNDED' ? '' : ' (contestação)'}`
    case 'segment.change': {
      const applied = (d.applied ?? {}) as Record<string, unknown>
      const extras = [applied.colors ? 'cores' : '', applied.logo ? 'logo' : '', applied.samplesAdded ? 'produtos de exemplo' : '']
        .filter(Boolean)
      return `Segmento alterado para ${segmentLabel(String(d.segment ?? ''))}${extras.length ? ` · aplicou ${extras.join(', ')}` : ''}`
    }
    case 'appearance.update': return [d.tipoCard ? `Card dos produtos alterado para ${cardModelLabel(String(d.tipoCard))}` : '', d.menuLayout ? `Exibição dos produtos: ${String(d.menuLayout) === 'horizontal' ? 'carrossel horizontal' : String(d.menuLayout) === 'vertical' ? 'rolagem vertical' : 'padrão'}` : ''].filter(Boolean).join(' · ') || 'Aparência do cardápio alterada'
    case 'logo.update': return 'Logo atualizado'
    case 'gallery.add': return 'Imagem adicionada à galeria'
    case 'gallery.remove': return 'Imagem removida da galeria'
    case 'user.create': return `Usuário criado${d.username ? ` · ${d.username}` : ''}${d.role ? ` (${d.role})` : ''}`
    case 'user.reset-password': return 'Senha de usuário redefinida'
    case 'user.delete': return 'Usuário removido'
    case 'reminder.whatsapp': return `Lembrete de cobrança enviado pelo WhatsApp${d.note ? ` · ${d.note}` : ''}`
    default: return entry.action
  }
}

function when(at: string) {
  const d = new Date(at)
  return Number.isNaN(d.getTime())
    ? '—'
    : d.toLocaleString('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

export default function AuditTimeline({
  entries,
  showStore = false,
  empty = 'Nenhuma ação registrada.',
}: {
  entries: AuditEntry[] | null
  showStore?: boolean
  empty?: string
}) {
  if (entries === null) return <p className="text-sm text-[var(--text-muted)]">Carregando histórico…</p>
  if (entries.length === 0) return <p className="text-sm text-[var(--text-muted)]">{empty}</p>
  return (
    <ol className="wa-timeline">
      {entries.map((e) => (
        <li key={e.id} className={e.actor === 'sistema' ? 'is-system' : ''}>
          <span className="wa-timeline-text">
            {showStore && e.storeName && <strong>{e.storeName} · </strong>}
            {describeAudit(e)}
          </span>
          <span className="wa-timeline-meta">
            {when(e.at)} · {e.actor === 'sistema' ? 'automático' : e.actor}
          </span>
        </li>
      ))}
    </ol>
  )
}
