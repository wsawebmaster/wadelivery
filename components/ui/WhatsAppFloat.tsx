import { whatsappLink } from '@/lib/landing'

/** Botão fixo "Falar no WhatsApp" (NEXT_PUBLIC_WHATSAPP_URL). O clique entra no funil pelo LandingClient. */
export function WhatsAppFloat() {
  const href = whatsappLink('Olá! Tenho uma dúvida sobre o WaDelivery.')
  if (!href) return null

  return (
    <a href={href} className="wa-float" target="_blank" rel="noopener noreferrer" aria-label="Falar no WhatsApp (abre em nova aba)">
      <span className="wa-float-icon" aria-hidden="true">&#128172;</span>
      <span className="wa-float-label">Falar no WhatsApp</span>
    </a>
  )
}
