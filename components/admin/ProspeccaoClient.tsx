'use client'

import Link from 'next/link'
import { useCallback, useEffect, useMemo, useState, type DragEvent, type FormEvent, type ReactNode } from 'react'
import AdminShell from './AdminShell'
import { CountUp } from './motion'
import { useConfirmDialog } from './ConfirmDialog'
import {
  ApiError,
  addProspectNote,
  createProspect,
  deleteProspect,
  fetchAllProspectHistory,
  fetchPlatformOverview,
  fetchProspectHistory,
  fetchPlatformStores,
  fetchProspectSearchStatus,
  fetchProspects,
  fetchSegmentSuggestions,
  geocodeAddress,
  importProspectPlaces,
  locateProspects,
  refreshProspect,
  searchProspectPlaces,
  touchProspect,
  updateProspect,
  type PlatformStore,
  type PlatformStoreActivity,
  type Prospect,
  type ProspectHistoryEntry,
  type ProspectInput,
  type ProspectSearchItem,
  type ProspectSearchStatus,
  type ProspectStatus,
  type SegmentSuggestion,
} from '@/lib/admin-api'
import {
  CALL_SCRIPT,
  CLOSED_STATUSES,
  OTHER_SYSTEM_RECONTACT_DAYS,
  PARKABLE_STATUSES,
  CONTACT_CHANNELS,
  DAILY_CAP_KEY,
  DEFAULT_DAILY_FIRST_CONTACTS,
  MIN_GAP_MINUTES,
  contactResults,
  findDuplicates,
  firstContactsToday,
  lastWhatsAppAt,
  readDailyCap,
  stageAge,
  FOUND_VIA_OPTIONS,
  MESSAGE_ANGLES,
  defaultAngle,
  messageHasAngle,
  type MessageAngle,
  RECONTACT_BY_REASON,
  RECONTACT_OPTIONS,
  DIGITAL_MENU_ANSWERS,
  DIGITAL_MENU_OPTIONS,
  LOST_REASONS,
  LOST_REASON_OTHER_SYSTEM,
  MONTH_GOAL,
  OBJECTIONS,
  PLAYBOOK,
  PLAYBOOK_NOTE,
  SENDER_KEY,
  STATUS_LABELS,
  STATUS_ORDER,
  VIDEO_KEY,
  digitalMenuBreakdown,
  digitalMenuNameFrom,
  digitalMenuSummary,
  funnelCounts,
  goalPlan,
  googleMapsSearchUrl,
  instagramLink,
  instagramSearchUrl,
  isActiveStore,
  isDue,
  isRecontact,
  optionLabel,
  isTrialPending,
  matchesDigitalMenu,
  messageFor,
  nextStep,
  prospectSummary,
  signupLink,
  splitDigitalMenuName,
  todayQueue,
  waLink,
  MAX_SHIFTS_PER_DAY,
  WEEKDAY_LONG,
  contactTiming,
  dayContactPlan,
  formatOpeningHours,
  hhmm,
  openingHoursLabel,
  parseOpeningHours,
  type ContactTiming,
  type HoursWeek,
  FOCUS_KEY,
  NEAR_FIRST_KEY,
  ORIGIN_KEY,
  SEGMENT_GROUPS,
  compareByDistance,
  formatDistance,
  importSegment,
  mapAge,
  matchesSegment,
  prospectDistance,
  readOrigin,
  type ProspectOrigin,
} from '@/lib/prospeccao'
import { STORE_SEGMENTS, segmentLabel } from '@/lib/segments'
import { storeMenuUrl, storePanelUrl } from '@/lib/store-links'

const number = new Intl.NumberFormat('pt-BR')
const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 0 })
const dateFmt = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', timeZone: 'America/Sao_Paulo' })
const dateTimeFmt = new Intl.DateTimeFormat('pt-BR', { weekday: 'short', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit', timeZone: 'America/Sao_Paulo' })

/** Data do próximo passo para o cartão: chamada marcada mostra também a hora. */
function nextWhen(p: Prospect, due: boolean): string {
  if (!p.nextActionAt) return ''
  const d = new Date(p.nextActionAt)
  if (p.status === 'agendado') return dateTimeFmt.format(d)
  return due ? 'hoje' : dateFmt.format(d)
}

/** Dias desde o último contato (null sem contato). */
function daysSince(iso: string | null): number | null {
  if (!iso) return null
  return Math.max(0, Math.floor((Date.now() - Date.parse(iso)) / 86_400_000))
}

type Tab = 'hoje' | 'quadro' | 'buscar' | 'leads' | 'resultados' | 'estrategia'
const TABS: { id: Tab; label: string }[] = [
  { id: 'hoje', label: 'Hoje' },
  { id: 'quadro', label: 'Quadro' },
  { id: 'buscar', label: 'Buscar lojas' },
  { id: 'leads', label: 'Leads' },
  { id: 'resultados', label: 'Resultados' },
  { id: 'estrategia', label: 'Estratégia' },
]

const STATUS_TONE: Record<ProspectStatus, string> = {
  novo: '',
  contatado: 'is-setup',
  respondeu: 'is-setup',
  agendado: 'is-setup',
  teste: 'is-active',
  ativo: 'is-active',
  outro_sistema: 'is-setup',
  perdido: 'is-error',
  nao_contatar: 'is-error',
}

function errorText(err: unknown, fallback: string): string {
  return err instanceof ApiError && err.message ? err.message : fallback
}

/** Aba aberta por último (só neste navegador). */
const TAB_KEY = 'wa-prospect-tab'

/** "AAAA-MM-DD" de hoje no fuso de São Paulo. */
function todayInput(): string {
  return new Date(Date.now() - 3 * 3_600_000).toISOString().slice(0, 10)
}

/** Dia escolhido num <input type="date"> → ISO: hoje = agora; outro dia = meio-dia em São Paulo. */
function dayToIso(day: string): string {
  return day === todayInput() ? new Date().toISOString() : `${day}T15:00:00Z`
}

function addDaysInput(days: number): string {
  return new Date(Date.now() - 3 * 3_600_000 + days * 86_400_000).toISOString().slice(0, 10)
}

function normalizeText(value: string): string {
  return value.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '')
}

function readLocal(key: string): string {
  try {
    return localStorage.getItem(key) ?? ''
  } catch {
    return ''
  }
}

function writeLocal(key: string, value: string): void {
  try {
    localStorage.setItem(key, value)
  } catch { /* navegador sem armazenamento */ }
}

function Panel({ title, note, children, className = '' }: { title: string; note?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`wa-card wa-panel ${className}`}>
      <div className="wa-panel-head">
        <h2 className="wa-panel-title">{title}</h2>
        {note && <span className="wa-panel-note">{note}</span>}
      </div>
      {children}
    </section>
  )
}

const TIMING_FIRST_KEY = 'wa-prospect-timing-first'
const TIMING_ICON: Record<ContactTiming['kind'], string> = { good: '✓', busy: '⏳', later: '🕑', next: '🌙' }

/** Selo "melhor hora para o contato" a partir do horário de funcionamento (some sem horário informado). */
function TimingBadge({ p, now, onEdit }: { p: Prospect; now?: Date; onEdit?: () => void }) {
  const timing = contactTiming(p.openingHours, now)
  if (!timing) {
    if (!onEdit || p.openingHours) return null
    return <button type="button" className="wa-pp-timing is-empty" onClick={onEdit} title="Informe o horário de funcionamento para ver a melhor hora de falar com a loja">horário?</button>
  }
  return (
    <span className={`wa-pp-timing is-${timing.kind}`} title={`Hoje: ${timing.today}\nFunciona: ${openingHoursLabel(p.openingHours)}\nBom horário: com a loja aberta fora do almoço (11:30–14:00) e do jantar (18:30–21:30), ou até 1 h antes de abrir.`}>
      <span aria-hidden>{TIMING_ICON[timing.kind]}</span> {timing.label} · {timing.detail}
    </span>
  )
}

interface ShiftInput { start: string; end: string }
interface DayInput { open: boolean; shifts: ShiftInput[] }

function hoursToRows(value: string | null | undefined): DayInput[] {
  const week = parseOpeningHours(value)
  return Array.from({ length: 7 }, (_, d) => {
    const day = week?.[d] ?? []
    return day.length
      ? { open: true, shifts: day.map((it) => ({ start: hhmm(it.start), end: hhmm(it.end >= 1440 ? it.end - 1440 : it.end) })) }
      : { open: false, shifts: [] }
  })
}

/** Linhas do formulário → texto do horário ('' = não sei); null quando algum turno está incompleto ou se sobrepõe. */
function rowsToHours(rows: DayInput[]): string | null {
  if (!rows.some((r) => r.open)) return ''
  const parts: string[] = []
  const days = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su']
  rows.forEach((r, d) => {
    if (!r.open) return
    if (!r.shifts.length || r.shifts.some((s) => !s.start || !s.end)) parts.push('?')
    else parts.push(`${days[d]} ${r.shifts.map((s) => `${s.start}-${s.end === '00:00' ? '24:00' : s.end}`).join(',')}`)
  })
  if (parts.includes('?')) return null
  const week: HoursWeek | null = parseOpeningHours(parts.join('; '))
  return week ? formatOpeningHours(week) : null
}

/** Grade de dias para o horário de funcionamento (até 3 turnos por dia; fim antes do início = passa da meia-noite). */
function HoursEditor({ rows, onChange, original }: { rows: DayInput[]; onChange: (rows: DayInput[]) => void; original: string | null }) {
  const update = (d: number, row: DayInput) => onChange(rows.map((r, i) => (i === d ? row : r)))
  const toggle = (d: number, open: boolean) => {
    // Ao abrir um dia, repete o horário do dia aberto mais próximo antes dele (ou 18:00–23:00).
    const model = [...rows.slice(0, d)].reverse().find((r) => r.open) ?? rows.find((r) => r.open)
    update(d, { open, shifts: open ? (rows[d].shifts.length ? rows[d].shifts : model?.shifts.map((s) => ({ ...s })) ?? [{ start: '18:00', end: '23:00' }]) : rows[d].shifts })
  }
  const first = rows.find((r) => r.open)
  const parsedOriginal = original && !parseOpeningHours(original)
  return (
    <fieldset className="wa-pp-span2 wa-pp-contact">
      <legend className="wa-label">Horário de funcionamento</legend>
      <p className="text-xs text-[var(--text-faint)]">Serve para achar a melhor hora de falar com a loja (aberta, fora do almoço e do jantar, ou até 1 h antes de abrir). Deixe os dias desmarcados se não souber. Fim antes do início = passa da meia-noite.</p>
      {parsedOriginal && <p className="wa-alert is-warn text-xs">Horário do mapa fora do padrão: “{original}”. Salvar sem marcar dias mantém o texto como está.</p>}
      <div className="wa-pp-hours mt-1">
        {rows.map((r, d) => (
          <div key={d} className="wa-pp-hours-row">
            <label className="wa-pp-hours-day">
              <input type="checkbox" checked={r.open} onChange={(e) => toggle(d, e.target.checked)} />
              {WEEKDAY_LONG[d]}
            </label>
            <div className="wa-pp-hours-shifts">
              {!r.open ? <span className="text-xs text-[var(--text-faint)]">fechado / não sei</span> : (
                <>
                  {r.shifts.map((s, i) => (
                    <span key={i} className="wa-pp-hours-shift">
                      <input className="wa-input" type="time" step={900} aria-label={`${WEEKDAY_LONG[d]}: abre (${i + 1}º turno)`} value={s.start}
                        onChange={(e) => update(d, { ...r, shifts: r.shifts.map((x, j) => (j === i ? { ...x, start: e.target.value } : x)) })} />
                      às
                      <input className="wa-input" type="time" step={900} aria-label={`${WEEKDAY_LONG[d]}: fecha (${i + 1}º turno)`} value={s.end}
                        onChange={(e) => update(d, { ...r, shifts: r.shifts.map((x, j) => (j === i ? { ...x, end: e.target.value } : x)) })} />
                      {r.shifts.length > 1 && (
                        <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" aria-label={`Remover ${i + 1}º turno de ${WEEKDAY_LONG[d]}`} onClick={() => update(d, { ...r, shifts: r.shifts.filter((_, j) => j !== i) })}>×</button>
                      )}
                    </span>
                  ))}
                  {r.shifts.length < MAX_SHIFTS_PER_DAY && (
                    <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => update(d, { ...r, shifts: [...r.shifts, { start: '18:00', end: '23:00' }] })}>+ turno</button>
                  )}
                </>
              )}
            </div>
          </div>
        ))}
      </div>
      <div className="wa-pp-hours-tools mt-1 mb-2">
        {first && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => onChange(rows.map((r) => (r.open ? { open: true, shifts: first.shifts.map((s) => ({ ...s })) } : r)))}>
            Repetir o horário de {WEEKDAY_LONG[rows.indexOf(first)].toLowerCase()} nos dias marcados
          </button>
        )}
        {rows.some((r) => r.open) && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => onChange(rows.map((r) => ({ open: false, shifts: r.shifts })))}>Limpar (não sei)</button>
        )}
      </div>
    </fieldset>
  )
}

function StatusPill({ status }: { status: ProspectStatus }) {
  return <span className={`wa-pill ${STATUS_TONE[status]}`}>{STATUS_LABELS[status]}</span>
}

function ScoreBadge({ score }: { score: number }) {
  const tone = score >= 70 ? 'is-active' : score >= 45 ? 'is-setup' : ''
  return <span className={`wa-pill ${tone}`} title="Pontuação: chance de virar cliente (0 a 100)">{score} pts</span>
}

/* ---------- Faixa da meta ---------- */

function GoalBand({ plan, funnel, loading }: { plan: ReturnType<typeof goalPlan>; funnel: ReturnType<typeof funnelCounts>; loading: boolean }) {
  const pct = Math.min(100, (plan.active / plan.goal) * 100)
  const steps = [
    { label: 'Leads', value: funnel.total },
    { label: 'Contatados', value: funnel.contacted },
    { label: 'Responderam', value: funnel.replied },
    { label: 'Em teste', value: funnel.trial },
    { label: 'Ativos', value: funnel.active },
  ]
  return (
    <section className="wa-card wa-panel wa-pp-goal mb-6" aria-live="polite">
      <div className="wa-pp-goal-head">
        <div>
          <p className="wa-pp-goal-kicker">Meta do mês</p>
          <p className="wa-pp-goal-value">
            <strong>{loading ? '…' : <CountUp value={plan.active} />}</strong> de {plan.goal} lojas ativas
          </p>
          <p className="wa-pp-goal-sub">
            {plan.trialsPending > 0 && <>{number.format(plan.trialsPending)} em teste agora · </>}
            {plan.daysLeft} dia(s) restantes no mês
          </p>
        </div>
        <div className="wa-pp-goal-pace">
          {plan.missing === 0 ? (
            <p><strong>Meta no caminho 🎉</strong><br />Foque em ativar quem está em teste.</p>
          ) : (
            <p>
              Faça <strong>~{number.format(plan.contactsPerDay)} contatos novos por dia</strong>
              <br />
              <span>
                {number.format(plan.contactsNeeded)} no mês para mais {plan.missing} ativa(s) ·{' '}
                {plan.rates.measured ? 'taxas da sua lista' : 'taxas estimadas'} (resposta {percent.format(plan.rates.reply)}, teste {percent.format(plan.rates.trial)}, ativação {percent.format(plan.rates.activate)})
              </span>
            </p>
          )}
        </div>
      </div>
      <div className="wa-pp-goal-bar" role="progressbar" aria-valuemin={0} aria-valuemax={plan.goal} aria-valuenow={plan.active} aria-label="Lojas ativas">
        <i style={{ width: `${pct}%` }} />
      </div>
      <ol className="wa-pp-steps">
        {steps.map((s, i) => (
          <li key={s.label}>
            <strong>{number.format(s.value)}</strong>
            <span>{s.label}</span>
            {i > 0 && steps[i - 1].value > 0 && <em>{percent.format(s.value / steps[i - 1].value)}</em>}
          </li>
        ))}
      </ol>
      <p className="wa-pp-foot">Loja ativa = recebeu pedido nos últimos 7 dias (em teste ou paga), fora a Fabin.</p>
    </section>
  )
}

