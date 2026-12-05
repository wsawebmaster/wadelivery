import type { Metadata } from 'next'
import { LegalPlaceholder } from '@/components/layout/LegalPlaceholder'

export const metadata: Metadata = { title: 'Termos de Uso — WaDelivery' }

export default function TermsPage() {
  return <LegalPlaceholder title="Termos de Uso" />
}
