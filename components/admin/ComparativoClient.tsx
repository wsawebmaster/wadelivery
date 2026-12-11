'use client'

import AdminShell from './AdminShell'
import { CountUp } from './motion'
import {
  CHANGELOG,
  COMPARATIVO_UPDATED_AT,
  COMPETITORS,
  FEATURES,
  NOT_NOW,
  PRIORITY_LABEL,
  STRENGTHS,
  SUGGESTIONS,
  WADELIVERY_PRICING,
  type Suggestion,
  type Support,
} from '@/lib/comparativo'

const SUPPORT: Record<Support, { icon: string; label: string; cls: string }> = {
  yes: { icon: '✅', label: 'Tem', cls: 'is-yes' },
  partial: { icon: '⚠️', label: 'Parcial', cls: 'is-partial' },
  no: { icon: '❌', label: 'Não tem', cls: 'is-no' },
  na: { icon: '—', label: 'Não se aplica', cls: 'is-na' },
  unknown: { icon: '?', label: 'Não confirmado', cls: 'is-na' },
}

function day(iso: string) {
  const [y, m, d] = iso.split('-')
  return d && m && y ? `${d}/${m}/${y}` : iso
}

function Cell({ status, note }: { status: Support; note?: string }) {
  const s = SUPPORT[status]
  return (
    <td className={`wa-compare-cell ${s.cls}`}>
      <span aria-label={s.label} title={s.label}>{s.icon}</span>
      {note && <small>{note}</small>}
    </td>
  )
}

export default function ComparativoClient() {
  const yes = FEATURES.filter((f) => f.wadelivery.status === 'yes').length
  const done = SUGGESTIONS.filter((s) => s.doneAt).length
  const pendingTop = SUGGESTIONS.filter((s) => s.priority === 1 && !s.doneAt)
  const groups = ([1, 2, 3, 4] as Suggestion['priority'][]).map((p) => ({
    priority: p,
    items: SUGGESTIONS.filter((s) => s.priority === p),
  }))

  return (
    <AdminShell contentClassName="wa-fx" title="Comparativo" subtitle={`WaDelivery × outras plataformas de delivery · atualizado em ${day(COMPARATIVO_UPDATED_AT)}`}>
      <div className="wa-compare">
        <div className="wa-kpis">
          <div className="wa-card wa-panel wa-kpi tone-success">
            <span className="wa-kpi-label">Funcionalidades que o WaDelivery tem</span>
            <span className="wa-kpi-value"><CountUp value={yes} /> de {FEATURES.length}</span>
          </div>
          <div className="wa-card wa-panel wa-kpi tone-brand">
            <span className="wa-kpi-label">Sugestões entregues</span>
            <span className="wa-kpi-value"><CountUp value={done} /> de {SUGGESTIONS.length}</span>
          </div>
          <div className="wa-card wa-panel wa-kpi tone-accent">
            <span className="wa-kpi-label">Como cobramos</span>
            <span className="wa-kpi-hint">{WADELIVERY_PRICING}</span>
          </div>
        </div>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head">
            <h2 className="wa-panel-title">Quem são os concorrentes</h2>
            <span className="wa-panel-note">Valores públicos aproximados, pesquisados em 01/12/2026. O iFood é referência de marketplace; os demais atuam com canal próprio. Confira antes de usar em material comercial</span>
          </div>
          <div className="wa-table-wrap">
            <table className="wa-table">
              <thead><tr><th>Plataforma</th><th>Tipo</th><th>Como cobra</th></tr></thead>
              <tbody>
                {COMPETITORS.map((c) => (
                  <tr key={c.key}><td><strong>{c.name}</strong></td><td>{c.kind}</td><td>{c.pricing}</td></tr>
                ))}
                <tr className="wa-compare-us"><td><strong>WaDelivery</strong></td><td>Cardápio digital próprio + mesa + balcão + telefone</td><td>{WADELIVERY_PRICING}</td></tr>
              </tbody>
            </table>
          </div>
        </section>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head">
            <h2 className="wa-panel-title">Funcionalidade por funcionalidade</h2>
            <span className="wa-panel-note">✅ tem · ⚠️ parcial · ❌ não tem · ? não confirmado · — não se aplica</span>
          </div>
          <div className="wa-table-wrap wa-compare-scroll">
            <table className="wa-table wa-compare-table">
              <thead>
                <tr>
                  <th>Funcionalidade</th>
                  <th className="wa-compare-us">WaDelivery</th>
                  {COMPETITORS.map((c) => <th key={c.key}>{c.name}</th>)}
                </tr>
              </thead>
              <tbody>
                {FEATURES.map((f) => (
                  <tr key={f.feature}>
                    <th scope="row">{f.feature}</th>
                    <Cell status={f.wadelivery.status} note={f.wadelivery.note} />
                    {COMPETITORS.map((c) => <Cell key={c.key} status={f.others[c.key] ?? 'unknown'} />)}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head"><h2 className="wa-panel-title">Onde o WaDelivery já se destaca</h2></div>
          <ul className="wa-compare-list">
            {STRENGTHS.map((s) => <li key={s}>{s}</li>)}
          </ul>
        </section>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head">
            <h2 className="wa-panel-title">Sugestões de melhoria, por prioridade</h2>
            <span className="wa-panel-note">
              {pendingTop.length
                ? `Ordem recomendada entre as pendências: ${pendingTop.map((s) => s.title).join(' → ')}`
                : 'Todas as sugestões de maior impacto já foram entregues.'}
            </span>
          </div>
          {groups.map((g) => (
            <div key={g.priority} className="wa-compare-group">
              <h3>{g.priority}. {PRIORITY_LABEL[g.priority]}</h3>
              <ul className="wa-compare-suggestions">
                {g.items.map((s) => (
                  <li key={s.title} className={s.doneAt ? 'is-done' : ''}>
                    <span className={`wa-pill ${s.doneAt ? 'is-active' : ''}`}>{s.doneAt ? `Entregue em ${day(s.doneAt)}` : 'Pendente'}</span>
                    <div><strong>{s.title}</strong><small>{s.detail}</small></div>
                  </li>
                ))}
              </ul>
            </div>
          ))}
          <div className="wa-compare-group">
            <h3>O que fica de fora por enquanto</h3>
            <ul className="wa-compare-list">{NOT_NOW.map((n) => <li key={n}>{n}</li>)}</ul>
          </div>
        </section>

        <section className="wa-card wa-panel">
          <div className="wa-panel-head"><h2 className="wa-panel-title">Histórico do comparativo</h2></div>
          <ol className="wa-timeline">
            {CHANGELOG.map((c, i) => (
              <li key={i}><span className="wa-timeline-text">{c.text}</span><span className="wa-timeline-meta">{day(c.date)}</span></li>
            ))}
          </ol>
        </section>
      </div>
    </AdminShell>
  )
}
