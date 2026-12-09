'use client'

import type { CSSProperties } from 'react'

interface NewYearConfettiProps {
  enabled?: boolean
  /** Quantidade de confetes (os brilhos fixos são poucos). */
  count?: number
}

/** Número pseudoaleatório determinístico: o servidor e o navegador desenham o mesmo (sem erro de hidratação). */
function seeded(i: number, salt: number): number {
  const x = Math.sin(i * 12.9898 + salt * 78.233) * 43758.5453
  return x - Math.floor(x)
}

type PieceStyle = CSSProperties & Record<`--${string}`, string>

const TONES = ['gold', 'champagne', 'silver'] as const

function pieceStyle(i: number): PieceStyle {
  return {
    left: `${(seeded(i, 2) * 100).toFixed(2)}%`,
    '--w': `${(3 + seeded(i, 1) * 3).toFixed(1)}px`,
    '--h': `${(6 + seeded(i, 8) * 5).toFixed(1)}px`,
    '--opacity': (0.3 + seeded(i, 3) * 0.3).toFixed(2), // 0,30–0,60
    '--fall': `${(13 + seeded(i, 4) * 10).toFixed(1)}s`,
    '--delay': `${(-seeded(i, 5) * 23).toFixed(1)}s`,
    '--sway': `${(2.5 + seeded(i, 6) * 2.5).toFixed(1)}s`,
    '--drift': `${(10 + seeded(i, 7) * 16).toFixed(0)}px`,
    '--spin': `${(3 + seeded(i, 9) * 4).toFixed(1)}s`,
  }
}

function twinkleStyle(i: number): PieceStyle {
  return {
    left: `${(5 + seeded(i, 11) * 90).toFixed(2)}%`,
    top: `${(8 + seeded(i, 12) * 55).toFixed(2)}%`,
    '--size': `${(8 + seeded(i, 13) * 6).toFixed(0)}px`,
    '--twinkle': `${(2.6 + seeded(i, 14) * 2).toFixed(1)}s`,
    '--delay': `${(-seeded(i, 15) * 4).toFixed(1)}s`,
  }
}

/**
 * Confete dourado caindo devagar e alguns brilhos piscando na primeira dobra, só com CSS.
 * Decorativo: pointer-events: none e aria-hidden; some com "reduzir movimento".
 */
export function NewYearConfetti({ enabled = true, count = 24 }: NewYearConfettiProps) {
  if (!enabled) return null
  return (
    <div className="season-layer newyear-confetti" aria-hidden="true">
      {Array.from({ length: count }, (_, i) => (
        <span key={`c${i}`} className="newyear-piece" style={pieceStyle(i)}>
          <span className={`newyear-piece-inner is-${TONES[i % TONES.length]} ${i % 4 === 0 ? 'is-round' : ''}`} />
        </span>
      ))}
      {Array.from({ length: 6 }, (_, i) => (
        <span key={`t${i}`} className="newyear-twinkle" style={twinkleStyle(i)}>✦</span>
      ))}
    </div>
  )
}
