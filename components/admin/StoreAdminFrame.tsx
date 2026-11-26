'use client'

import { useEffect, useRef, useState } from 'react'
import { getApiBaseUrl } from '@/lib/admin-api'

interface StoreAdminFrameProps {
  slug: string
  storeName: string
}

const ICON_MESSAGE = 'wadelivery:store-icon'

/** Aceita só endereços http(s) ou o SVG embutido do ícone padrão. */
function isSafeIconHref(href: unknown): href is string {
  if (typeof href !== 'string' || href.length > 4096) return false
  if (href.startsWith('data:image/svg+xml')) return true
  try {
    const url = new URL(href)
    return url.protocol === 'https:' || url.protocol === 'http:'
  } catch {
    return false
  }
}

/** Troca o ícone da aba (e do atalho) da página pelo ícone atual da loja. */
function applyTabIcon(href: string) {
  const type = href.startsWith('data:image/svg+xml') ? 'image/svg+xml' : 'image/png'
  const icons = Array.from(document.head.querySelectorAll<HTMLLinkElement>('link[rel~="icon"]'))
  if (!icons.length) {
    const link = document.createElement('link')
    link.rel = 'icon'
    document.head.appendChild(link)
    icons.push(link)
  }
  icons.forEach((link) => {
    link.type = type
    link.href = href
    link.removeAttribute('sizes')
  })
  if (!href.startsWith('data:')) {
    document.head.querySelectorAll<HTMLLinkElement>('link[rel="apple-touch-icon"]').forEach((link) => {
      link.href = href
    })
  }
}

/**
 * Painel operacional da loja em tela cheia (/{slug}/admin). O painel legado entra em
 * "modo loja" com ?tenant=: sessão própria desta loja, X-Tenant-Slug em todas as
 * chamadas e login recusado para usuários de outra loja. O ícone da aba acompanha o
 * ícone da loja enviado pelo painel (inclusive logo depois de trocá-lo).
 */
export default function StoreAdminFrame({ slug, storeName }: StoreAdminFrameProps) {
  const [src, setSrc] = useState('')
  const frameRef = useRef<HTMLIFrameElement>(null)

  useEffect(() => {
    const params = new URLSearchParams({ tenant: slug, api: getApiBaseUrl() })
    setSrc(`/legacy-admin/index.html?${params.toString()}`)
  }, [slug])

  useEffect(() => {
    function onMessage(event: MessageEvent) {
      if (event.origin !== window.location.origin) return
      if (!frameRef.current || event.source !== frameRef.current.contentWindow) return
      const data = event.data as { type?: string, href?: unknown } | null
      if (!data || data.type !== ICON_MESSAGE || !isSafeIconHref(data.href)) return
      applyTabIcon(data.href)
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
  }, [])

  if (!src) {
    return (
      <main className="tenant-api-error" aria-busy="true">
        <p>Carregando painel da loja…</p>
      </main>
    )
  }

  return (
    <iframe
      ref={frameRef}
      className="fabin-storefront-frame"
      src={src}
      title={`Painel da loja ${storeName}`}
    />
  )
}
