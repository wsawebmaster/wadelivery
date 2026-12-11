'use client'

import { useEffect, useState } from 'react'
import AdminShell from './AdminShell'
import { fetchSiteSeasonal, updateSiteSeasonal, type SiteSeasonal } from '@/lib/admin-api'
import { getAdminSession } from '@/lib/admin-session'
import { SEASONAL_LABELS, SEASONAL_WINDOWS, inSeasonalWindow, pickSeasonalTheme, type SeasonalTheme } from '@/lib/seasonal'

type Choice = 'on' | 'off' | 'default'

const CHOICES: { value: Choice; label: string }[] = [
  { value: 'on', label: 'Ligado' },
  { value: 'off', label: 'Desligado' },
  { value: 'default', label: 'Automático (pela data)' },
]

const THEMES: { theme: SeasonalTheme; title: string; description: string }[] = [
  {
    theme: 'christmas',
    title: '🎄 Natal na landing',
    description: 'Faixa "Oferta de Fim de Ano" no topo, gorro de Natal no ícone da marca (cabeçalho e rodapé) e neve suave na primeira dobra.',
  },
  {
    theme: 'newyear',
    title: '🥂 Réveillon na landing',
    description: 'Faixa "Feliz 2027!" no topo, brilho dourado no ícone da marca (cabeçalho e rodapé) e confete dourado caindo devagar na primeira dobra.',
  },
]

const toChoice = (value: boolean | null | undefined): Choice => (value === true ? 'on' : value === false ? 'off' : 'default')
const fromChoice = (choice: Choice): boolean | null => (choice === 'on' ? true : choice === 'off' ? false : null)

const saved = (data: SiteSeasonal, theme: SeasonalTheme) => (theme === 'christmas' ? data.christmas : data.newYear ?? null)
const savedAt = (data: SiteSeasonal, theme: SeasonalTheme) => (theme === 'christmas' ? data.updatedAt : data.newYearUpdatedAt ?? null)
const isOn = (data: SiteSeasonal, theme: SeasonalTheme) => saved(data, theme) ?? inSeasonalWindow(theme)