/* ---------- Modal de contato (mensagem pronta) ---------- */

/** Ritmo do WhatsApp hoje: primeiras mensagens enviadas, limite e último envio. */
interface Pace {
  sentToday: number
  cap: number
  lastWhatsAt: number | null
}

function ContactDialog({ prospect, pace, onClose, onTouched }: { prospect: Prospect; pace: Pace; onClose: () => void; onTouched: (p: Prospect) => void }) {
  const [angle, setAngle] = useState<MessageAngle>(() => defaultAngle(prospect))
  const compose = (a: MessageAngle) => messageFor(prospect, { sender: readLocal(SENDER_KEY), videoUrl: readLocal(VIDEO_KEY), angle: a })
  const [text, setText] = useState(() => compose(defaultAngle(prospect)))
  const pickAngle = (a: MessageAngle) => {
    setAngle(a)
    setText(compose(a)) // troca a abordagem: refaz o texto (edições feitas antes são descartadas)
    setCopied(false)
  }
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [copied, setCopied] = useState(false)
  const [manualChannel, setManualChannel] = useState(prospect.instagram ? 'instagram' : 'ligacao')
  const step = nextStep(prospect)
  const useInstagram = step?.channel === 'instagram' && Boolean(prospect.instagram)
  const wa = waLink(prospect.whatsApp, text)
  const firstWhats = prospect.touches === 0 && Boolean(wa) && !useInstagram
  const overCap = firstWhats && pace.sentToday >= pace.cap
  const gapSeconds = pace.lastWhatsAt === null ? null : Math.floor((Date.now() - pace.lastWhatsAt) / 1000)
  const tooSoon = Boolean(wa) && !useInstagram && gapSeconds !== null && gapSeconds < MIN_GAP_MINUTES * 60
  const timing = contactTiming(prospect.openingHours)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text)
      setCopied(true)
      return true
    } catch {
      setError('Não foi possível copiar. Selecione o texto e copie à mão.')
      return false
    }
  }

  const send = async (via: string) => {
    setError('')
    if (via === 'whatsapp' && wa) window.open(wa, '_blank', 'noopener')
    if (via === 'instagram') {
      await copy()
      window.open(instagramLink(prospect.instagram), '_blank', 'noopener')
    }
    setBusy(true)
    try {
      onTouched(await touchProspect(prospect.id, via, text, messageHasAngle(prospect) ? angle : undefined))
      onClose()
    } catch (err) {
      setError(errorText(err, 'A mensagem foi aberta, mas o contato não foi registrado.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div role="dialog" aria-modal="true" aria-labelledby="pp-contact-title" className="wa-card wa-dialog w-full max-w-lg shadow-2xl">
        <h2 id="pp-contact-title" className="text-lg font-semibold">{prospect.name}</h2>
        <p className="mt-1 text-sm text-[var(--text-muted)]">
          {step ? ((prospect.status === 'novo' || prospect.status === 'contatado') && prospect.touches < 4 ? `Toque ${prospect.touches + 1}: ${step.label}` : step.label) : 'Mensagem'} · {prospectSummary(prospect)}
        </p>
        {messageHasAngle(prospect) && (
          <div className="mt-4" role="radiogroup" aria-label="Abordagem da mensagem">
            <span className="wa-label">Abordagem</span>
            <div className="mt-1 flex flex-wrap gap-2">
              {MESSAGE_ANGLES.map((a) => (
                <button key={a.value} type="button" role="radio" aria-checked={angle === a.value} className={`wa-chip${angle === a.value ? ' is-active' : ''}`} title={a.hint} onClick={() => pickAngle(a.value)}>
                  {a.label}{a.value === defaultAngle(prospect) && ' · sugerida'}
                </button>
              ))}
            </div>
            <p className="mt-1 text-xs text-[var(--text-faint)]">{MESSAGE_ANGLES.find((a) => a.value === angle)?.hint}. Trocar refaz o texto.</p>
          </div>
        )}
        <label className="wa-field mt-4">
          <span className="wa-label">Mensagem (pode editar)</span>
          <textarea className="wa-input" rows={8} value={text} onChange={(e) => { setText(e.target.value); setCopied(false) }} />
        </label>
        {error && <p className="wa-alert mb-3" role="alert">{error}</p>}
        {overCap && (
          <p className="wa-alert is-warn mb-3">
            Você já mandou {pace.sentToday} primeira(s) mensagem(ns) hoje (limite {pace.cap}). Mensagens demais para quem não tem seu número salvo levam a denúncias e à restrição do WhatsApp. Prefira deixar este lead para amanhã.
          </p>
        )}
        {timing && timing.kind !== 'good' && (
          <p className="wa-alert is-warn mb-3">
            {timing.label} ({timing.today === 'fechado' ? 'hoje fechado' : `hoje ${timing.today}`}): a mensagem tende a ficar sem resposta. Melhor {timing.detail.replace(/^melhor /, '')}. Pode enviar assim mesmo ou deixar para lá.
          </p>
        )}
        {tooSoon && !overCap && (
          <p className="wa-alert is-warn mb-3">Última mensagem no WhatsApp há {gapSeconds} s. Espere uns {MIN_GAP_MINUTES} min entre envios: disparos em sequência parecem automáticos.</p>
        )}
        {!wa && !useInstagram && (
          <>
            <p className="wa-alert is-warn mb-3">Sem WhatsApp (celular) neste lead. Copie a mensagem e use o Instagram ou o telefone {prospect.phone ?? ''}.</p>
            <label className="wa-field"><span className="wa-label">Por onde você falou?</span>
              <select className="wa-input" value={manualChannel} onChange={(e) => setManualChannel(e.target.value)}>
                {CONTACT_CHANNELS.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
              </select>
            </label>
          </>
        )}
        <div className="wa-actions justify-end">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>Cancelar</button>
          <button type="button" className="wa-btn wa-btn-ghost" onClick={() => void copy()}>{copied ? 'Copiado ✓' : 'Copiar'}</button>
          {useInstagram && (
            <button type="button" className="wa-btn wa-btn-primary" disabled={busy} onClick={() => void send('instagram')}>Copiar e abrir Instagram</button>
          )}
          {wa && (
            <button type="button" className={`wa-btn ${useInstagram || overCap ? 'wa-btn-ghost' : 'wa-btn-primary'}`} disabled={busy} onClick={() => void send('whatsapp')}>{overCap ? 'Enviar mesmo assim' : 'Abrir WhatsApp'}</button>
          )}
          {!wa && !useInstagram && (
            <button type="button" className="wa-btn wa-btn-primary" disabled={busy} onClick={() => void send(manualChannel)}>Registrar contato</button>
          )}
        </div>
        <p className="mt-3 text-xs text-[var(--text-faint)]">Enviar registra o toque e agenda o próximo (D0 → D2 → D5 → D10; no D13, sem resposta, decida: perdido com retomada).</p>
      </div>
    </div>
  )
}

/* ---------- Sistema que o cliente já usa / perda ---------- */

/**
 * "Já usa outro sistema?" direto do cartão. Em `lost`, é a modal de "Perdido":
 * com o motivo "Já usa outro sistema" o nome do sistema é obrigatório e vai para o lead.
 */
function SystemDialog({ prospect, mode, forcePark = false, onClose, onSaved }: {
  prospect: Prospect
  mode: 'system' | 'lost'
  /** Veio de "mover para Usa outro sistema" (quadro/menu): já marca a mudança. */
  forcePark?: boolean
  onClose: () => void
  onSaved: (p: Prospect, msg: string) => void
}) {
  const initial = splitDigitalMenuName(prospect.digitalMenuName)
  const [answer, setAnswer] = useState<'sim' | 'nao' | ''>(mode === 'lost' ? (prospect.digitalMenu ?? '') : forcePark ? 'sim' : (prospect.digitalMenu ?? 'sim'))
  const [choice, setChoice] = useState(initial.choice)
  const [other, setOther] = useState(initial.other)
  const [reason, setReason] = useState(mode === 'lost' ? (prospect.lostReason && LOST_REASONS.includes(prospect.lostReason) ? prospect.lostReason : '') : '')
  const [reasonText, setReasonText] = useState(mode === 'lost' && prospect.lostReason && !LOST_REASONS.includes(prospect.lostReason) ? prospect.lostReason : '')
  const [recontact, setRecontact] = useState<number | null>(null) // null = sugestão do motivo
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  // "Usa outro sistema": no modo sistema, só para quem ainda não está conversando (novo, contatado, perdido).
  const [park, setPark] = useState(forcePark || PARKABLE_STATUSES.includes(prospect.status) || prospect.status === 'outro_sistema')
  const needsSystem = mode === 'system' ? answer === 'sim' : reason === LOST_REASON_OTHER_SYSTEM
  const parking = mode === 'lost' ? needsSystem : answer === 'sim' && park && prospect.status !== 'outro_sistema'
  const recontactDays = recontact ?? (parking ? OTHER_SYSTEM_RECONTACT_DAYS : RECONTACT_BY_REASON[reason] ?? 0)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setError('')
    const name = digitalMenuNameFrom(choice, other)
    if (needsSystem && !name) {
      setError(choice === 'outro' ? 'Digite o nome do sistema que o cliente usa.' : 'Escolha o sistema que o cliente usa (ou "Outro" e digite o nome).')
      return
    }
    if (mode === 'lost' && !reason) {
      setError('Escolha o motivo da perda.')
      return
    }
    const recontactInput: ProspectInput = recontactDays > 0 ? { nextActionAt: `${addDaysInput(recontactDays)}T12:00:00Z` } : { clearNextAction: true }
    const input: ProspectInput = mode === 'system'
      ? { digitalMenu: answer, digitalMenuName: answer === 'sim' ? name : '', ...(parking ? { status: 'outro_sistema' as const, ...recontactInput } : {}) }
      : {
          // "Já usa outro sistema" não é perda: vai para a categoria própria, para retomar depois.
          status: needsSystem ? 'outro_sistema' : 'perdido',
          lostReason: reason === 'Outro' ? reasonText.trim() || 'Outro' : reason,
          ...(recontactDays > 0 ? { nextActionAt: `${addDaysInput(recontactDays)}T12:00:00Z` } : { clearNextAction: true }),
          ...(needsSystem ? { digitalMenu: 'sim' as const, digitalMenuName: name } : {}),
        }
    setBusy(true)
    try {
      const saved = await updateProspect(prospect.id, input)
      const summary = digitalMenuSummary(saved)
      const retake = saved.nextActionAt && (saved.status === 'perdido' || saved.status === 'outro_sistema') ? ` · retomar em ${dateFmt.format(new Date(saved.nextActionAt))}` : ''
      onSaved(saved, saved.status !== prospect.status
        ? `${saved.name}: ${STATUS_LABELS[saved.status]}${summary ? ` · ${summary}` : ''}${retake}.`
        : `${saved.name}: ${summary ?? 'cardápio digital não informado'}${retake}.`)
      onClose()
    } catch (err) {
      setError(errorText(err, 'Não foi possível salvar.'))
    } finally {
      setBusy(false)
    }
  }

  const systemFields = (
    <>
      <label className="wa-field"><span className="wa-label">Qual sistema? *</span>
        <select className="wa-input" required value={choice} onChange={(e) => setChoice(e.target.value)} autoFocus={mode === 'system'}>
          <option value="">— escolha —</option>
          {DIGITAL_MENU_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
      </label>
      {choice === 'outro' && (
        <label className="wa-field"><span className="wa-label">Nome do sistema *</span>
          <input className="wa-input" required maxLength={60} placeholder="ex.: Delivery Direto" value={other} onChange={(e) => setOther(e.target.value)} autoFocus />
        </label>
      )}
    </>
  )

  const recontactField = (
    <label className="wa-field"><span className="wa-label">Retomar o contato</span>
      <select className="wa-input" value={recontactDays} onChange={(e) => setRecontact(Number(e.target.value))}>
        {RECONTACT_OPTIONS.map((d) => <option key={d} value={d}>{d === 0 ? 'Não retomar' : `Em ${d} dias (${dateFmt.format(new Date(`${addDaysInput(d)}T12:00:00Z`))})`}</option>)}
      </select>
      <span className="mt-1 text-xs text-[var(--text-faint)]">
        {parking ? 'Na data, o lead volta à fila de hoje com uma mensagem de comparação com o sistema dele.' : 'Na data, o lead volta à fila de hoje com uma mensagem de retomada.'}
      </span>
    </label>
  )

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <form role="dialog" aria-modal="true" aria-labelledby="pp-system-title" className="wa-card wa-dialog w-full max-w-md shadow-2xl" onSubmit={submit}>
        <h2 id="pp-system-title" className="text-lg font-semibold">{mode === 'lost' ? `Marcar ${prospect.name} como perdido?` : `${prospect.name} já usa outro sistema?`}</h2>
        <p className="mt-1 text-sm text-[var(--text-muted)]">
          {mode === 'lost' ? 'Se ele já usa outro sistema, informe qual: fica guardado para comparações.' : 'Guardamos o sistema para comparar com o WaDelivery depois (aba Leads e Comparativo).'}
        </p>
        <div className="mt-4">
          {mode === 'system' ? (
            <>
              <label className="wa-field"><span className="wa-label">Já possui cardápio digital ou sistema de pedidos?</span>
                <select className="wa-input" value={answer} onChange={(e) => setAnswer(e.target.value as 'sim' | 'nao' | '')}>
                  <option value="sim">Sim, usa outro sistema</option>
                  <option value="nao">Não usa nenhum</option>
                  <option value="">Não sei</option>
                </select>
              </label>
              {answer === 'sim' && systemFields}
              {answer === 'sim' && prospect.status !== 'outro_sistema' && (
                <label className="mb-3 flex items-start gap-2 text-sm">
                  <input type="checkbox" className="mt-1" checked={park} onChange={(e) => setPark(e.target.checked)} />
                  <span>
                    Mover para “Usa outro sistema” (sai da cadência e do quadro principal)
                    {!PARKABLE_STATUSES.includes(prospect.status) && <span className="block text-xs text-[var(--text-faint)]">Este lead está em “{STATUS_LABELS[prospect.status]}”: deixe desmarcado se a conversa continua.</span>}
                  </span>
                </label>
              )}
              {parking && recontactField}
            </>
          ) : (
            <>
              <label className="wa-field"><span className="wa-label">Motivo *</span>
                <select className="wa-input" required value={reason} onChange={(e) => setReason(e.target.value)} autoFocus>
                  <option value="">— escolha —</option>
                  {LOST_REASONS.map((r) => <option key={r} value={r}>{r}</option>)}
                </select>
              </label>
              {reason === 'Outro' && (
                <label className="wa-field"><span className="wa-label">Qual motivo?</span>
                  <input className="wa-input" maxLength={200} value={reasonText} onChange={(e) => setReasonText(e.target.value)} />
                </label>
              )}
              {needsSystem && <p className="wa-alert is-ok mb-3">Não conta como perda: o lead vai para “Usa outro sistema”, fora do controle principal, para retomar depois.</p>}
              {needsSystem && systemFields}
              {reason && recontactField}
            </>
          )}
        </div>
        {error && <p className="wa-alert mb-3" role="alert">{error}</p>}
        <div className="wa-actions justify-end">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>Cancelar</button>
          <button type="submit" className="wa-btn wa-btn-primary" disabled={busy}>{busy ? 'Salvando…' : parking ? 'Mover para “Usa outro sistema”' : mode === 'lost' ? 'Marcar como perdido' : 'Salvar'}</button>
        </div>
      </form>
    </div>
  )
}

/* ---------- Chamada de implantação marcada ---------- */

function ScheduleDialog({ prospect, onClose, onSaved }: { prospect: Prospect; onClose: () => void; onSaved: (p: Prospect, msg: string) => void }) {
  const current = prospect.status === 'agendado' && prospect.nextActionAt ? new Date(Date.parse(prospect.nextActionAt) - 3 * 3_600_000).toISOString() : ''
  const [day, setDay] = useState(current ? current.slice(0, 10) : addDaysInput(1))
  const [time, setTime] = useState(current ? current.slice(11, 16) : (dayContactPlan(prospect.openingHours, addDaysInput(1))?.suggestion ?? '10:00'))
  const plan = dayContactPlan(prospect.openingHours, day)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setError('')
    const when = new Date(`${day}T${time || '10:00'}:00-03:00`)
    if (Number.isNaN(when.getTime())) {
      setError('Informe o dia e a hora da chamada.')
      return
    }
    setBusy(true)
    try {
      const saved = await updateProspect(prospect.id, { status: 'agendado', nextActionAt: when.toISOString() })
      onSaved(saved, `${saved.name}: chamada marcada para ${dateTimeFmt.format(when)}.`)
      onClose()
    } catch (err) {
      setError(errorText(err, 'Não foi possível marcar a chamada.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <form role="dialog" aria-modal="true" aria-labelledby="pp-schedule-title" className="wa-card wa-dialog w-full max-w-md shadow-2xl" onSubmit={submit}>
        <h2 id="pp-schedule-title" className="text-lg font-semibold">Chamada com {prospect.name}</h2>
        <p className="mt-1 text-sm text-[var(--text-muted)]">15 minutos para montar o cardápio junto (roteiro na aba Estratégia). No dia, o lead aparece na fila de hoje com a mensagem de confirmação.</p>
        <div className="wa-pp-contact-grid mt-4">
          <label className="wa-field"><span className="wa-label">Dia *</span><input className="wa-input" type="date" required min={todayInput()} value={day} onChange={(e) => setDay(e.target.value)} autoFocus /></label>
          <label className="wa-field"><span className="wa-label">Hora</span><input className="wa-input" type="time" step={900} value={time} onChange={(e) => setTime(e.target.value)} /></label>
        </div>
        {plan ? (
          <p className="mb-3 text-xs text-[var(--text-muted)]">
            Neste dia a loja funciona: <strong>{plan.hours}</strong>.{' '}
            {plan.windows ? <>Horários calmos: {plan.windows}.</> : 'Sem horário calmo nesse dia: prefira outro.'}
            {plan.suggestion && plan.suggestion !== time && (
              <> <button type="button" className="underline" onClick={() => setTime(plan.suggestion!)}>Usar {plan.suggestion}</button></>
            )}
          </p>
        ) : (
          <p className="mb-3 text-xs text-[var(--text-faint)]">Informe o horário de funcionamento no lead (Editar) para ver os horários calmos do dia.</p>
        )}
        {error && <p className="wa-alert mb-3" role="alert">{error}</p>}
        <div className="wa-actions justify-end">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>Cancelar</button>
          <button type="submit" className="wa-btn wa-btn-primary" disabled={busy}>{busy ? 'Salvando…' : 'Marcar chamada'}</button>
        </div>
      </form>
    </div>
  )
}

/* ---------- Modal de edição / cadastro manual ---------- */

function ProspectForm({ prospect, prospects, stores, onClose, onSaved, onOpenExisting }: {
  prospect: Prospect | null
  prospects: Prospect[]
  stores: PlatformStore[]
  onClose: () => void
  onSaved: (p: Prospect) => void
  onOpenExisting: (p: Prospect) => void
}) {
  const [form, setForm] = useState(() => ({
    name: prospect?.name ?? '',
    segment: prospect?.segment ?? '',
    city: prospect?.city ?? '',
    state: prospect?.state ?? '',
    whatsApp: prospect?.whatsApp ? prospect.whatsApp.replace(/^55/, '') : '',
    phone: prospect?.phone ?? '',
    instagram: prospect?.instagram ?? '',
    website: prospect?.website ?? '',
    status: (prospect?.status ?? 'novo') as ProspectStatus,
    lostReason: prospect?.lostReason ?? '',
    nextActionAt: prospect?.nextActionAt ? prospect.nextActionAt.slice(0, 10) : '',
    notes: prospect?.notes ?? '',
    platformStoreId: prospect?.platformStoreId ?? '',
    digitalMenu: (prospect?.digitalMenu ?? '') as '' | 'sim' | 'nao',
    // Chave conhecida vai no seletor; texto livre ("Outro") vai no campo.
    digitalMenuChoice: splitDigitalMenuName(prospect?.digitalMenuName).choice,
    digitalMenuOther: splitDigitalMenuName(prospect?.digitalMenuName).other,
    foundVia: prospect?.foundVia ?? '',
    touches: String(prospect?.touches ?? 0),
    lastContactAt: prospect?.lastContactAt ? new Date(Date.parse(prospect.lastContactAt) - 3 * 3_600_000).toISOString().slice(0, 10) : todayInput(),
    lastChannel: prospect?.lastChannel ?? 'whatsapp',
  }))
  const [hoursRows, setHoursRows] = useState<DayInput[]>(() => hoursToRows(prospect?.openingHours))
  const initialContact = useMemo(() => ({ touches: form.touches, lastContactAt: form.lastContactAt, lastChannel: form.lastChannel }), []) // eslint-disable-line react-hooks/exhaustive-deps
  const touches = Number(form.touches)
  const contactChanged = prospect
    ? form.touches !== initialContact.touches || (touches > 0 && (form.lastContactAt !== initialContact.lastContactAt || form.lastChannel !== initialContact.lastChannel))
    : touches > 0
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  // Informou agora que usa outro sistema (lead novo ou que ainda não tinha): oferece mover para "Usa outro sistema".
  const [parkOther, setParkOther] = useState(true)
  const offerPark = form.digitalMenu === 'sim' && prospect?.digitalMenu !== 'sim' && PARKABLE_STATUSES.includes(form.status)
  const parking = offerPark && parkOther
  /** Confirmou "Salvar mesmo assim" com a lista de parecidos à vista (ou o servidor recusou por duplicado). */
  const [dupConfirm, setDupConfirm] = useState<'none' | 'asked' | 'allowed'>('none')
  const [serverDup, setServerDup] = useState('')
  const duplicates = useMemo(
    () => (form.name.trim().length >= 3 || form.whatsApp || form.instagram ? findDuplicates(prospects, form, prospect?.id) : []),
    [prospects, form, prospect?.id],
  )
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  useEffect(() => {
    if (duplicates.length === 0 && !serverDup) setDupConfirm('none')
  }, [duplicates.length, serverDup])

  const submit = async (e: FormEvent | null, allowDup = false) => {
    e?.preventDefault()
    setError('')
    const systemName = digitalMenuNameFrom(form.digitalMenuChoice, form.digitalMenuOther)
    if (form.digitalMenu === 'sim' && !systemName) {
      setError(form.digitalMenuChoice === 'outro' ? 'Informe o nome do sistema que o cliente usa.' : 'Escolha qual sistema o cliente usa (ou "Outro" e digite o nome).')
      return
    }
    const dupAllowed = allowDup || dupConfirm === 'allowed'
    // Só o cadastro novo exige confirmação; na edição o aviso apenas informa.
    if (!prospect && (duplicates.length > 0 || serverDup) && !dupAllowed) {
      setDupConfirm('asked')
      setError('')
      return
    }
    const hours = rowsToHours(hoursRows)
    if (hours === null) {
      setError('Horário de funcionamento: preencha abertura e fechamento de cada turno, sem turnos sobrepostos nem início igual ao fim.')
      return
    }
    // Sem dias marcados e com um texto do mapa fora do padrão, mantém o texto (não envia).
    const keepOriginalHours = hours === '' && Boolean(prospect?.openingHours) && !parseOpeningHours(prospect?.openingHours)
    if (form.status === 'agendado' && !form.nextActionAt) {
      setError('Informe a data da chamada.')
      return
    }
    if (contactChanged && touches > 0 && form.lastContactAt > todayInput()) {
      setError('A data do último contato não pode ser no futuro.')
      return
    }
    setBusy(true)
    const input: ProspectInput = {
      name: form.name,
      segment: form.segment,
      city: form.city,
      state: form.state,
      whatsApp: form.whatsApp,
      phone: form.phone,
      instagram: form.instagram,
      website: form.website,
      status: parking ? 'outro_sistema' : form.status,
      lostReason: form.status === 'perdido' ? form.lostReason : '',
      digitalMenu: form.digitalMenu,
      digitalMenuName: form.digitalMenu === 'sim' ? systemName : '',
      notes: form.notes,
      ...(keepOriginalHours ? {} : { openingHours: hours }),
      foundVia: form.foundVia,
      ...(!prospect && dupAllowed ? { allowDuplicate: true } : {}),
      // Com contato informado e sem data escolhida, o servidor calcula o próximo toque pela cadência.
      ...(form.nextActionAt
        ? { nextActionAt: `${form.nextActionAt}T12:00:00Z` }
        : parking
          ? { nextActionAt: `${addDaysInput(OTHER_SYSTEM_RECONTACT_DAYS)}T12:00:00Z` }
          : contactChanged && touches > 0 ? {} : { clearNextAction: true }),
      ...(contactChanged ? { touches, ...(touches > 0 ? { lastContactAt: dayToIso(form.lastContactAt), lastChannel: form.lastChannel } : {}) } : {}),
      ...(form.platformStoreId ? { platformStoreId: form.platformStoreId } : { clearPlatformStore: true }),
    }
    try {
      onSaved(prospect ? await updateProspect(prospect.id, input) : await createProspect(input))
      onClose()
    } catch (err) {
      if (err instanceof ApiError && err.status === 409 && err.message.startsWith('Esta loja já está na lista')) {
        // O servidor achou um parecido que a lista do navegador não tinha (ex.: outro aparelho).
        setServerDup(err.message)
        setDupConfirm('asked')
        return
      }
      setError(errorText(err, 'Não foi possível salvar o lead.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <form role="dialog" aria-modal="true" aria-labelledby="pp-form-title" className="wa-card wa-dialog w-full max-w-2xl max-h-[92vh] overflow-y-auto shadow-2xl" onSubmit={submit}>
        <h2 id="pp-form-title" className="text-lg font-semibold">{prospect ? 'Editar lead' : 'Adicionar lead'}</h2>
        {!prospect && (
          <p className="mt-1 text-sm text-[var(--text-muted)]">
            Achou a loja por conta própria (Instagram, indicação, passou na frente)? Cadastre aqui. Se já falou com ela, informe em “Contato já feito”: o lead entra na cadência no passo certo e o próximo contato é agendado.
          </p>
        )}
        {prospect?.source === 'osm' && (
          <p className="mt-1 text-xs text-[var(--text-faint)]">
            Encontrado no OpenStreetMap em {prospect.placeFetchedAt ? dateFmt.format(new Date(prospect.placeFetchedAt)) : '—'}.{' '}
            {prospect.mapsUrl && <a className="underline" href={prospect.mapsUrl} target="_blank" rel="noreferrer">Ver no mapa</a>} ·{' '}
            <a className="underline" href={googleMapsSearchUrl(prospect)} target="_blank" rel="noreferrer">Procurar no Google Maps</a> ·{' '}
            <a className="underline" href={instagramSearchUrl(prospect)} target="_blank" rel="noreferrer">Procurar o Instagram</a>
          </p>
        )}
        <div className="wa-pp-form mt-4">
          <label className="wa-field wa-pp-span2"><span className="wa-label">Nome da loja *</span><input className="wa-input" required maxLength={150} value={form.name} onChange={set('name')} /></label>
          <label className="wa-field"><span className="wa-label">Segmento</span>
            <select className="wa-input" value={form.segment} onChange={set('segment')}>
              <option value="">—</option>
              {STORE_SEGMENTS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
            </select>
          </label>
          <label className="wa-field"><span className="wa-label">Situação</span>
            <select className="wa-input" value={form.status} onChange={set('status')}>
              {STATUS_ORDER.map((s) => <option key={s} value={s}>{STATUS_LABELS[s]}</option>)}
            </select>
          </label>
          <label className="wa-field"><span className="wa-label">Cidade</span><input className="wa-input" maxLength={80} value={form.city} onChange={set('city')} /></label>
          <label className="wa-field"><span className="wa-label">UF</span><input className="wa-input" maxLength={2} value={form.state} onChange={set('state')} /></label>
          <label className="wa-field"><span className="wa-label">WhatsApp (celular com DDD)</span><input className="wa-input" inputMode="tel" placeholder="19 99999-8888" value={form.whatsApp} onChange={set('whatsApp')} /></label>
          <label className="wa-field"><span className="wa-label">Telefone</span><input className="wa-input" inputMode="tel" maxLength={30} value={form.phone} onChange={set('phone')} /></label>
          <label className="wa-field"><span className="wa-label">Instagram</span><input className="wa-input" placeholder="@loja" value={form.instagram} onChange={set('instagram')} /></label>
          <label className="wa-field"><span className="wa-label">Site</span><input className="wa-input" value={form.website} onChange={set('website')} /></label>
          {form.status === 'perdido' && (
            <label className="wa-field"><span className="wa-label">Motivo da perda</span>
              <select className="wa-input" value={form.lostReason} onChange={set('lostReason')}>
                <option value="">—</option>
                {LOST_REASONS.map((r) => <option key={r} value={r}>{r}</option>)}
              </select>
            </label>
          )}
          <label className="wa-field"><span className="wa-label">Já possui cardápio digital?</span>
            <select className="wa-input" value={form.digitalMenu} onChange={set('digitalMenu')}>
              {DIGITAL_MENU_ANSWERS.map((a) => <option key={a.value} value={a.value}>{a.label}</option>)}
            </select>
          </label>
          {form.digitalMenu === 'sim' && (
            <label className="wa-field"><span className="wa-label">Qual sistema? *</span>
              <select className="wa-input" required value={form.digitalMenuChoice} onChange={set('digitalMenuChoice')}>
                <option value="">— escolha —</option>
                {DIGITAL_MENU_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </select>
            </label>
          )}
          {form.digitalMenu === 'sim' && form.digitalMenuChoice === 'outro' && (
            <label className="wa-field"><span className="wa-label">Nome do sistema *</span>
              <input className="wa-input" required maxLength={60} placeholder="ex.: Delivery Direto" value={form.digitalMenuOther} onChange={set('digitalMenuOther')} />
            </label>
          )}
          {offerPark && (
            <label className="wa-pp-span2 mb-3 flex items-start gap-2 text-sm">
              <input type="checkbox" className="mt-1" checked={parkOther} onChange={(e) => setParkOther(e.target.checked)} />
              <span>
                Mover para “Usa outro sistema”: sai da cadência e do quadro principal e volta à fila {form.nextActionAt ? 'na data de “Retomar contato em”' : `em ${OTHER_SYSTEM_RECONTACT_DAYS} dias`}.
              </span>
            </label>
          )}
          <label className="wa-field"><span className="wa-label">Onde encontrou</span>
            <select className="wa-input" value={form.foundVia} onChange={set('foundVia')}>
              <option value="">—</option>
              {FOUND_VIA_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
            </select>
          </label>
          <HoursEditor rows={hoursRows} onChange={setHoursRows} original={prospect?.openingHours ?? null} />
          <fieldset className="wa-pp-span2 wa-pp-contact">
            <legend className="wa-label">Contato já feito</legend>
            <div className="wa-pp-contact-grid">
              <label className="wa-field"><span className="wa-label">Contatos feitos</span>
                <select className="wa-input" value={form.touches} onChange={set('touches')}>
                  <option value="0">Nenhum ainda</option>
                  <option value="1">1 (primeira mensagem/conversa)</option>
                  <option value="2">2</option>
                  <option value="3">3</option>
                  <option value="4">4 (cadência completa)</option>
                  {Number(initialContact.touches) > 4 && <option value={initialContact.touches} disabled>{initialContact.touches} (registrados)</option>}
                </select>
              </label>
              {touches > 0 && (
                <>
                  <label className="wa-field"><span className="wa-label">Último contato em</span>
                    <input className="wa-input" type="date" max={todayInput()} value={form.lastContactAt} onChange={set('lastContactAt')} />
                  </label>
                  <label className="wa-field"><span className="wa-label">Por onde</span>
                    <select className="wa-input" value={form.lastChannel} onChange={set('lastChannel')}>
                      {CONTACT_CHANNELS.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
                    </select>
                  </label>
                </>
              )}
            </div>
            {contactChanged && touches > 0 && (
              <p className="text-xs text-[var(--text-faint)]">
                {form.status === 'novo' || form.status === 'contatado'
                  ? `Vai para “Contatado”${form.nextActionAt ? '' : ' e o próximo toque é agendado pela cadência a partir do último contato (se já passou, entra na fila de hoje)'}. Se a loja já respondeu, escolha “Respondeu” ou “Chamada marcada” em Situação.`
                  : 'A situação escolhida é mantida; o contato fica registrado.'}
              </p>
            )}
          </fieldset>
          <label className="wa-field"><span className="wa-label">{form.status === 'agendado' ? 'Data da chamada *' : form.status === 'perdido' || form.status === 'outro_sistema' || parking ? 'Retomar contato em' : 'Próximo contato'}</span><input className="wa-input" type="date" required={form.status === 'agendado'} value={form.nextActionAt} onChange={set('nextActionAt')} /></label>
          <label className="wa-field"><span className="wa-label">Loja cadastrada</span>
            <select className="wa-input" value={form.platformStoreId} onChange={set('platformStoreId')}>
              <option value="">— nenhuma —</option>
              {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
            </select>
          </label>
          <label className="wa-field wa-pp-span2"><span className="wa-label">Observações</span><textarea className="wa-input" rows={3} maxLength={2000} value={form.notes} onChange={set('notes')} /></label>
        </div>
        {(duplicates.length > 0 || serverDup) && (
          <div className={`wa-alert is-warn mb-3 wa-pp-dups${dupConfirm === 'asked' ? ' is-asked' : ''}`} role={dupConfirm === 'asked' ? 'alert' : 'status'}>
            <strong>{prospect ? 'Parece outro lead da lista:' : 'Esta loja parece já estar na lista:'}</strong>
            <ul>
              {duplicates.slice(0, 5).map((d) => (
                <li key={d.prospect.id}>
                  <button type="button" className="underline" onClick={() => onOpenExisting(d.prospect)}>{d.prospect.name}</button>
                  {' '}({[d.prospect.city, STATUS_LABELS[d.prospect.status], d.reason].filter(Boolean).join(' · ')}{d.prospect.touches > 0 ? ` · ${d.prospect.touches} toque(s)` : ''})
                </li>
              ))}
              {serverDup && duplicates.length === 0 && <li>{serverDup}</li>}
            </ul>
            {dupConfirm === 'asked' && <p className="mt-1">Abra o existente para não contatar a mesma loja duas vezes, ou salve mesmo assim se for outra loja (filial, homônimo).</p>}
          </div>
        )}
        {error && <p className="wa-alert mb-3" role="alert">{error}</p>}
        <div className="wa-actions justify-end">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>Cancelar</button>
          {dupConfirm === 'asked' ? (
            <button type="button" className="wa-btn wa-btn-ghost" disabled={busy} onClick={() => { setDupConfirm('allowed'); void submit(null, true) }}>Salvar mesmo assim</button>
          ) : (
            <button type="submit" className="wa-btn wa-btn-primary" disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
          )}
        </div>
      </form>
    </div>
  )
}

/* ---------- Página ---------- */

export default function ProspeccaoClient() {
  const [tab, setTabState] = useState<Tab>('hoje')
  useEffect(() => {
    const saved = readLocal(TAB_KEY) as Tab
    if (TABS.some((t) => t.id === saved)) setTabState(saved)
  }, [])
  const setTab = (t: Tab) => {
    setTabState(t)
    try { localStorage.setItem(TAB_KEY, t) } catch { /* navegador sem armazenamento */ }
  }
  const [prospects, setProspects] = useState<Prospect[]>([])
  const [stores, setStores] = useState<PlatformStore[]>([])
  const [activity, setActivity] = useState<Map<string, PlatformStoreActivity>>(new Map())
  const [searchStatus, setSearchStatus] = useState<ProspectSearchStatus | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [contact, setContact] = useState<Prospect | null>(null)
  const [editing, setEditing] = useState<Prospect | 'new' | null>(null)
  const [system, setSystem] = useState<{ prospect: Prospect; mode: 'system' | 'lost'; forcePark?: boolean } | null>(null)
  const [schedule, setSchedule] = useState<Prospect | null>(null)
  const [history, setHistory] = useState<Prospect | null>(null)
  const { ask, dialog } = useConfirmDialog()

  const load = useCallback(async () => {
    setLoading(true)
    const [pr, st, ov, ss] = await Promise.allSettled([fetchProspects(), fetchPlatformStores(), fetchPlatformOverview(), fetchProspectSearchStatus()])
    const storeList = st.status === 'fulfilled' ? st.value : []
    const activityMap = new Map((ov.status === 'fulfilled' ? ov.value : []).map((a) => [a.platformStoreId, a]))
    let list = pr.status === 'fulfilled' ? pr.value : []
    setStores(storeList)
    setActivity(activityMap)
    setSearchStatus(ss.status === 'fulfilled' ? ss.value : null)
    setError(pr.status === 'rejected' ? errorText(pr.reason, 'Não foi possível carregar os leads.') : '')

    // Lead ligado a uma loja que já recebe pedidos vira "Ativo" sozinho.
    const now = new Date()
    const toActivate = list.filter((p) => {
      if (!p.platformStoreId || p.status === 'ativo' || p.status === 'nao_contatar') return false
      const store = storeList.find((s) => s.id === p.platformStoreId)
      return store ? isActiveStore(store, activityMap.get(store.id), now) : false
    })
    if (toActivate.length) {
      const updated = await Promise.allSettled(toActivate.map((p) => updateProspect(p.id, { status: 'ativo' })))
      const byId = new Map(updated.flatMap((r) => (r.status === 'fulfilled' ? [[r.value.id, r.value] as const] : [])))
      list = list.map((p) => byId.get(p.id) ?? p)
    }
    setProspects(list)
    setLoading(false)
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const upsert = useCallback((p: Prospect) => {
    setProspects((list) => (list.some((x) => x.id === p.id) ? list.map((x) => (x.id === p.id ? p : x)) : [p, ...list]))
  }, [])

  const now = useMemo(() => new Date(), [prospects, stores]) // eslint-disable-line react-hooks/exhaustive-deps
  const funnel = useMemo(() => funnelCounts(prospects), [prospects])
  const plan = useMemo(() => {
    const active = stores.filter((s) => isActiveStore(s, activity.get(s.id), now)).length
    const trials = stores.filter((s) => isTrialPending(s, activity.get(s.id), now)).length
    return goalPlan(active, trials, funnel, now, MONTH_GOAL)
  }, [stores, activity, funnel, now])
  const [dailyCap, setDailyCap] = useState(DEFAULT_DAILY_FIRST_CONTACTS)
  useEffect(() => { setDailyCap(readDailyCap(readLocal(DAILY_CAP_KEY))) }, [])
  // Perto de mim: ponto de partida, "mais perto primeiro" e foco por segmento (só no navegador).
  const [origin, setOriginState] = useState<ProspectOrigin | null>(null)
  const [nearFirst, setNearFirstState] = useState(false)
  const [focus, setFocusState] = useState('')
  useEffect(() => {
    setOriginState(readOrigin(readLocal(ORIGIN_KEY)))
    setNearFirstState(readLocal(NEAR_FIRST_KEY) === '1')
    setFocusState(readLocal(FOCUS_KEY))
  }, [])
  const near: NearPrefs = {
    origin,
    nearFirst: nearFirst && origin !== null,
    focus,
    setOrigin: (o) => { setOriginState(o); writeLocal(ORIGIN_KEY, o ? JSON.stringify(o) : '') },
    setNearFirst: (on) => { setNearFirstState(on); writeLocal(NEAR_FIRST_KEY, on ? '1' : '0') },
    setFocus: (v) => { setFocusState(v); writeLocal(FOCUS_KEY, v) },
  }
  const pace = useMemo<Pace>(() => ({ sentToday: firstContactsToday(prospects, now), cap: dailyCap, lastWhatsAt: lastWhatsAppAt(prospects) }), [prospects, now, dailyCap])
  // Novos da fila = o que ainda cabe no limite de hoje; os vencidos (quem já está na conversa) entram sempre.
  // Com foco/“mais perto primeiro”, os novos que cabem no limite do dia são escolhidos por segmento e distância.
  const queue = useMemo(() => todayQueue(prospects, now, 60, Math.max(0, pace.cap - pace.sentToday), {
    filter: focus ? (p) => matchesSegment(p, focus) : undefined,
    compare: nearFirst && origin ? compareByDistance(origin) : undefined,
  }), [prospects, now, pace, focus, nearFirst, origin])

  const [locating, setLocating] = useState(false)
  const locate = async (retryFailed = false) => {
    setLocating(true)
    let located = 0
    let failed = 0
    try {
      // Uma rodada por chamada no servidor; repete enquanto houver progresso.
      for (let round = 0; round < 40; round++) {
        const r = await locateProspects(retryFailed && round === 0)
        r.updated.forEach(upsert)
        located += r.located
        failed += r.failed
        if (r.remaining === 0 || r.updated.length === 0) break
        setNotice(`Localizando leads… ${located} localizado(s), faltam ${r.remaining}.`)
      }
      setNotice(`Localização concluída: ${located} lead(s) localizado(s)${failed ? `, ${failed} sem endereço encontrado (complete o endereço em “Editar”)` : ''}.`)
    } catch (err) {
      setNotice(errorText(err, 'Não foi possível localizar os leads agora.'))
    } finally {
      setLocating(false)
    }
  }

  const setStatus = async (p: Prospect, status: ProspectStatus) => {
    if (status === 'perdido') {
      setSystem({ prospect: p, mode: 'lost' })
      return
    }
    if (status === 'agendado') {
      setSchedule(p)
      return
    }
    if (status === 'outro_sistema') {
      setSystem({ prospect: p, mode: 'system', forcePark: true })
      return
    }
    if (status === 'nao_contatar' && (await ask({ title: `Não contatar ${p.name}?`, message: 'O lead sai da fila e o contato fica bloqueado até você mudar a situação.', danger: true, confirmLabel: 'Não contatar' })) === null) return
    try {
      upsert(await updateProspect(p.id, { status }))
      setNotice(`${p.name}: ${STATUS_LABELS[status]}.`)
    } catch (err) {
      setNotice(errorText(err, 'Não foi possível mudar a situação.'))
    }
  }

  const remove = async (p: Prospect) => {
    if ((await ask({ title: `Excluir ${p.name}?`, message: 'O lead e o histórico de contatos somem da lista. Para não contatar mais, prefira “Não contatar”.', danger: true, confirmLabel: 'Excluir' })) === null) return
    try {
      await deleteProspect(p.id)
      setProspects((list) => list.filter((x) => x.id !== p.id))
    } catch (err) {
      setNotice(errorText(err, 'Não foi possível excluir.'))
    }
  }

  const copyLink = async (p: Prospect) => {
    try {
      await navigator.clipboard.writeText(signupLink(p))
      setNotice(`Link de cadastro de ${p.name} copiado. A loja criada por ele aparece ligada a este lead.`)
    } catch {
      setNotice(signupLink(p))
    }
  }

  const refresh = async (p: Prospect) => {
    try {
      upsert(await refreshProspect(p.id))
      setNotice(`${p.name}: dados atualizados do OpenStreetMap.`)
    } catch (err) {
      setNotice(errorText(err, 'Não foi possível atualizar os dados agora.'))
    }
  }

  const storeOf = (id: string | null) => (id ? stores.find((s) => s.id === id) : undefined)
  const actions = { setStatus, remove, copyLink, refresh, storeOf, contact: setContact, edit: (p: Prospect) => setEditing(p), system: (p: Prospect) => setSystem({ prospect: p, mode: 'system' }), history: setHistory, origin, upsert }

  return (
    <AdminShell
      title="Prospecção"
      subtitle="Quem abordar hoje, com qual mensagem, e quanto falta para a meta"
      actions={
        <div className="flex gap-2">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={() => setEditing('new')}>+ Adicionar lead</button>
          <button type="button" onClick={() => void load()} disabled={loading} className="wa-btn wa-btn-ghost"><span className={`wa-dash-refresh${loading ? ' is-spinning' : ''}`} aria-hidden>↻</span>{loading ? 'Atualizando…' : 'Atualizar'}</button>
        </div>
      }
      contentClassName="wa-fx"
    >
      <GoalBand plan={plan} funnel={funnel} loading={loading} />

      {error && <p className="wa-alert mb-4" role="alert">{error}</p>}
      {notice && (
        <p className="wa-alert is-ok mb-4" role="status">
          {notice}{' '}
          <button type="button" className="underline" onClick={() => setNotice('')}>fechar</button>
        </p>
      )}

      <div className="wa-tabs" role="tablist" aria-label="Seções da prospecção">
        {TABS.map((t) => (
          <button key={t.id} type="button" role="tab" aria-selected={tab === t.id} className={`wa-tab${tab === t.id ? ' is-active' : ''}`} onClick={() => setTab(t.id)}>
            {t.label}
            {t.id === 'hoje' && queue.length > 0 && <span className="wa-chip-count ml-2">{queue.length}</span>}
          </button>
        ))}
      </div>

      {(tab === 'hoje' || tab === 'leads') && !loading && (
        <NearbyBar near={near} prospects={prospects} locating={locating} onLocate={(retry) => void locate(retry)} showFocus={tab === 'hoje'} />
      )}

      {tab === 'hoje' && <TodayTab queue={queue} total={prospects.length} plan={plan} pace={pace} loading={loading} onSearch={() => setTab('buscar')} actions={actions} />}
      {tab === 'quadro' && <KanbanTab prospects={prospects} loading={loading} actions={actions} />}
      {tab === 'buscar' && <SearchTab status={searchStatus} onImported={(list, msg) => { list.forEach(upsert); setNotice(msg) }} />}
      {tab === 'leads' && <LeadsTab prospects={prospects} actions={actions} near={near} />}
      {tab === 'resultados' && <ResultsTab prospects={prospects} />}
      {tab === 'estrategia' && <StrategyTab onCapChange={setDailyCap} />}

      {contact && <ContactDialog prospect={contact} pace={pace} onClose={() => setContact(null)} onTouched={(p) => { upsert(p); setNotice(`Contato com ${p.name} registrado.${p.nextActionAt ? ` Próximo: ${dateFmt.format(new Date(p.nextActionAt))}.` : ''}`) }} />}
      {editing && <ProspectForm prospect={editing === 'new' ? null : editing} prospects={prospects} stores={stores} onOpenExisting={(p) => { setEditing(null); setHistory(p) }} onClose={() => setEditing(null)} onSaved={(p) => { upsert(p); setNotice(`${p.name} salvo.`) }} />}
      {schedule && <ScheduleDialog prospect={schedule} onClose={() => setSchedule(null)} onSaved={(p, msg) => { upsert(p); setNotice(msg) }} />}
      {history && <HistoryDialog prospect={history} onClose={() => setHistory(null)} onEdit={() => { setEditing(history); setHistory(null) }} />}
      {system && <SystemDialog prospect={system.prospect} mode={system.mode} forcePark={system.forcePark} onClose={() => setSystem(null)} onSaved={(p, msg) => { upsert(p); setNotice(msg) }} />}
      {dialog}
    </AdminShell>
  )
}

interface RowActions {
  setStatus: (p: Prospect, s: ProspectStatus) => Promise<void>
  remove: (p: Prospect) => Promise<void>
  copyLink: (p: Prospect) => Promise<void>
  refresh: (p: Prospect) => Promise<void>
  storeOf: (id: string | null) => PlatformStore | undefined
  contact: (p: Prospect) => void
  edit: (p: Prospect) => void
  system: (p: Prospect) => void
  history: (p: Prospect) => void
  /** Ponto de partida para mostrar a distância (null = não definido). */
  origin: ProspectOrigin | null
  /** Atualiza o lead na lista depois de uma alteração. */
  upsert: (p: Prospect) => void
}

/** Links do cliente: a loja dele no WaDelivery (depois do cadastro), o link de cadastro e os canais do estabelecimento. */
function LeadLinks({ p, store, onCopy }: { p: Prospect; store?: PlatformStore; onCopy: () => void }) {
  const menu = store ? storeMenuUrl(store) : null
  const panel = store ? storePanelUrl(store) : null
  const wa = waLink(p.whatsApp, '')
  const site = p.website && /^https?:\/\//i.test(p.website) ? p.website : null
  const signup = signupLink(p)
  return (
    <div className="wa-pp-links" aria-label={`Links de ${p.name}`}>
      {store ? (
        <>
          <span className="wa-pp-link-label">Loja:</span>
          <Link className="wa-pp-link is-store" href={`/admin/lojas/${store.id}`}>{store.name}</Link>
          {menu && <a className="wa-pp-link is-store" href={menu} target="_blank" rel="noreferrer">Cardápio ↗</a>}
          {panel && <a className="wa-pp-link" href={panel} target="_blank" rel="noreferrer">Painel ↗</a>}
        </>
      ) : (
        <>
          <span className="wa-pp-link-label">Cadastro:</span>
          <a className="wa-pp-link is-signup" href={signup} target="_blank" rel="noreferrer" title={signup}>{signup.replace(/^https:\/\//, '').replace(/\?.*$/, '')}…</a>
          <button type="button" className="wa-pp-link" onClick={onCopy}>Copiar</button>
        </>
      )}
      <span className="wa-pp-link-label">Cliente:</span>
      {wa ? <a className="wa-pp-link" href={wa} target="_blank" rel="noreferrer">WhatsApp</a>
        : <a className="wa-pp-link is-missing" href={googleMapsSearchUrl(p)} target="_blank" rel="noreferrer">achar telefone</a>}
      {p.instagram ? <a className="wa-pp-link" href={instagramLink(p.instagram)} target="_blank" rel="noreferrer">@{p.instagram}</a>
        : <a className="wa-pp-link is-missing" href={instagramSearchUrl(p)} target="_blank" rel="noreferrer">achar Instagram</a>}
      {site && <a className="wa-pp-link" href={site} target="_blank" rel="noreferrer">Site ↗</a>}
      {p.mapsUrl && <a className="wa-pp-link" href={p.mapsUrl} target="_blank" rel="noreferrer">Mapa ↗</a>}
    </div>
  )
}

function LeadCard({ p, actions }: { p: Prospect; actions: RowActions }) {
  const step = nextStep(p)
  const due = isDue(p)
  const age = CLOSED_STATUSES.includes(p.status) ? null : stageAge(p)
  return (
    <li className="wa-queue-item">
      <div className="wa-queue-main">
        <div className="flex flex-wrap items-center gap-2">
          <button type="button" className="font-semibold hover:underline text-left" onClick={() => actions.edit(p)}>{p.name}</button>
          <StatusPill status={p.status} />
          <ScoreBadge score={p.score} />
          <button type="button" className={`wa-pill wa-pp-system${p.digitalMenu === 'nao' ? ' is-active' : ''}${!digitalMenuSummary(p) ? ' is-empty' : ''}`} title="Sistema / cardápio digital que o cliente já usa (clique para informar)" onClick={() => actions.system(p)}>
            {digitalMenuSummary(p) ?? 'Usa outro sistema? informar'}
          </button>
          {(!CLOSED_STATUSES.includes(p.status) || isRecontact(p)) && <TimingBadge p={p} onEdit={() => actions.edit(p)} />}
          <DistanceBadge p={p} origin={actions.origin} />
          <MapAgeBadge editedAt={p.osmEditedAt} searchHref={googleMapsSearchUrl(p)} />
        </div>
        <div className="wa-queue-meta">
          <span>{prospectSummary(p)}</span>
          {step && <span>· Próximo: <strong>{step.label}</strong>{p.nextActionAt && ` (${nextWhen(p, due)})`}</span>}
          {p.touches > 0 && <span>· {p.touches} toque(s){p.lastContactAt && `, último há ${daysSince(p.lastContactAt)} dia(s)${p.lastChannel ? ` por ${optionLabel(CONTACT_CHANNELS, p.lastChannel)}` : ''}`}</span>}
          {p.foundVia && p.foundVia !== 'busca' && <span>· achado: {optionLabel(FOUND_VIA_OPTIONS, p.foundVia)}</span>}
          {p.status === 'perdido' && p.lostReason && <span>· perdido: {p.lostReason}</span>}
          {age?.stale && <span className="wa-pp-stale">· ⚠ parado há {age.days} dia(s){age.hint ? `: ${age.hint}` : ''}</span>}
          <span>· <button type="button" className="underline" onClick={() => actions.history(p)}>histórico</button></span>
        </div>
        <LeadLinks p={p} store={actions.storeOf(p.platformStoreId)} onCopy={() => void actions.copyLink(p)} />
      </div>
      <div className="wa-queue-actions">
        {step?.channel === 'decide' ? (
          <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" onClick={() => void actions.setStatus(p, 'perdido')}>Marcar perdido (retomar depois)</button>
        ) : (!CLOSED_STATUSES.includes(p.status) || isRecontact(p)) && (
          <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" onClick={() => actions.contact(p)}>
            {isRecontact(p) ? 'Retomar no WhatsApp' : step?.channel === 'instagram' && p.instagram ? 'Mensagem no Instagram' : 'Mensagem no WhatsApp'}
          </button>
        )}
        {(p.status === 'novo' || p.status === 'contatado' || isRecontact(p)) && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.setStatus(p, 'respondeu')}>Respondeu</button>
        )}
        {(p.status === 'respondeu' || p.status === 'agendado') && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.copyLink(p)}>Copiar link de cadastro</button>
        )}
        {p.status === 'respondeu' && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.setStatus(p, 'agendado')}>Marcar chamada</button>
        )}
        {p.status === 'agendado' && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.setStatus(p, 'agendado')}>Remarcar</button>
        )}
        {(p.status === 'respondeu' || p.status === 'agendado') && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.setStatus(p, 'teste')}>Iniciou teste</button>
        )}
        {!CLOSED_STATUSES.includes(p.status) && step?.channel !== 'decide' && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.setStatus(p, 'perdido')}>Perdido</button>
        )}
        <details className="wa-pp-more">
          <summary className="wa-btn wa-btn-ghost wa-btn-sm" aria-label={`Mais ações para ${p.name}`}>⋯</summary>
          <div className="wa-pp-more-list">
            <button type="button" onClick={() => actions.edit(p)}>Editar</button>
            <button type="button" onClick={() => actions.history(p)}>Histórico e anotações</button>
            <button type="button" onClick={() => actions.system(p)}>Já usa outro sistema…</button>
            <button type="button" onClick={() => void actions.copyLink(p)}>Copiar link de cadastro</button>
            {p.placeId && <button type="button" onClick={() => void actions.refresh(p)}>Atualizar dados do mapa</button>}
            {p.status !== 'nao_contatar' && <button type="button" onClick={() => void actions.setStatus(p, 'nao_contatar')}>Não contatar</button>}
            <button type="button" className="is-danger" onClick={() => void actions.remove(p)}>Excluir</button>
          </div>
        </details>
      </div>
    </li>
  )
}

/* ---------- Revisar segmentos pelo mapa ---------- */

function SegmentReviewDialog({ onClose, onSaved }: { onClose: () => void; onSaved: (p: Prospect) => void }) {
  const [items, setItems] = useState<SegmentSuggestion[] | null>(null)
  const [info, setInfo] = useState<{ checked: number; unavailable: number } | null>(null)
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState(0)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose, busy])

  useEffect(() => {
    fetchSegmentSuggestions()
      .then((r) => {
        setItems(r.items)
        setInfo({ checked: r.checked, unavailable: r.unavailable })
        setSelected(new Set(r.items.map((i) => i.id)))
      })
      .catch((err) => setError(errorText(err, 'Não foi possível consultar o mapa agora. Tente de novo em alguns minutos.')))
  }, [])

  const toggle = (id: string) => setSelected((s) => {
    const next = new Set(s)
    if (next.has(id)) next.delete(id)
    else next.add(id)
    return next
  })

  const apply = async () => {
    if (!items) return
    setBusy(true)
    setError('')
    let ok = 0
    for (const item of items.filter((i) => selected.has(i.id))) {
      try {
        onSaved(await updateProspect(item.id, { segment: item.suggested }))
        ok++
        setDone(ok)
      } catch (err) {
        setError(errorText(err, `Não foi possível trocar o segmento de ${item.name}.`))
        break
      }
    }
    setBusy(false)
    if (ok > 0) setItems((list) => (list ?? []).filter((i) => !selected.has(i.id)))
  }

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose() }}>
      <div role="dialog" aria-modal="true" aria-labelledby="segment-review-title" className="wa-card wa-dialog w-full max-w-lg shadow-2xl">
        <h2 id="segment-review-title" className="text-lg font-semibold">Revisar segmentos pelo mapa</h2>
        <p className="mt-1 text-sm text-[var(--text-muted)]">
          Leads importados de uma busca ficavam com o segmento escolhido nela (ex.: busca por lanchonete gravava salgaderias e açaí como lanchonete).
          Abaixo, os que o OpenStreetMap indica ser de outro segmento. Nada muda sem você aplicar.
        </p>
        {error && <p className="wa-alert mt-3" role="alert">{error}</p>}
        {!items && !error && <p className="mt-4 text-sm">Consultando o mapa… (pode levar até um minuto)</p>}
        {items && items.length === 0 && (
          <p className="mt-4 text-sm">{done > 0 ? `${done} segmento(s) trocado(s). ` : ''}Nenhum lead com segmento diferente do que o mapa indica.</p>
        )}
        {items && items.length > 0 && (
          <ul className="mt-4 max-h-[50vh] space-y-2 overflow-auto text-sm">
            {items.map((i) => (
              <li key={i.id}>
                <label className="flex items-center gap-2">
                  <input type="checkbox" checked={selected.has(i.id)} onChange={() => toggle(i.id)} disabled={busy} />
                  <span><strong>{i.name}</strong>: {segmentLabel(i.current)} → <strong>{segmentLabel(i.suggested)}</strong></span>
                </label>
              </li>
            ))}
          </ul>
        )}
        {info && info.unavailable > 0 && (
          <p className="mt-3 text-xs text-[var(--text-faint)]">{info.unavailable} de {info.checked} lead(s) do mapa não vieram nesta consulta (servidor ocupado ou lugar removido do mapa); tente de novo depois.</p>
        )}
        <div className="mt-5 flex justify-end gap-2">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose} disabled={busy}>Fechar</button>
          {items && items.length > 0 && (
            <button type="button" className="wa-btn wa-btn-primary" disabled={busy || selected.size === 0} onClick={() => void apply()}>
              {busy ? `Trocando… ${done}/${selected.size}` : `Trocar ${selected.size} segmento(s)`}
            </button>
          )}
        </div>
      </div>
    </div>
  )
}

