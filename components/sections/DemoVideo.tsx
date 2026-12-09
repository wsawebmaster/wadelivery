'use client'

import { useEffect, useRef, useState } from 'react'
import { GradientText } from '@/components/ui/GradientText'
import { demoVideo } from '@/lib/landing'
import { Reveal } from './Reveal'

const MOBILE_QUERY = '(max-width: 767px)'
const YT_HOST = 'https://www.youtube-nocookie.com'
const YT_PLAYING = 1
const YT_BUFFERING = 3

type FullscreenElement = HTMLElement & { webkitRequestFullscreen?: () => Promise<void> | void }

/** Parte da IFrame API do YouTube usada aqui. */
type YTPlayer = {
  playVideo(): void
  mute(): void
  getPlayerState(): number
  destroy(): void
}
type YTNamespace = {
  Player: new (
    el: HTMLElement,
    opts: {
      host?: string
      videoId: string
      width?: string
      height?: string
      playerVars?: Record<string, string | number>
      events?: { onReady?: (e: { target: YTPlayer }) => void }
    },
  ) => YTPlayer
}
type YTWindow = Window & { YT?: YTNamespace; onYouTubeIframeAPIReady?: () => void }

let ytApi: Promise<YTNamespace> | null = null

/** Carrega a IFrame API do YouTube uma vez (só depois do clique: nada do YouTube antes disso). */
function loadYouTubeApi(): Promise<YTNamespace> {
  const w = window as YTWindow
  if (w.YT?.Player) return Promise.resolve(w.YT)
  if (ytApi) return ytApi
  ytApi = new Promise((resolve, reject) => {
    const previous = w.onYouTubeIframeAPIReady
    w.onYouTubeIframeAPIReady = () => {
      previous?.()
      if (w.YT?.Player) resolve(w.YT)
    }
    const script = document.createElement('script')
    script.src = 'https://www.youtube.com/iframe_api'
    script.async = true
    script.onerror = () => {
      ytApi = null
      reject(new Error('youtube-api'))
    }
    document.head.appendChild(script)
  })
  return ytApi
}

/**
 * Coloca a área do vídeo em tela cheia no próprio clique (a ativação do usuário é exigida pelo navegador).
 * Devolve false onde a página não pode fazer isso (iPhone: só o player nativo entra em tela cheia).
 */
function enterFullscreen(el: FullscreenElement | null): boolean {
  if (!el) return false
  try {
    if (el.requestFullscreen) {
      el.requestFullscreen().catch(() => {})
      return true
    }
    if (el.webkitRequestFullscreen) {
      el.webkitRequestFullscreen()
      return true
    }
  } catch {
    /* sem tela cheia: o vídeo toca no lugar */
  }
  return false
}

/**
 * Vídeo de demonstração (`#video`). Mostra só a miniatura local; o player do YouTube
 * (youtube-nocookie, sem cookies até o clique) é criado quando o visitante clica.
 * O play já abre em tela cheia (a área do vídeo pela Fullscreen API; no iPhone, o player nativo)
 * e o vídeo começa sozinho: a IFrame API chama playVideo() quando o player fica pronto e, se o
 * navegador recusar o som (a tela cheia consome a ativação do clique), começa sem som — o YouTube
 * mostra o botão de ativar o som. Sem a API (bloqueada/fora do ar), cai no iframe simples com autoplay.
 * Ao sair da tela cheia o vídeo continua tocando no lugar.
 * Sem ID configurado em `demoVideo`, a seção não aparece.
 */
export function DemoVideo() {
  const [playingId, setPlayingId] = useState('')
  // Sem tela cheia da página (iPhone), o player do YouTube abre no modo nativo de tela cheia (playsinline=0).
  const [inline, setInline] = useState(true)
  const [apiFailed, setApiFailed] = useState(false)
  const frameRef = useRef<HTMLDivElement>(null)
  const hostRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!playingId || apiFailed) return
    let player: YTPlayer | null = null
    let cancelled = false
    let retry = 0
    loadYouTubeApi()
      .then((YT) => {
        if (cancelled || !hostRef.current) return
        player = new YT.Player(hostRef.current, {
          host: YT_HOST,
          videoId: playingId,
          width: '100%',
          height: '100%',
          playerVars: { autoplay: 1, rel: 0, playsinline: inline ? 1 : 0 },
          events: {
            onReady: ({ target }) => {
              target.playVideo()
              // Som bloqueado pelo navegador: toca sem som em vez de esperar outro clique.
              retry = window.setTimeout(() => {
                const state = target.getPlayerState()
                if (state !== YT_PLAYING && state !== YT_BUFFERING) {
                  target.mute()
                  target.playVideo()
                }
              }, 1200)
            },
          },
        })
      })
      .catch(() => {
        if (!cancelled) setApiFailed(true)
      })
    return () => {
      cancelled = true
      window.clearTimeout(retry)
      try {
        player?.destroy()
      } catch {
        /* player já removido */
      }
    }
  }, [playingId, inline, apiFailed])

  const { horizontalId, verticalId } = demoVideo
  if (!horizontalId && !verticalId) return null

  const layout = horizontalId && verticalId ? 'both' : horizontalId ? 'horizontal' : 'vertical'
  const play = () => {
    const mobile = typeof window !== 'undefined' && window.matchMedia(MOBILE_QUERY).matches
    setInline(enterFullscreen(frameRef.current))
    setPlayingId(layout === 'both' ? (mobile ? verticalId : horizontalId) : horizontalId || verticalId)
  }
  const playingVertical = playingId !== '' && playingId === verticalId && playingId !== horizontalId

  return (
    <section className="section" id="video" aria-labelledby="demoVideoTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">{demoVideo.eyebrow}</span>
          <h2 id="demoVideoTitle">
            {demoVideo.title} <GradientText>{demoVideo.titleHighlight}</GradientText>
          </h2>
          <p>{demoVideo.description}</p>
        </Reveal>

        <Reveal>
          <div ref={frameRef} className={`demo-video demo-video--${playingId ? (playingVertical ? 'vertical' : 'horizontal') : layout}`}>
            {playingId ? (
              apiFailed ? (
                <iframe
                  src={`${YT_HOST}/embed/${playingId}?rel=0&autoplay=1&playsinline=${inline ? 1 : 0}`}
                  title="Vídeo de demonstração do WaDelivery"
                  allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
                  allowFullScreen
                  referrerPolicy="strict-origin-when-cross-origin"
                />
              ) : (
                // A IFrame API troca o div interno pelo iframe; o externo é do React.
                <div className="demo-video-player" title="Vídeo de demonstração do WaDelivery">
                  <div ref={hostRef} />
                </div>
              )
            ) : (
              <button type="button" className="demo-video-poster" onClick={play} aria-label={demoVideo.playLabel}>
                <picture>
                  {layout === 'both' && <source media={MOBILE_QUERY} srcSet={demoVideo.posterVertical} />}
                  <img
                    src={layout === 'vertical' ? demoVideo.posterVertical : demoVideo.posterHorizontal}
                    alt=""
                    loading="lazy"
                    decoding="async"
                  />
                </picture>
                <span className="demo-video-play" aria-hidden="true" />
              </button>
            )}
          </div>
        </Reveal>
      </div>
    </section>
  )
}