function when(iso: string | null) {
  if (!iso) return ''
  const d = new Date(iso)
  return Number.isNaN(d.getTime())
    ? ''
    : d.toLocaleString('pt-BR', { timeZone: 'America/Sao_Paulo', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

/**
 * A landing é estática: depois de salvar, pede ao Next para regenerá-la (rota protegida pelo token
 * do Dev) e já abre a página uma vez, para a nova versão ficar pronta antes do próximo visitante.
 */
async function refreshLanding(): Promise<boolean> {
  const token = getAdminSession()?.token
  if (!token) return false
  try {
    const res = await fetch('/api/revalidate/seasonal', { method: 'POST', headers: { Authorization: `Bearer ${token}` } })
    if (!res.ok) return false
    await fetch('/', { cache: 'no-store' }).catch(() => undefined)
    return true
  } catch {
    return false
  }
}

/** /admin/site: temas sazonais da landing (Natal e Réveillon). */
export default function SiteClient() {
  const [data, setData] = useState<SiteSeasonal | null>(null)
  const [busy, setBusy] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const [refreshing, setRefreshing] = useState(false)

  useEffect(() => {
    fetchSiteSeasonal()
      .then(setData)
      .catch((err) => setError(err instanceof Error ? err.message : 'Não foi possível carregar a configuração do site.'))
  }, [])

  const showing = data ? pickSeasonalTheme(isOn(data, 'christmas'), isOn(data, 'newyear')) : null
  const bothOn = data ? isOn(data, 'christmas') && isOn(data, 'newyear') : false

  async function refreshNow() {
    setError(null)
    setMessage(null)
    setRefreshing(true)
    const ok = await refreshLanding()
    setRefreshing(false)
    if (ok) setMessage('Landing atualizada.')
    else setError('Não foi possível atualizar a landing agora.')
  }

  async function choose(theme: SeasonalTheme, choice: Choice) {
    if (!data) return
    const otherTheme: SeasonalTheme = theme === 'christmas' ? 'newyear' : 'christmas'
    // Mesma escolha não regrava, a não ser para desligar o outro tema que ainda está valendo.
    if (choice === toChoice(saved(data, theme)) && !(isOn(data, theme) && isOn(data, otherTheme))) return
    setError(null)
    setMessage(null)
    setBusy(`${theme}:${choice}`)
    try {
      let result = await updateSiteSeasonal({ theme, enabled: fromChoice(choice), christmas: theme === 'christmas' ? fromChoice(choice) : data.christmas })
      // Um tema por vez: ativar um desliga o outro (com os dois ligados a landing mostrava só o Réveillon
      // e a neve do Natal sumia). O servidor já faz isso ao escolher "Ligado"; aqui cobre o "Automático
      // (pela data)" que liga o tema e o backend antigo.
      let turnedOff = false
      if (isOn(result, theme) && isOn(result, otherTheme)) {
        result = await updateSiteSeasonal({ theme: otherTheme, enabled: false, christmas: otherTheme === 'christmas' ? false : result.christmas })
        turnedOff = true
      } else if (choice === 'on' && isOn(data, otherTheme) && !isOn(result, otherTheme)) {
        turnedOff = true
      }
      setData(result)
      const offNote = turnedOff ? ` ${SEASONAL_LABELS[otherTheme]} foi desligado (um tema por vez).` : ''
      setMessage(
        (await refreshLanding())
          ? `Salvo.${offNote} A landing já foi atualizada.`
          : `Salvo.${offNote} Não foi possível atualizar a landing agora: use "Atualizar a landing agora" abaixo.`,
      )
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível salvar.')
    } finally {
      setBusy(null)
    }
  }

  return (
    <AdminShell contentClassName="wa-fx" title="Site" subtitle="Temas sazonais da landing (wadelivery.com.br)">
      {error && <p className="wa-alert is-error">{error}</p>}
      {message && <p className="wa-alert is-ok">{message}</p>}
      {bothOn && (
        <p className="wa-alert is-warn">
          Natal e Réveillon estão ligados: a landing mostra um tema por vez, e o Réveillon tem prioridade. Escolha
          "Ligado" no tema que quer no ar para desligar o outro.
        </p>
      )}

      {THEMES.map(({ theme, title, description }) => {
        const current = data ? toChoice(saved(data, theme)) : null
        const on = data ? isOn(data, theme) : null
        const at = data ? savedAt(data, theme) : null
        const auto = inSeasonalWindow(theme)
        return (
          <section key={theme} className="wa-card wa-panel" aria-labelledby={`site-${theme}-title`}>
            <div className="wa-panel-head">
              <h2 className="wa-panel-title" id={`site-${theme}-title`}>{title}</h2>
              {on !== null && (
                <span className={`wa-pill ${showing === theme ? 'is-active' : ''}`}>
                  {showing === theme ? 'No ar' : on ? 'Ligado (Réveillon na frente)' : 'Desligado'}
                </span>
              )}
            </div>
            <p className="text-sm text-[var(--text-muted)]">{description} Não muda o cardápio das lojas nem o painel.</p>

            <div className="flex flex-wrap gap-2" role="radiogroup" aria-label={title.replace(/^\S+\s/, '')}>
              {CHOICES.map((c) => (
                <button
                  key={c.value}
                  type="button"
                  role="radio"
                  aria-checked={current === c.value}
                  className={`wa-chip ${current === c.value ? 'is-active' : ''}`}
                  disabled={!data || !data.editable || busy !== null}
                  onClick={() => choose(theme, c.value)}
                >
                  {busy === `${theme}:${c.value}` ? 'Salvando…' : c.label}
                </button>
              ))}
            </div>

            <p className="text-xs text-[var(--text-muted)]">
              {!data
                ? 'Carregando…'
                : !data.editable
                  ? 'Sem PostgreSQL a escolha não pode ser gravada: vale o automático pela data.'
                  : current === 'default'
                    ? `Automático: no ar de ${SEASONAL_WINDOWS[theme]} (horário de Brasília); hoje ${auto ? 'ligado' : 'desligado'}.`
                    : `Escolhido aqui${at ? ` em ${when(at)}` : ''}. "Automático (pela data)" volta ao calendário: ${SEASONAL_WINDOWS[theme]} (hoje ${auto ? 'ligado' : 'desligado'}).`}
            </p>
          </section>
        )
      })}

      <div>
        <button
          type="button"
          className="wa-btn wa-btn-ghost"
          disabled={!data || busy !== null || refreshing}
          onClick={refreshNow}
          title="A landing é estática: gera de novo a página com as escolhas atuais"
        >
          {refreshing ? 'Atualizando…' : 'Atualizar a landing agora'}
        </button>
      </div>
    </AdminShell>
  )
}