/* ---------- Perto de mim ---------- */

interface NearPrefs {
  origin: ProspectOrigin | null
  /** "Mais perto primeiro" ligado e com ponto de partida definido. */
  nearFirst: boolean
  /** Segmento/grupo dos novos da fila de hoje ('' = todos). */
  focus: string
  setOrigin: (o: ProspectOrigin | null) => void
  setNearFirst: (on: boolean) => void
  setFocus: (value: string) => void
}

function DistanceBadge({ p, origin }: { p: Prospect; origin: ProspectOrigin | null }) {
  const km = prospectDistance(p, origin)
  if (km === null) return null
  const approx = p.geoSource === 'cidade'
  return (
    <span className="wa-pill wa-pp-distance" title={approx ? 'Distância aproximada: o lead não tem endereço, conta o centro da cidade' : `Distância em linha reta de ${origin?.label || 'seu ponto de partida'}`}>
      📍 {formatDistance(km, approx)}
    </span>
  )
}

/** Data da última edição do lugar no OpenStreetMap; cadastro antigo pede conferência antes do contato. */
function MapAgeBadge({ editedAt, searchHref }: { editedAt: string | null | undefined; searchHref?: string }) {
  const age = mapAge(editedAt)
  if (!age) return null
  const title = age.stale
    ? `Cadastro do OpenStreetMap editado pela última vez em ${age.label} (há ${Math.floor(age.years)} anos): confira no Google Maps se o lugar continua aberto antes de contatar.`
    : `Cadastro do OpenStreetMap editado pela última vez em ${age.label}.`
  const text = age.stale ? `🗺 mapa de ${age.label} · confirmar se está aberto` : `🗺 mapa: ${age.label}`
  return searchHref && age.stale
    ? <a className="wa-pill wa-pp-mapage is-stale" href={searchHref} target="_blank" rel="noreferrer" title={title}>{text}</a>
    : <span className={`wa-pill wa-pp-mapage${age.stale ? ' is-stale' : ''}`} title={title}>{text}</span>
}

