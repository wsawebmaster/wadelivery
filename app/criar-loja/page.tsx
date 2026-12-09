import type { Metadata } from 'next'
import { StoreSignupForm } from '@/components/sections/StoreSignupForm'

export const metadata: Metadata = {
  title: 'Criar loja grátis | WaDelivery',
  description: 'Crie sua loja e teste grátis por 15 dias ou 30 pedidos, sem cartão de crédito e sem comissão.',
  openGraph: {
    siteName: 'WaDelivery',
    title: 'Crie sua loja grátis no WaDelivery',
    description: 'Teste grátis por 15 dias ou 30 pedidos, sem cartão de crédito e sem comissão.',
    type: 'website',
    locale: 'pt_BR',
    // Ao definir openGraph aqui, a imagem do app/opengraph-image.png deixa de ser herdada: mesma arte, em public/brand.
    images: [
      {
        url: '/brand/png/wadelivery-compartilhar-1200x630.png',
        width: 1200,
        height: 630,
        alt: 'WaDelivery — Delivery sem comissão: sua própria loja digital',
      },
    ],
  },
}

export default function CreateStorePage() {
  return <StoreSignupForm />
}
