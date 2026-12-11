'use client'

import { useEffect, useRef, useState, type CSSProperties } from 'react'

/** Ordem do item na entrada em cascata (CSS `--i`, ver "efeitos" em styles/admin.css). */
export const fxOrder = (i: number) => ({ '--i': i }) as CSSProperties

export function prefersReducedMotion() {
  return typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
}

/** Número que conta do valor anterior (0 ao montar) até o novo (sem animação com "reduzir movimento"). */
export function useCountUp(target: number, duration = 900) {
  const [value, setValue] = useState(0)
  const current = useRef(0)
  useEffect(() => {
    const from = current.current
    if (from === target || !Number.isFinite(target) || prefersReducedMotion()) {
      current.current = target
      setValue(target)
      return
    }
    let raf = 0
    const start = performance.now()
    const tick = (now: number) => {
      const p = Math.min(1, (now - start) / duration)
      const v = p >= 1 ? target : from + (target - from) * (1 - Math.pow(1 - p, 3))
      current.current = v
      setValue(v)
      if (p < 1) raf = requestAnimationFrame(tick)
    }
    raf = requestAnimationFrame(tick)
    return () => cancelAnimationFrame(raf)
  }, [target, duration])
  return value
}

const intFormat = new Intl.NumberFormat('pt-BR')
export const formatInt = (n: number) => intFormat.format(Math.round(n))

/** Texto de um número animado; `format` recebe o valor intermediário. */
export function CountUp({ value, format = formatInt }: { value: number; format?: (n: number) => string }) {
  return <>{format(useCountUp(value))}</>
}