function NearbyBar({ near, prospects, locating, onLocate, showFocus }: { near: NearPrefs; prospects: Prospect[]; locating: boolean; onLocate: (retryFailed?: boolean) => void; showFocus: boolean }) {
  const [query, setQuery] = useState('')
  const [editing, setEditing] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const open = prospects.filter((p) => p.status !== 'nao_contatar')
  const pending = open.filter((p) => p.latitude == null && !p.geoSource).length
  const failed = open.filter((p) => p.geoSource === 'falhou').length
  const focusList = open.filter((p) => matchesSegment(p, near.focus) && !CLOSED_STATUSES.includes(p.status))
  const within = (km: number) => focusList.filter((p) => { const d = prospectDistance(p, near.origin); return d !== null && d <= km }).length
  const focusLabel = near.focus ? (SEGMENT_GROUPS.find((g) => g.value === near.focus)?.label ?? segmentLabel(near.focus)) : 'todos os segmentos'

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const q = query.trim()
    if (q.length < 3) {
      setError('Informe o CEP ou o endereço (rua, número e cidade).')
      return
    }
    setBusy(true)
    setError('')
    try {
      const r = await geocodeAddress(q)
      near.setOrigin({ lat: r.latitude, lon: r.longitude, label: q })
      near.setNearFirst(true)
      setEditing(false)
      setQuery('')
    } catch (err) {
      setError(err instanceof ApiError && err.status === 404 ? 'Endereço não encontrado. Tente o CEP ou “rua, número, cidade”.' : errorText(err, 'Não foi possível localizar o endereço agora.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Panel title="Perto de você" note="leads mais próximos primeiro: menos tempo de deslocamento para visitar e implantar" className="mb-4">
      {!near.origin || editing ? (
        <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => void submit(e)}>
          <label className="wa-field min-w-[16rem] flex-1">
            <span className="wa-label">Seu ponto de partida (CEP ou endereço)</span>
            <input className="wa-input" value={query} onChange={(e) => setQuery(e.target.value)} placeholder="Ex.: 13010-000 ou Rua das Flores, 100, Campinas" maxLength={200} autoFocus={editing} />
          </label>
          <button type="submit" className="wa-btn wa-btn-primary" disabled={busy}>{busy ? 'Localizando…' : 'Definir'}</button>
          {editing && <button type="button" className="wa-btn wa-btn-ghost" onClick={() => { setEditing(false); setError('') }}>Cancelar</button>}
        </form>
      ) : (
        <div className="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
          <span>📍 Partindo de <strong>{near.origin.label || 'ponto definido'}</strong></span>
          <button type="button" className="underline" onClick={() => setEditing(true)}>trocar</button>
          <label className="flex items-center gap-2">
            <input type="checkbox" checked={near.nearFirst} onChange={(e) => near.setNearFirst(e.target.checked)} />
            Mais perto primeiro
          </label>
        </div>
      )}
      {error && <p className="wa-alert mt-2" role="alert">{error}</p>}
      <p className="mt-2 text-xs text-[var(--text-faint)]">
        Guardado só neste navegador. A distância é em linha reta; leads sem endereço contam o centro da cidade (marcados com “~”).
      </p>

      {showFocus && (
        <div className="mt-3 flex flex-wrap items-center gap-2 text-sm">
          <label className="flex items-center gap-2">
            <span>Novos da fila de hoje:</span>
            <select className="wa-input wa-select" value={near.focus} onChange={(e) => near.setFocus(e.target.value)} aria-label="Segmento dos novos da fila de hoje">
              <option value="">Todos os segmentos</option>
              {SEGMENT_GROUPS.map((g) => <option key={g.value} value={g.value}>{g.label}</option>)}
              {STORE_SEGMENTS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
            </select>
          </label>
          <span className="text-xs text-[var(--text-faint)]">quem já está na conversa continua na fila de qualquer segmento</span>
        </div>
      )}

      {near.origin && (
        <p className="mt-3 text-sm">
          Em andamento ({focusLabel}): <strong>{within(3)}</strong> a até 3 km · <strong>{within(5)}</strong> até 5 km · <strong>{within(10)}</strong> até 10 km
        </p>
      )}

      {(pending > 0 || failed > 0) && (
        <div className="mt-3 flex flex-wrap items-center gap-3 text-sm">
          {pending > 0 && <span>{pending} lead(s) ainda sem localização.</span>}
          {pending > 0 && <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={locating} onClick={() => onLocate()}>{locating ? 'Localizando…' : 'Localizar leads'}</button>}
          {failed > 0 && <span className="text-xs text-[var(--text-faint)]">{failed} sem posição encontrada: confira cidade e endereço em “Editar”.</span>}
          {failed > 0 && <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={locating} onClick={() => onLocate(true)}>{locating ? 'Localizando…' : 'Tentar de novo'}</button>}
        </div>
      )}
    </Panel>
  )
}

function PaceBar({ pace }: { pace: Pace }) {
  const left = Math.max(0, pace.cap - pace.sentToday)
  const full = left === 0
  return (
    <div className={`wa-pp-pace${full ? ' is-full' : ''}`} role="status">
      <div className="wa-pp-pace-head">
        <strong>WhatsApp hoje: {pace.sentToday} de {pace.cap} primeiras mensagens</strong>
        <span>{full ? 'Limite atingido: os novos voltam amanhã. Siga com quem já está na conversa.' : `cabem mais ${left} · espere ~${MIN_GAP_MINUTES} min entre envios`}</span>
      </div>
      <div className="wa-pp-goal-bar" aria-hidden><i style={{ width: `${Math.min(100, (pace.sentToday / Math.max(1, pace.cap)) * 100)}%` }} /></div>
    </div>
  )
}

/** Ordem da fila com "bom horário primeiro": bom agora → mais tarde hoje → sem horário → outro dia (estável). */
const TIMING_RANK: Record<ContactTiming['kind'] | 'none', number> = { good: 0, later: 1, busy: 1, none: 2, next: 3 }

function TodayTab({ queue, total, plan, pace, loading, onSearch, actions }: { queue: Prospect[]; total: number; plan: ReturnType<typeof goalPlan>; pace: Pace; loading: boolean; onSearch: () => void; actions: RowActions }) {
  const [timingFirst, setTimingFirst] = useState(() => readLocal(TIMING_FIRST_KEY) === '1')
  const now = new Date()
  const goodNow = queue.filter((p) => contactTiming(p.openingHours, now)?.kind === 'good').length
  const withHours = queue.filter((p) => contactTiming(p.openingHours, now)).length
  const ordered = timingFirst
    ? queue
      .map((p, i) => ({ p, i, r: TIMING_RANK[contactTiming(p.openingHours, now)?.kind ?? 'none'] }))
      .sort((a, b) => a.r - b.r || a.i - b.i)
      .map((x) => x.p)
    : queue
  const toggleTiming = (on: boolean) => {
    setTimingFirst(on)
    try { window.localStorage.setItem(TIMING_FIRST_KEY, on ? '1' : '0') } catch { /* armazenamento indisponível */ }
  }
  if (loading) return <p className="text-sm text-[var(--text-muted)]">Carregando…</p>
  const capNote = plan.contactsPerDay > pace.cap
    ? <p className="mt-2 text-xs text-[var(--text-faint)]">A meta pede ~{plan.contactsPerDay} contatos novos por dia, acima do seu limite de {pace.cap} no WhatsApp: complete com Instagram, ligação ou visita, ou suba o limite aos poucos (aba Estratégia).</p>
    : null
  if (!queue.length) {
    return (
      <Panel title="Fila de hoje">
        <p className="text-sm text-[var(--text-muted)]">
          {total === 0 ? 'Nenhum lead ainda.' : 'Nada pendente para hoje.'} Para a meta, busque ~{Math.max(plan.contactsPerDay, 10)} lojas novas por dia.
        </p>
        <button type="button" className="wa-btn wa-btn-primary mt-3" onClick={onSearch}>Buscar lojas</button>
        <div className="mt-4"><PaceBar pace={pace} /></div>
        {capNote}
      </Panel>
    )
  }
  return (
    <Panel title="Fila de hoje" note="próximos passos vencidos + novos com maior pontuação, dentro do limite do dia">
      <PaceBar pace={pace} />
      {capNote}
      <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-1 text-sm">
        <label className="flex items-center gap-2">
          <input type="checkbox" checked={timingFirst} onChange={(e) => toggleTiming(e.target.checked)} />
          Bom horário agora primeiro
        </label>
        <span className="text-xs text-[var(--text-faint)]">
          {withHours ? `${goodNow} de ${withHours} com horário informado estão num bom horário agora` : 'Informe o horário de funcionamento dos leads (Editar) para ver a melhor hora de cada um'}
        </span>
      </div>
      <ul className="wa-queue mt-3">
        {ordered.map((p) => <LeadCard key={p.id} p={p} actions={actions} />)}
      </ul>
    </Panel>
  )
}

/* ---------- Quadro (kanban) ---------- */

/** Colunas do quadro, na ordem do funil. "Perdido" e "Não contatar" ficam ocultas até pedir. */
const KANBAN_OPEN: ProspectStatus[] = ['novo', 'contatado', 'respondeu', 'agendado', 'teste', 'ativo']
const KANBAN_CLOSED: ProspectStatus[] = ['perdido', 'nao_contatar']
const KANBAN_HINT: Partial<Record<ProspectStatus, string>> = {
  novo: 'ainda sem contato',
  contatado: 'na cadência',
  respondeu: 'marcar a chamada',
  agendado: 'fazer a chamada de 15 min',
  teste: 'acompanhar o 1º pedido',
  ativo: 'recebendo pedidos',
  outro_sistema: 'voltam à fila na data de retomada',
  perdido: 'com data de retomada voltam à fila',
}
const KANBAN_PAGE = 30
const DRAG_TYPE = 'application/x-wa-prospect'

/** Ordem dentro da coluna: passo vencido primeiro (mais antigo antes), depois próximo contato, depois pontuação. */
function kanbanSort(a: Prospect, b: Prospect, now: Date): number {
  const dueA = isDue(a, now) ? 0 : 1
  const dueB = isDue(b, now) ? 0 : 1
  if (dueA !== dueB) return dueA - dueB
  const nextA = a.nextActionAt ? Date.parse(a.nextActionAt) : Infinity
  const nextB = b.nextActionAt ? Date.parse(b.nextActionAt) : Infinity
  if (nextA !== nextB) return nextA - nextB
  return b.score - a.score
}

function KanbanCard({ p, now, pending, actions, onMove, onDragStart, onDragEnd }: {
  p: Prospect
  now: Date
  pending: boolean
  actions: RowActions
  onMove: (p: Prospect, s: ProspectStatus) => void
  onDragStart: (p: Prospect) => void
  onDragEnd: () => void
}) {
  const step = nextStep(p)
  const due = isDue(p, now)
  const overdue = due && p.nextActionAt !== null && Date.parse(p.nextActionAt) < new Date(now).setHours(0, 0, 0, 0)
  const open = !CLOSED_STATUSES.includes(p.status)
  const system = digitalMenuSummary(p)
  const age = open ? stageAge(p, now) : null
  return (
    <li
      className={`wa-kb-card${due ? ' is-due' : ''}${age?.stale ? ' is-stale' : ''}${pending ? ' is-pending' : ''}`}
      draggable={!pending}
      onDragStart={(e) => {
        e.dataTransfer.setData(DRAG_TYPE, p.id)
        e.dataTransfer.effectAllowed = 'move'
        onDragStart(p)
      }}
      onDragEnd={onDragEnd}
      aria-busy={pending || undefined}
    >
      <div className="wa-kb-card-head">
        <button type="button" className="wa-kb-card-name" onClick={() => actions.edit(p)} title="Editar lead">{p.name}</button>
        <ScoreBadge score={p.score} />
      </div>
      <p className="wa-kb-card-meta">{prospectSummary(p) || '—'}</p>
      {step && (
        <p className={`wa-kb-card-next${overdue ? ' is-late' : due ? ' is-today' : ''}`}>
          {step.label}
          {p.nextActionAt && <> · <strong>{overdue ? `atrasado (${dateFmt.format(new Date(p.nextActionAt))})` : nextWhen(p, due)}</strong></>}
        </p>
      )}
      {p.status === 'perdido' && p.lostReason && <p className="wa-kb-card-meta">Motivo: {p.lostReason}</p>}
      {age && age.stale && <p className="wa-kb-card-stale">⚠ Parado há {age.days} dia(s){age.hint ? `: ${age.hint}` : ''}</p>}
      <div className="wa-kb-card-tags">
        {p.touches > 0 && (
          <span className="wa-kb-tag" title={p.lastContactAt ? `Último contato em ${dateFmt.format(new Date(p.lastContactAt))}${p.lastChannel ? ` (${optionLabel(CONTACT_CHANNELS, p.lastChannel)})` : ''}` : undefined}>
            {p.touches} toque(s){p.lastContactAt && ` · há ${daysSince(p.lastContactAt)}d`}
          </span>
        )}
        {age && !age.stale && <span className="wa-kb-tag" title="Tempo nesta etapa">{age.days === 0 ? 'nesta etapa hoje' : `${age.days}d na etapa`}</span>}
        {p.foundVia && p.foundVia !== 'busca' && <span className="wa-kb-tag">{optionLabel(FOUND_VIA_OPTIONS, p.foundVia)}</span>}
        {!p.whatsApp && !p.instagram && !p.phone && <span className="wa-kb-tag is-warn">sem contato</span>}
        {open && <TimingBadge p={p} now={now} />}
        <button type="button" className={`wa-kb-tag wa-pp-system${!system ? ' is-empty' : ''}`} onClick={() => actions.system(p)} title="Sistema / cardápio digital que o cliente já usa">
          {system ?? 'sistema?'}
        </button>
        {p.platformStoreId && actions.storeOf(p.platformStoreId) && (
          <Link className="wa-kb-tag is-store" href={`/admin/lojas/${p.platformStoreId}`}>loja ↗</Link>
        )}
      </div>
      <div className="wa-kb-card-actions">
        {step?.channel === 'decide' ? (
          <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={pending} onClick={() => onMove(p, 'perdido')}>Marcar perdido</button>
        ) : (open || isRecontact(p)) && (
          <button type="button" className="wa-btn wa-btn-primary wa-btn-sm" disabled={pending} onClick={() => actions.contact(p)}>
            {isRecontact(p) ? 'Retomar' : step?.channel === 'instagram' && p.instagram ? 'Instagram' : 'WhatsApp'}
          </button>
        )}
        {p.status === 'respondeu' && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" disabled={pending} onClick={() => onMove(p, 'agendado')}>Marcar chamada</button>
        )}
        {p.status === 'agendado' && (
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => void actions.copyLink(p)}>Link de cadastro</button>
        )}
        <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={() => actions.history(p)} aria-label={`Histórico de ${p.name}`} title="Histórico e anotações">🕑</button>
        <select
          className="wa-input wa-kb-move"
          value=""
          disabled={pending}
          aria-label={`Mover ${p.name} para`}
          onChange={(e) => { if (e.target.value) onMove(p, e.target.value as ProspectStatus) }}
        >
          <option value="">Mover para…</option>
          {STATUS_ORDER.filter((s) => s !== p.status).map((s) => <option key={s} value={s}>{STATUS_LABELS[s]}</option>)}
        </select>
      </div>
    </li>
  )
}

