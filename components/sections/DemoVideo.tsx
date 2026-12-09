'use client'

import { useRef, useState } from 'react'
import { GradientText } from '@/components/ui/GradientText'
import { demoVideo } from '@/lib/landing'
import { Reveal } from './Reveal'

const MOBILE_QUERY = '(max-width: 767px)'

type FullscreenElement = HTMLElement & { webkitRequestFullscreen?: () => Promise<void> | void }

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
 * O play já abre em tela cheia (a área do vídeo pela Fullscreen API; no iPhone, o player nativo);
 * ao sair da tela cheia o vídeo continua tocando no lugar.
 * Sem ID configurado em `demoVideo`, a seção não aparece.
 */
export function DemoVideo() {
  const [playingId, setPlayingId] = useState('')
  // Sem tela cheia da página (iPhone), o player do YouTube abre no modo nativo de tela cheia (playsinline=0).
  const [inline, setInline] = useState(true)
  const frameRef = useRef<HTMLDivElement>(null)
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
              <iframe
                src={`https://www.youtube-nocookie.com/embed/${playingId}?rel=0&autoplay=1&playsinline=${inline ? 1 : 0}`}
                title="Vídeo de demonstração do WaDelivery"
                allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
                allowFullScreen
                referrerPolicy="strict-origin-when-cross-origin"
              />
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
