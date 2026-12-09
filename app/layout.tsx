import type { Metadata, Viewport } from 'next'
import { Inter, Sora } from 'next/font/google'
import { ThemeProvider } from '@/lib/theme-context'
import { PRIMARY_DOMAIN } from '@/lib/tenant-hosts'
import './globals.css'

const inter = Inter({
  subsets: ['latin'],
  variable: '--font-body',
  display: 'swap',
})

const sora = Sora({
  subsets: ['latin'],
  variable: '--font-head',
  display: 'swap',
})

export const viewport: Viewport = {
  themeColor: [
    { media: '(prefers-color-scheme: dark)', color: '#0a0f1e' },
    { media: '(prefers-color-scheme: light)', color: '#f8fafc' },
  ],
}

/**
 * Endereço público usado nas URLs absolutas da prévia de link (WhatsApp, redes sociais).
 * A imagem vem de app/opengraph-image.png e app/twitter-image.png (marca + chamada, 1200×630).
 */
const SITE_URL = process.env.NEXT_PUBLIC_SITE_URL?.trim() || `https://${PRIMARY_DOMAIN}`

export const metadata: Metadata = {
  metadataBase: new URL(SITE_URL),
  applicationName: 'WaDelivery',
  title: 'WaDelivery — Delivery sem comissão, sua própria loja digital',
  description:
    'Plataforma de delivery completa para restaurantes, hamburguerias e lanchonetes. Cardápio digital próprio sem comissão, rastreamento de pedidos em tempo real e painel de gestão. Teste grátis por 15 dias ou 30 pedidos.',
  openGraph: {
    siteName: 'WaDelivery',
    title: 'WaDelivery — Delivery sem comissão, sua própria loja digital',
    description:
      'Cardápio digital, pedidos em tempo real e gestão completa. Sem comissão: teste grátis e planos a partir de R$ 100.',
    type: 'website',
    locale: 'pt_BR',
  },
  twitter: {
    card: 'summary_large_image',
    title: 'WaDelivery — Delivery sem comissão, sua própria loja digital',
    description: 'Cardápio digital, pedidos em tempo real e gestão completa. Sem comissão: teste grátis e planos a partir de R$ 100.',
  },
}

export default function RootLayout({
  children,
}: {
  children: React.ReactNode
}) {
  return (
    <html lang="pt-BR" className={`${inter.variable} ${sora.variable}`} suppressHydrationWarning>
      {/* Extensões (ex.: ColorZilla, cz-shortcut-listen) alteram atributos do body antes da hidratação. */}
      <body suppressHydrationWarning>
        <ThemeProvider>{children}</ThemeProvider>
      </body>
    </html>
  )
}
