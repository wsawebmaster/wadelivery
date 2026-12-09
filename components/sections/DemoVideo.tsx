'use client'

import { useEffect, useRef, useState } from 'react'
import { GradientText } from '@/components/ui/GradientText'
import { demoVideo } from '@/lib/landing'
import { Reveal } from './Reveal'

const MOBILE_QUERY = '(max-width: 767px)'
const YT_HOST = 'https://www.youtube-nocookie.com'
const YT_PLAYING = 1
/** Carrega o player um pouco antes de a seção aparecer na tela. */
const PRELOAD_MARGIN = '600px 0px'

type FullscreenElement = HTMLElement & { webkitRequestFullscreen?: () => Promise<void> | void }

/** Parte da IFrame API do YouTube usada aqui. */
type YTPlayer = {
  playVideo(): void
  mute(): void
  destroy(): void
}
type YTEvent = { target: YTPlayer; data?: number }
type YTNamespace = {
  Player: new (
    el: HTMLElement,
    opts: {
      host?: string
      videoId: string
      width?: string
      height?: string
      playerVars?: Record<string, string | number>
      events?: {
        onReady?: (e: YTEvent) => void
        onStateChange?: (e: YTEvent) => void
        onAutoplayBlocked?: (e: YTEvent) => void
      }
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
function canFullscreen(el: FullscreenElement | null): boolean {
  return !!el && (typeof el.requestFullscreen === 'function' || typeof el.webkitRequestFullscreen === 'function')
}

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
 * Vídeo de demonstração (`#video`). Decisão de 09/12/2026: o Chrome/Edge do Android e o Firefox só
 * liberam o som quando o toque é dentro do próprio player do YouTube; por isso o player
 * (youtube-nocookie, IFrame API) é carregado quando a seção chega perto da tela (`PRELOAD_MARGIN`),
 * por baixo da miniatura local, que sai quando ele fica pronto. Antes disso (e com economia de dados
 * ligada) nada é pedido ao YouTube.
 * - Toque no player pronto: toca com som e a página abre a área do vídeo em tela cheia no primeiro
 *   "tocando" (a ativação do toque no iframe vale para a página; se o navegador recusar, segue no lugar).
 *   No iPhone (sem tela cheia de elemento) o player usa playsinline=0: a tela cheia é a do próprio player.
 * - Toque na miniatura antes de o player ficar pronto: tela cheia no clique e o vídeo começa sozinho;
 *   aí o navegador pode exigir que ele comece sem som (`onAutoplayBlocked`).
 * Sem a API (bloqueada/fora do ar), o clique na miniatura cai no iframe simples com autoplay.
 * Sem ID configurado em `demoVideo`, a seção não aparece.
 */
export function DemoVideo() {
  const [videoId, setVideoId] = useState('')
  const [ready, setReady] = useState(false)
  const [apiFailed, setApiFailed] = useState(false)
  // Clique na miniatura antes de o player ficar pronto (ou sem a API).
  const [clicked, setClicked] = useState(false)
  const [inline, setInline] = useState(true)
  const clickedRef = useRef(false)
  const sectionRef = useRef<HTMLElement>(null)
  const frameRef = useRef<HTMLDivElement>(null)
  const hostRef = useRef<HTMLDivElement>(null)
  const { horizontalId, verticalId } = demoVideo
  const layout = horizontalId && verticalId ? 'both' : horizontalId ? 'horizontal' : 'vertical'

  const chooseId = () => {
    const mobile = window.matchMedia(MOBILE_QUERY).matches
    return layout === 'both' ? (mobile ? verticalId : horizontalId) : horizontalId || verticalId
  }

  // Prepara o player quando a seção chega perto da tela (salvo economia de dados).
  useEffect(() => {
    const section = sectionRef.current
    if (!section || videoId) return
    const saveData = (navigator as Navigator & { connection?: { saveData?: boolean } }).connection?.saveData
    if (saveData || typeof IntersectionObserver === 'undefined') return
    const io = new IntersectionObserver(
      (entries) => {
        if (entries.some((e) => e.isIntersecting)) {
          io.disconnect()
          setVideoId(chooseId())
        }
      },
      { rootMargin: PRELOAD_MARGIN },
    )
    io.observe(section)
    return () => io.disconnect()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [videoId])

  useEffect(() => {
    if (!videoId || apiFailed) return
    let player: YTPlayer | null = null
    let cancelled = false
    let fullscreenTried = false
    loadYouTubeApi()
      .then((YT) => {
        if (cancelled || !hostRef.current) return
        player = new YT.Player(hostRef.current, {
          host: YT_HOST,
          videoId,
          width: '100%',
          height: '100%',
          playerVars: { rel: 0, playsinline: canFullscreen(frameRef.current) ? 1 : 0 },
          events: {
            onReady: ({ target }) => {
              setReady(true)
              if (clickedRef.current) target.playVideo()
            },
            onStateChange: ({ data }) => {
              if (data !== YT_PLAYING || fullscreenTried) return
              fullscreenTried = true
              // Quem clicou na miniatura já entrou em tela cheia no clique.
              if (!clickedRef.current && !document.fullscreenElement) enterFullscreen(frameRef.current)
            },
            // Som recusado (clique na miniatura antes de o player ficar pronto): toca sem som.
            onAutoplayBlocked: ({ target }) => {
              target.mute()
              target.playVideo()
            },
          },
        })
      })
      .catch(() => {
        if (!cancelled) setApiFailed(true)
      })
    return () => {
      cancelled = true
      try {
        player?.destroy()
      } catch {
        /* player já removido */
      }
    }
  }, [videoId, apiFailed])

  if (!horizontalId && !verticalId) return null

  const play = () => {
    clickedRef.current = true
    setClicked(true)
    setInline(enterFullscreen(frameRef.current))
    if (!videoId) setVideoId(chooseId())
  }

  const orientation = videoId
    ? videoId === verticalId && videoId !== horizontalId
      ? 'vertical'
      : 'horizontal'
    : layout
  const showPoster = !ready && !(apiFailed && clicked)

  return (
    <section ref={sectionRef} className="section" id="video" aria-labelledby="demoVideoTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">{demoVideo.eyebrow}</span>
          <h2 id="demoVideoTitle">
            {demoVideo.title} <GradientText>{demoVideo.titleHighlight}</GradientText>
          </h2>
          <p>{demoVideo.description}</p>
        </Reveal>

        <Reveal>
          <div ref={frameRef} className={`demo-video demo-video--${orientation}`}>
            {apiFailed
              ? clicked && (
                  <iframe
                    src={`${YT_HOST}/embed/${videoId}?rel=0&autoplay=1&playsinline=${inline ? 1 : 0}`}
                    title="Vídeo de demonstração do WaDelivery"
                    allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
                    allowFullScreen
                    referrerPolicy="strict-origin-when-cross-origin"
                  />
                )
              : videoId && (
                  // A IFrame API troca o div interno pelo iframe; o externo é do React.
                  <div className="demo-video-player">
                    <div ref={hostRef} />
                  </div>
                )}
            {showPoster && (
              <button
                type="button"
                className={`demo-video-poster${clicked ? ' is-loading' : ''}`}
                onClick={play}
                aria-label={demoVideo.playLabel}
              >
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