function KanbanTab({ prospects, loading, actions }: { prospects: Prospect[]; loading: boolean; actions: RowActions }) {
  const [search, setSearch] = useState('')
  const [segment, setSegment] = useState('')
  const [onlyDue, setOnlyDue] = useState(false)
  const [onlyStale, setOnlyStale] = useState(false)
  const [showClosed, setShowClosed] = useState(false)
  const [showOther, setShowOther] = useState(false)
  const [dragging, setDragging] = useState<Prospect | null>(null)
  const [over, setOver] = useState<ProspectStatus | null>(null)
  const [pending, setPending] = useState<Set<string>>(new Set())
  const [limits, setLimits] = useState<Partial<Record<ProspectStatus, number>>>({})
  const now = useMemo(() => new Date(), [prospects]) // eslint-disable-line react-hooks/exhaustive-deps

  const columns = [...KANBAN_OPEN, ...(showOther ? ['outro_sistema' as const] : []), ...(showClosed ? KANBAN_CLOSED : [])]
  const grouped = useMemo(() => {
    const term = normalizeText(search.trim())
    const map = new Map<ProspectStatus, Prospect[]>()
    for (const p of prospects) {
      if (!matchesSegment(p, segment)) continue
      if (onlyDue && !isDue(p, now)) continue
      if (onlyStale && !stageAge(p, now)?.stale) continue
      if (term && !normalizeText(`${p.name} ${p.city ?? ''} ${p.instagram ?? ''} ${p.phone ?? ''}`).includes(term)) continue
      const list = map.get(p.status) ?? []
      list.push(p)
      map.set(p.status, list)
    }
    map.forEach((list) => list.sort((a, b) => kanbanSort(a, b, now)))
    return map
  }, [prospects, search, segment, onlyDue, onlyStale, now])
  const staleTotal = useMemo(() => prospects.filter((p) => !CLOSED_STATUSES.includes(p.status) && stageAge(p, now)?.stale).length, [prospects, now])
  const closedCount = KANBAN_CLOSED.reduce((n, s) => n + (grouped.get(s)?.length ?? 0), 0)
  const otherCount = grouped.get('outro_sistema')?.length ?? 0

  const move = async (p: Prospect, status: ProspectStatus) => {
    if (p.status === status || pending.has(p.id)) return
    setPending((s) => new Set(s).add(p.id))
    try {
      await actions.setStatus(p, status)
    } finally {
      setPending((s) => { const n = new Set(s); n.delete(p.id); return n })
    }
  }

  const drop = (status: ProspectStatus, e: DragEvent) => {
    e.preventDefault()
    const id = e.dataTransfer.getData(DRAG_TYPE)
    setOver(null)
    setDragging(null)
    const p = prospects.find((x) => x.id === id)
    if (p) void move(p, status)
  }

  if (loading && !prospects.length) return <p className="text-sm text-[var(--text-muted)]">Carregando…</p>

  return (
    <Panel title="Quadro" note="arraste o cartão entre as colunas ou use “Mover para…”">
      <div className="wa-stores-toolbar mb-3 flex flex-wrap items-center gap-2">
        <label className="wa-search">
          <span aria-hidden>🔎</span>
          <input type="search" placeholder="Nome, cidade, Instagram ou telefone" value={search} onChange={(e) => setSearch(e.target.value)} aria-label="Buscar leads no quadro" />
        </label>
        <select className="wa-input wa-select" value={segment} onChange={(e) => setSegment(e.target.value)} aria-label="Segmento">
          <option value="">Todos os segmentos</option>
          {SEGMENT_GROUPS.map((g) => <option key={g.value} value={g.value}>{g.label}</option>)}
          {STORE_SEGMENTS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
        </select>
        <button type="button" className={`wa-chip${onlyDue ? ' is-active' : ''}`} aria-pressed={onlyDue} onClick={() => setOnlyDue((v) => !v)}>Só com contato para hoje</button>
        <button type="button" className={`wa-chip${onlyStale ? ' is-active' : ''}`} aria-pressed={onlyStale} onClick={() => setOnlyStale((v) => !v)}>
          Parados <span className="wa-chip-count">{staleTotal}</span>
        </button>
        <button type="button" className={`wa-chip${showOther ? ' is-active' : ''}`} aria-pressed={showOther} onClick={() => setShowOther((v) => !v)}>
          Usa outro sistema <span className="wa-chip-count">{otherCount}</span>
        </button>
        <button type="button" className={`wa-chip${showClosed ? ' is-active' : ''}`} aria-pressed={showClosed} onClick={() => setShowClosed((v) => !v)}>
          Mostrar perdidos e “não contatar” <span className="wa-chip-count">{closedCount}</span>
        </button>
      </div>
      {prospects.length === 0 ? (
        <p className="text-sm text-[var(--text-muted)]">Nenhum lead ainda. Busque lojas na aba “Buscar lojas” ou crie um lead manual.</p>
      ) : (
        <div className="wa-kanban" role="list" aria-label="Quadro de leads por situação">
          {columns.map((status) => {
            const list = grouped.get(status) ?? []
            const limit = limits[status] ?? KANBAN_PAGE
            const dueCount = list.filter((p) => isDue(p, now)).length
            const staleCount = list.filter((p) => stageAge(p, now)?.stale).length
            const canDrop = dragging !== null && dragging.status !== status
            return (
              <section
                key={status}
                role="listitem"
                aria-label={`${STATUS_LABELS[status]}: ${list.length}`}
                className={`wa-kb-col is-${status}${over === status && canDrop ? ' is-over' : ''}${canDrop ? ' is-droppable' : ''}`}
                onDragOver={(e) => {
                  if (!e.dataTransfer.types.includes(DRAG_TYPE) || !canDrop) return
                  e.preventDefault()
                  e.dataTransfer.dropEffect = 'move'
                  if (over !== status) setOver(status)
                }}
                onDragLeave={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node)) setOver((o) => (o === status ? null : o)) }}
                onDrop={(e) => drop(status, e)}
              >
                <header className="wa-kb-col-head">
                  <span className="wa-kb-col-title"><StatusPill status={status} /> <span className="wa-chip-count">{list.length}</span></span>
                  <span className="wa-kb-col-hint">
                    {dueCount > 0 || staleCount > 0
                      ? [dueCount > 0 && `${dueCount} para hoje`, staleCount > 0 && `${staleCount} parado(s)`].filter(Boolean).join(' · ')
                      : KANBAN_HINT[status] ?? ''}
                  </span>
                </header>
                {list.length === 0 ? (
                  <p className="wa-kb-empty">{dragging && canDrop ? 'Solte aqui' : 'Vazio'}</p>
                ) : (
                  <ul className="wa-kb-list">
                    {list.slice(0, limit).map((p) => (
                      <KanbanCard
                        key={p.id}
                        p={p}
                        now={now}
                        pending={pending.has(p.id)}
                        actions={actions}
                        onMove={(x, s) => void move(x, s)}
                        onDragStart={setDragging}
                        onDragEnd={() => { setDragging(null); setOver(null) }}
                      />
                    ))}
                  </ul>
                )}
                {list.length > limit && (
                  <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm wa-kb-more" onClick={() => setLimits((l) => ({ ...l, [status]: limit + KANBAN_PAGE }))}>
                    Mostrar mais {Math.min(KANBAN_PAGE, list.length - limit)} de {list.length - limit}
                  </button>
                )}
              </section>
            )
          })}
        </div>
      )}
    </Panel>
  )
}

