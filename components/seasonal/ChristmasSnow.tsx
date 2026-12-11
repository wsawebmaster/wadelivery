'use client'

import type { CSSProperties } from 'react'

interface ChristmasSnowProps {
  /** Liga/desliga (escolha do painel Dev ou automático pela data; ver lib/seasonal.ts). */
  enabled?: boolean
  /** Quantidade de flocos redondos (os micro-flocos ❄ são poucos e fixos). */
  count?: number
}

/** Número pseudoaleatório determinístico: o servidor e o navegador desenham os mesmos flocos (sem erro de hidratação). */
function seeded(i: number, salt: number): number {
  const x = Math.sin(i * 12.9898 + salt * 78.233) * 43758.5453
  return x - Math.floor(x)
}

type FlakeStyle = CSSProperties & Record<`--${string}`, string>

function flakeStyle(i: number): FlakeStyle {
  const size = 2 + seeded(i, 1) * 4 // 2–6 px
  return {
    left: `${(seeded(i, 2) * 100).toFixed(2)}%`,
    '--size': `${size.toFixed(1)}px`,
    '--opacity': (0.25 + seeded(i, 3) * 0.3).toFixed(2), // 0,25–0,55
    '--fall': `${(14 + seeded(i, 4) * 12).toFixed(1)}s`, // queda lenta
    '--delay': `${(-seeded(i, 5) * 26).toFixed(1)}s`, // já começa espalhada pela tela
    '--sway': `${(3 + seeded(i, 6) * 3).toFixed(1)}s`,
    '--drift': `${(8 + seeded(i, 7) * 18).toFixed(0)}px`,
  }
}

/**
 * Neve sutil na primeira dobra, só com CSS (@keyframes em transform/opacidade).
 * Decorativa: pointer-events: none e aria-hidden; some com "reduzir movimento".
 */
export function ChristmasSnow({ enabled = true, count = 28 }: ChristmasSnowProps) {
  if (!enabled) return null

  const crystals = 5
  return (
    <div className="season-layer xmas-snow" aria-hidden="true">
      {Array.from({ length: count + crystals }, (_, i) => (
        <span key={i} className={`xmas-flake ${i >= count ? 'is-crystal' : ''}`} style={flakeStyle(i)}>
          <span className="xmas-flake-inner">{i >= count ? '❄' : null}</span>
        </span>
      ))}
    </div>
  )
}
