import type { Metadata } from 'next'
import { StoreSignupForm } from '@/components/sections/StoreSignupForm'

export const metadata: Metadata = {
  title: 'Criar loja grátis | WaDelivery',
  description: 'Crie sua loja e teste grátis por 15 dias ou 30 pedidos, sem cartão de crédito e sem comissão.',
}

export default function CreateStorePage() {
  return <StoreSignupForm />
}