function SearchTab({ status, onImported }: { status: ProspectSearchStatus | null; onImported: (list: Prospect[], msg: string) => void }) {
  const [segment, setSegment] = useState('')
  const [city, setCity] = useState('')
  const [q, setQ] = useState('')
  const [items, setItems] = useState<ProspectSearchItem[]>([])
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [left, setLeft] = useState<number | null>(null)
  const [lastQuery, setLastQuery] = useState('')

  if (status && !status.editable) {
    return (
      <Panel title="Buscar lojas">
        <p className="wa-alert is-warn">A lista de leads precisa do PostgreSQL neste ambiente.</p>
      </Panel>
    )
  }

  const search = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      const res = await searchProspectPlaces({ q: q.trim() || undefined, city: city.trim(), segment })
      setItems(res.items)
      setLeft(res.searchesLeftToday)
      setLastQuery(res.query)
      setSelected(new Set(res.items.filter((i) => !i.prospectId && (i.whatsApp || i.place.phone || i.place.instagram)).map((i) => i.place.placeId)))
    } catch (err) {
      setError(errorText(err, 'Não foi possível buscar agora.'))
    } finally {
      setBusy(false)
    }
  }

  const importSelected = async () => {
    setBusy(true)
    setError('')
    try {
      const res = await importProspectPlaces([...selected], segment)
      const ids = new Map(res.prospects.map((p) => [p.placeId, p.id]))
      setItems((list) => list.map((i) => (ids.has(i.place.placeId) ? { ...i, prospectId: ids.get(i.place.placeId)! } : i)))
      setSelected(new Set())
      onImported(res.prospects, `${res.imported} lead(s) importado(s)${res.skipped ? `, ${res.skipped} já estavam na lista` : ''}. Eles entram na fila de hoje.`)
    } catch (err) {
      setError(errorText(err, 'Não foi possível importar.'))
    } finally {
      setBusy(false)
    }
  }

  const toggle = (id: string) => setSelected((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n })

  return (
    <Panel title="Buscar lojas" note="OpenStreetMap · gratuito, sem chave e sem cartão">
      <form className="wa-pp-search" onSubmit={search}>
        <label className="wa-field"><span className="wa-label">Segmento</span>
          <select className="wa-input" value={segment} onChange={(e) => setSegment(e.target.value)}>
            <option value="">Todos (restaurantes, lanches, doces…)</option>
            {STORE_SEGMENTS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
          </select>
        </label>
        <label className="wa-field"><span className="wa-label">Cidade e UF *</span><input className="wa-input" required placeholder="Ribeirão Preto SP" value={city} onChange={(e) => setCity(e.target.value)} /></label>
        <label className="wa-field"><span className="wa-label">Nome contém (opcional)</span><input className="wa-input" placeholder="ex.: lanches" value={q} onChange={(e) => setQ(e.target.value)} /></label>
        <button type="submit" className="wa-btn wa-btn-primary" disabled={busy || city.trim().length < 2}>{busy ? 'Buscando…' : 'Buscar'}</button>
      </form>
      <p className="mt-1 text-xs text-[var(--text-faint)]">A busca pode levar até 1 minuto (servidores gratuitos). Muitos lugares vêm sem telefone: importe e complete o WhatsApp ou o Instagram em “Editar”. {left !== null && `${left} de ${status?.maxSearchesPerDay ?? ''} buscas restantes hoje.`}</p>
      {error && <p className="wa-alert mt-3" role="alert">{error}</p>}
      {items.length > 0 && (
        <>
          <div className="mt-4 mb-2 flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm text-[var(--text-muted)]">{items.length} resultado(s) para “{lastQuery}” · pré-selecionados os que têm telefone ou Instagram</p>
            <button type="button" className="wa-btn wa-btn-primary" disabled={busy || selected.size === 0} onClick={() => void importSelected()}>
              Importar {selected.size} selecionado(s)
            </button>
          </div>
          <ul className="wa-queue">
            {items.map((i) => (
              <li key={i.place.placeId} className={`wa-queue-item${i.prospectId || i.closed ? ' is-done' : ''}`}>
                <label className="flex min-w-0 flex-1 items-start gap-3">
                  <input type="checkbox" className="mt-1" disabled={Boolean(i.prospectId) || i.closed} checked={selected.has(i.place.placeId)} onChange={() => toggle(i.place.placeId)} />
                  <span className="wa-queue-main">
                    <span className="flex flex-wrap items-center gap-2">
                      <strong>{i.place.name}</strong>
                      <ScoreBadge score={i.score} />
                      {i.prospectId && <span className="wa-pill">já na lista</span>}
                      {i.closed && <span className="wa-pill is-error">fechado</span>}
                      <MapAgeBadge editedAt={i.place.editedAt} />
                    </span>
                    <span className="wa-queue-meta">
                      <span>{segmentLabel(importSegment(segment, i.place.segmentHint))}</span>
                      <span>· {i.whatsApp ? 'celular ✓' : i.place.phone ? 'fixo' : 'sem telefone'}</span>
                      {i.place.instagram && <span>· @{i.place.instagram}</span>}
                      <span>· {i.place.website ? 'tem site' : 'sem site'}</span>
                      {i.place.address && <span>· {i.place.address}</span>}
                    </span>
                  </span>
                </label>
              </li>
            ))}
          </ul>
        </>
      )}
      <p className="mt-4 text-[11px] text-[var(--text-faint)]">Dados © colaboradores do <a className="underline" href="https://www.openstreetmap.org/copyright" target="_blank" rel="noreferrer">OpenStreetMap</a> (licença ODbL). Redes e franquias ficam de fora. Respeite quem pedir para não ser contatado.</p>
    </Panel>
  )
}

