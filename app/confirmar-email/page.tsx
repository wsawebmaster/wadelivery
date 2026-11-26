import type { Metadata } from 'next'
import { Suspense } from 'react'
import { EmailConfirmForm } from '@/components/sections/EmailConfirmForm'

export const metadata: Metadata = {
  title: 'Confirmar e-mail | WaDelivery',
  description: 'Confirme o e-mail da sua loja e crie a senha do painel.',
  robots: { index: false, follow: false },
  // O link traz o token na URL: não repassa o endereço completo para outros sites.
  referrer: 'no-referrer',
}

export default function ConfirmEmailPage() {
  return (
    <Suspense fallback={null}>
      <EmailConfirmForm />
    </Suspense>
  )
}