/** Fora do controle principal: usa outro sistema, perdido e não contatar. */
const PARKED_OR_LOST: ProspectStatus[] = ['outro_sistema', 'perdido', 'nao_contatar']

function LeadsTab({ prospects, actions, near }: { prospects: Prospect[]; actions: RowActions; near: NearPrefs }) {
  // Padrão "Em andamento": sem os que usam outro sistema, perdidos e "não contatar" (ficam nos próprios filtros).
  const [status, setStatus] = useState<ProspectStatus | 'todos' | 'andamento'>('andamento')
  const [segment, setSegment] = useState('')
  const [menuFilter, setMenuFilter] = useState('')
  const [foundVia, setFoundVia] = useState('')
  const [search, setSearch] = useState('')
  const [reviewing, setReviewing] = useState(false)
  const breakdown = useMemo(() => digitalMenuBreakdown(prospects), [prospects])
  const counts = useMemo(() => {
    const map = new Map<string, number>()
    prospects.forEach((p) => map.set(p.status, (map.get(p.status) ?? 0) + 1))
    return map
  }, [prospects])
  const list = useMemo(() => {
    const term = normalizeText(search.trim())
    return prospects.filter((p) => {
      if (status === 'andamento' ? PARKED_OR_LOST.includes(p.status) : status !== 'todos' && p.status !== status) return false
      if (!matchesSegment(p, segment)) return false
      if (!matchesDigitalMenu(p, menuFilter)) return false
      if (foundVia && (foundVia === '__nd' ? p.foundVia : p.foundVia !== foundVia)) return false
      if (!term) return true
      const hay = normalizeText(`${p.name} ${p.city ?? ''} ${p.instagram ?? ''} ${p.phone ?? ''}`)
      return hay.includes(term)
    })
  }, [prospects, status, segment, menuFilter, foundVia, search])
  const ordered = useMemo(() => {
    if (!near.nearFirst) return list
    const byDistance = compareByDistance(near.origin)
    return list.map((p, i) => ({ p, i })).sort((a, b) => byDistance(a.p, b.p) || a.i - b.i).map((x) => x.p)
  }, [list, near.nearFirst, near.origin])

  return (
    <Panel title="Leads" note={`${number.format(list.length)} de ${number.format(prospects.length)}`}>
      <div className="wa-stores-toolbar mb-3 flex flex-wrap gap-2">
        <label className="wa-search">
          <span aria-hidden>🔎</span>
          <input type="search" placeholder="Nome, cidade, Instagram ou telefone" value={search} onChange={(e) => setSearch(e.target.value)} aria-label="Buscar leads" />
        </label>
        <select className="wa-input wa-select" value={segment} onChange={(e) => setSegment(e.target.value)} aria-label="Segmento">
          <option value="">Todos os segmentos</option>
          {SEGMENT_GROUPS.map((g) => <option key={g.value} value={g.value}>{g.label}</option>)}
          {STORE_SEGMENTS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
        </select>
        <select className="wa-input wa-select" value={menuFilter} onChange={(e) => setMenuFilter(e.target.value)} aria-label="Cardápio digital">
          <option value="">Cardápio digital: todos</option>
          <option value="__sim">Já tem (qualquer)</option>
          <option value="__nao">Não tem</option>
          <option value="__nd">Não perguntado</option>
          {breakdown.filter((g) => !g.key.startsWith('__')).map((g) => <option key={g.key} value={g.key}>Usa {g.label}</option>)}
        </select>
        <select className="wa-input wa-select" value={foundVia} onChange={(e) => setFoundVia(e.target.value)} aria-label="Onde encontrou">
          <option value="">Onde encontrou: todos</option>
          {FOUND_VIA_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          <option value="__nd">Não informado</option>
        </select>
        {prospects.some((p) => p.placeId) && (
          <button type="button" className="wa-btn wa-btn-ghost" onClick={() => setReviewing(true)} title="Confere o segmento dos leads do mapa com o que o OpenStreetMap indica">
            Revisar segmentos pelo mapa
          </button>
        )}
      </div>
      {reviewing && <SegmentReviewDialog onClose={() => setReviewing(false)} onSaved={actions.upsert} />}
      <div className="mb-4 flex flex-wrap gap-2">
        <button type="button" className={`wa-chip${status === 'andamento' ? ' is-active' : ''}`} onClick={() => setStatus('andamento')}>
          Em andamento <span className="wa-chip-count">{prospects.filter((p) => !PARKED_OR_LOST.includes(p.status)).length}</span>
        </button>
        <button type="button" className={`wa-chip${status === 'todos' ? ' is-active' : ''}`} onClick={() => setStatus('todos')}>Todos <span className="wa-chip-count">{prospects.length}</span></button>
        {STATUS_ORDER.map((s) => (
          <button key={s} type="button" className={`wa-chip${status === s ? ' is-active' : ''}`} onClick={() => setStatus(s)}>
            {STATUS_LABELS[s]} <span className="wa-chip-count">{counts.get(s) ?? 0}</span>
          </button>
        ))}
      </div>
      {list.length === 0 ? (
        <p className="text-sm text-[var(--text-muted)]">Nenhum lead com esses filtros.</p>
      ) : (
        <ul className="wa-queue">
          {ordered.map((p) => <LeadCard key={p.id} p={p} actions={actions} />)}
        </ul>
      )}
      {segment && <p className="mt-3 text-xs text-[var(--text-faint)]">Segmento: {SEGMENT_GROUPS.find((g) => g.value === segment)?.label ?? segmentLabel(segment)}</p>}
      <div className="mt-6">
        <h3 className="mb-2 text-sm font-semibold">Cardápio digital que os leads já usam</h3>
        {breakdown.every((g) => g.key === '__nd') ? (
          <p className="text-sm text-[var(--text-muted)]">Ainda sem respostas. Pergunte na conversa e anote em “Editar” → “Já possui cardápio digital?”.</p>
        ) : (
          <div className="wa-mk-table">
            <table className="wa-table is-compact">
              <thead>
                <tr><th>Sistema</th><th className="is-num">Leads</th><th className="is-num">Em teste/ativos</th><th className="is-num">Para retomar</th><th className="is-num">Perdidos</th></tr>
              </thead>
              <tbody>
                {breakdown.map((g) => (
                  <tr key={g.key}>
                    <td><button type="button" className="hover:underline text-left" onClick={() => setMenuFilter(g.key === '__nd' ? '__nd' : g.key === '__nao' ? '__nao' : g.key === '__sim' ? '__sim' : g.key)}>{g.label}</button></td>
                    <td className="is-num">{number.format(g.leads)}</td>
                    <td className="is-num">{number.format(g.won)} {g.leads > 0 && <span className="wa-mk-rate">{percent.format(g.won / g.leads)}</span>}</td>
                    <td className="is-num">{number.format(g.parked)}</td>
                    <td className="is-num">{number.format(g.lost)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="mt-2 text-xs text-[var(--text-faint)]">Use para comparar: de quais sistemas vale mais a pena tirar clientes. Preços e recursos dos concorrentes em <Link className="underline" href="/admin/comparativo">Comparativo</Link>.</p>
      </div>
    </Panel>
  )
}

/* ---------- Histórico do lead ---------- */

const HISTORY_KIND: Record<string, string> = {
  criado: 'Entrou na lista',
  contato: 'Contato',
  anterior: 'Contato anterior',
  situacao: 'Situação',
  nota: 'Anotação',
}

const fullDateFmt = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'America/Sao_Paulo' })

function HistoryDialog({ prospect, onClose, onEdit }: { prospect: Prospect; onClose: () => void; onEdit: () => void }) {
  const [items, setItems] = useState<ProspectHistoryEntry[] | null>(null)
  const [error, setError] = useState('')
  const [text, setText] = useState('')
  const [channel, setChannel] = useState('')
  const [busy, setBusy] = useState(false)
  const [open, setOpen] = useState<Set<number>>(new Set())

  useEffect(() => {
    let alive = true
    fetchProspectHistory(prospect.id)
      .then((list) => { if (alive) setItems(list) })
      .catch((err) => { if (alive) { setItems([]); setError(errorText(err, 'Não foi possível carregar o histórico.')) } })
    return () => { alive = false }
  }, [prospect.id])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const addNote = async (e: FormEvent) => {
    e.preventDefault()
    if (!text.trim()) return
    setBusy(true)
    setError('')
    try {
      const row = await addProspectNote(prospect.id, text.trim(), channel)
      setItems((list) => [row, ...(list ?? [])])
      setText('')
    } catch (err) {
      setError(errorText(err, 'Não foi possível salvar a anotação.'))
    } finally {
      setBusy(false)
    }
  }

  const describe = (h: ProspectHistoryEntry): string => {
    const channel = h.channel ? optionLabel(CONTACT_CHANNELS, h.channel) : ''
    switch (h.kind) {
      case 'contato':
        return `${h.note === 'Retomada' ? 'Retomada' : `${h.step ?? ''}º toque`}${channel ? ` por ${channel}` : ''}${h.angle ? ` · abordagem: ${MESSAGE_ANGLES.find((a) => a.value === h.angle)?.label ?? h.angle}` : ''}${h.toStatus ? ` · ${STATUS_LABELS[h.fromStatus as ProspectStatus] ?? h.fromStatus} → ${STATUS_LABELS[h.toStatus] ?? h.toStatus}` : ''}`
      case 'anterior':
        return `${h.note ?? 'Contato anterior'}${channel ? ` · último por ${channel}` : ''}`
      case 'situacao':
        return `${h.fromStatus ? `${STATUS_LABELS[h.fromStatus] ?? h.fromStatus} → ` : ''}${h.toStatus ? STATUS_LABELS[h.toStatus] ?? h.toStatus : ''}${h.note ? ` · ${h.note}` : ''}`
      case 'criado':
        return h.note ?? 'Entrou na lista'
      default:
        return `${channel ? `${channel}: ` : ''}${h.note ?? ''}`
    }
  }

  return (
    <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/70 p-3 sm:p-6" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div role="dialog" aria-modal="true" aria-labelledby="pp-history-title" className="wa-card wa-dialog flex max-h-[92vh] w-full max-w-xl flex-col shadow-2xl">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div>
            <h2 id="pp-history-title" className="text-lg font-semibold">Histórico · {prospect.name}</h2>
            <p className="mt-1 text-sm text-[var(--text-muted)]"><StatusPill status={prospect.status} /> {prospect.touches} toque(s){prospect.foundVia ? ` · achado: ${optionLabel(FOUND_VIA_OPTIONS, prospect.foundVia)}` : ''}</p>
          </div>
          <button type="button" className="wa-btn wa-btn-ghost wa-btn-sm" onClick={onEdit}>Editar lead</button>
        </div>
        <form className="wa-pp-note mt-4" onSubmit={addNote}>
          <label className="wa-field"><span className="wa-label">Anotar (o que ele disse, combinado…)</span>
            <textarea className="wa-input" rows={2} maxLength={500} value={text} onChange={(e) => setText(e.target.value)} placeholder="ex.: pediu para falar depois das 15h; usa o Anota AI e acha caro" />
          </label>
          <div className="flex flex-wrap items-end gap-2">
            <select className="wa-input wa-select" value={channel} onChange={(e) => setChannel(e.target.value)} aria-label="Canal da anotação">
              <option value="">Sem canal</option>
              {CONTACT_CHANNELS.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
            </select>
            <button type="submit" className="wa-btn wa-btn-primary wa-btn-sm" disabled={busy || !text.trim()}>{busy ? 'Salvando…' : 'Anotar'}</button>
          </div>
        </form>
        {error && <p className="wa-alert mt-3" role="alert">{error}</p>}
        <div className="mt-4 min-h-0 flex-1 overflow-y-auto">
          {items === null ? (
            <p className="text-sm text-[var(--text-muted)]">Carregando…</p>
          ) : items.length === 0 ? (
            <p className="text-sm text-[var(--text-muted)]">Sem registros ainda. Contatos, mudanças de situação e anotações aparecem aqui a partir de agora.</p>
          ) : (
            <ol className="wa-pp-timeline">
              {items.map((h) => (
                <li key={h.id} className={`is-${h.kind}`}>
                  <span className="wa-pp-timeline-when">{fullDateFmt.format(new Date(h.at))}</span>
                  <span className="wa-pp-timeline-kind">{HISTORY_KIND[h.kind] ?? h.kind}</span>
                  <span className="wa-pp-timeline-text">{describe(h)}</span>
                  {h.message && (
                    <>
                      <button type="button" className="wa-pp-timeline-toggle" aria-expanded={open.has(h.id)} onClick={() => setOpen((s) => { const n = new Set(s); if (n.has(h.id)) n.delete(h.id); else n.add(h.id); return n })}>
                        {open.has(h.id) ? 'ocultar mensagem' : 'ver mensagem enviada'}
                      </button>
                      {open.has(h.id) && <p className="wa-pp-timeline-msg">{h.message}</p>}
                    </>
                  )}
                </li>
              ))}
            </ol>
          )}
        </div>
        <div className="wa-actions mt-3 justify-end">
          <button type="button" className="wa-btn wa-btn-ghost" onClick={onClose}>Fechar</button>
        </div>
      </div>
    </div>
  )
}

/* ---------- Resultados dos contatos (a partir do histórico) ---------- */

const RESULT_PERIODS = [30, 90, 365] as const

function ResultsTab({ prospects }: { prospects: Prospect[] }) {
  const [days, setDays] = useState<number>(90)
  const [entries, setEntries] = useState<ProspectHistoryEntry[] | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let alive = true
    setEntries(null)
    setError('')
    fetchAllProspectHistory(days)
      .then((list) => { if (alive) setEntries(list) })
      .catch((err) => { if (alive) { setEntries([]); setError(errorText(err, 'Não foi possível carregar o histórico.')) } })
    return () => { alive = false }
  }, [days, prospects.length])

  const results = useMemo(() => (entries ? contactResults(entries, (v) => optionLabel(CONTACT_CHANNELS, v)) : null), [entries])
  const hours = (h: number | null) => (h === null ? '—' : h < 48 ? `${Math.round(h)} h` : `${Math.round(h / 24)} dias`)
  const rate = (r: { sent: number; replies: number }) => (r.sent ? percent.format(r.replies / r.sent) : '—')

  const table = (title: string, rows: { key: string; label: string; sent: number; replies: number; medianHours: number | null }[], first: string, empty = 'Sem contatos no período.') => (
    <Panel title={title}>
      {rows.length === 0 ? (
        <p className="text-sm text-[var(--text-muted)]">{empty}</p>
      ) : (
        <div className="wa-mk-table">
          <table className="wa-table is-compact">
            <thead><tr><th>{first}</th><th className="is-num">Contatos</th><th className="is-num">Respostas</th><th className="is-num">Taxa</th><th className="is-num">Tempo até responder</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.key}>
                  <td>{r.label}</td>
                  <td className="is-num">{number.format(r.sent)}</td>
                  <td className="is-num">{number.format(r.replies)}</td>
                  <td className="is-num">{rate(r)}</td>
                  <td className="is-num">{hours(r.medianHours)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  )

  return (
    <div className="wa-grid">
      <div className="flex flex-wrap items-center gap-2">
        {RESULT_PERIODS.map((d) => (
          <button key={d} type="button" className={`wa-chip${days === d ? ' is-active' : ''}`} aria-pressed={days === d} onClick={() => setDays(d)}>
            {d === 365 ? '12 meses' : `${d} dias`}
          </button>
        ))}
        {results && <span className="text-sm text-[var(--text-muted)]">{number.format(results.contacts)} contato(s) · {number.format(results.replies)} resposta(s){results.contacts > 0 && ` · ${percent.format(results.replies / results.contacts)}`}</span>}
      </div>
      {error && <p className="wa-alert" role="alert">{error}</p>}
      {!results ? (
        <p className="text-sm text-[var(--text-muted)]">Carregando…</p>
      ) : (
        <>
          <div className="wa-grid wa-cols-2">
            {table('Respostas por toque', results.byStep, 'Toque')}
            {table('Respostas por canal', results.byChannel, 'Canal')}
          </div>
          {table('Respostas por abordagem', results.byAngle, 'Abordagem · toque', 'Ainda sem contatos com abordagem registrada: ela passa a ser guardada a partir de agora, ao enviar pela janela da mensagem.')}
          {results.byAngle.length > 0 && (
            <p className="-mt-2 text-xs text-[var(--text-faint)]">
              Compare a mesma linha de toque entre as abordagens. Com poucos contatos (menos de ~20 por linha), a diferença ainda pode ser acaso.
            </p>
          )}
          <Panel title="Tempo em cada etapa" note="mediana de quem já saiu da etapa">
            <div className="wa-mk-table">
              <table className="wa-table is-compact">
                <thead><tr><th>Etapa</th><th className="is-num">Saíram</th><th className="is-num">Tempo na etapa</th><th className="is-num">Nela agora*</th></tr></thead>
                <tbody>
                  {results.stages.map((s) => (
                    <tr key={s.status}>
                      <td><StatusPill status={s.status} /></td>
                      <td className="is-num">{number.format(s.left)}</td>
                      <td className="is-num">{s.medianDays === null ? '—' : s.medianDays < 1 ? 'menos de 1 dia' : `${Math.round(s.medianDays)} dia(s)`}</td>
                      <td className="is-num">{number.format(s.inStage)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Panel>
          <p className="text-xs text-[var(--text-faint)]">
            Cada resposta (lead que passa para Respondeu, Chamada marcada, Em teste ou Ativo) é creditada ao último contato antes dela. Os números começam com o histórico: contatos de antes dele não entram. *Pelo histórico do período; o Quadro mostra a situação atual de todos.
          </p>
        </>
      )}
    </div>
  )
}

function StrategyTab({ onCapChange }: { onCapChange: (cap: number) => void }) {
  const [sender, setSender] = useState('')
  const [video, setVideo] = useState('')
  const [cap, setCap] = useState(String(DEFAULT_DAILY_FIRST_CONTACTS))
  const [saved, setSaved] = useState(false)
  useEffect(() => {
    setSender(readLocal(SENDER_KEY))
    setVideo(readLocal(VIDEO_KEY))
    setCap(String(readDailyCap(readLocal(DAILY_CAP_KEY))))
  }, [])
  const save = (e: FormEvent) => {
    e.preventDefault()
    try {
      const value = readDailyCap(cap)
      localStorage.setItem(SENDER_KEY, sender.trim())
      localStorage.setItem(VIDEO_KEY, video.trim())
      localStorage.setItem(DAILY_CAP_KEY, String(value))
      setCap(String(value))
      onCapChange(value)
      setSaved(true)
    } catch { /* navegador sem armazenamento */ }
  }
  return (
    <div className="wa-grid">
      <p className="wa-alert is-warn">{PLAYBOOK_NOTE}</p>
      <div className="wa-grid wa-cols-2">
        {PLAYBOOK.map((block) => (
          <Panel key={block.title} title={block.title}>
            <ul className="list-disc space-y-1 pl-5 text-sm text-[var(--text-muted)]">
              {block.items.map((item) => <li key={item}>{item}</li>)}
            </ul>
          </Panel>
        ))}
      </div>
      <div className="wa-grid wa-cols-2">
        <Panel title="Roteiro da chamada de 15 min">
          <ol className="list-decimal space-y-1 pl-5 text-sm text-[var(--text-muted)]">
            {CALL_SCRIPT.map((s) => <li key={s}>{s}</li>)}
          </ol>
        </Panel>
        <Panel title="Objeções comuns">
          <dl className="space-y-3 text-sm">
            {OBJECTIONS.map((o) => (
              <div key={o.q}>
                <dt className="font-semibold">{o.q}</dt>
                <dd className="text-[var(--text-muted)]">{o.a}</dd>
              </div>
            ))}
          </dl>
        </Panel>
      </div>
      <Panel title="Suas mensagens" note="salvo só neste navegador">
        <form className="wa-pp-search" onSubmit={save}>
          <label className="wa-field"><span className="wa-label">Seu nome na apresentação</span><input className="wa-input" placeholder="Wagner" maxLength={40} value={sender} onChange={(e) => { setSender(e.target.value); setSaved(false) }} /></label>
          <label className="wa-field"><span className="wa-label">Link do vídeo de demonstração (3º toque)</span><input className="wa-input" placeholder="https://youtu.be/…" value={video} onChange={(e) => { setVideo(e.target.value); setSaved(false) }} /></label>
          <label className="wa-field"><span className="wa-label">Primeiras mensagens no WhatsApp por dia</span><input className="wa-input" type="number" min={1} max={200} value={cap} onChange={(e) => { setCap(e.target.value); setSaved(false) }} /></label>
          <button type="submit" className="wa-btn wa-btn-primary">{saved ? 'Salvo ✓' : 'Salvar'}</button>
        </form>
      </Panel>
    </div>
  )
}
