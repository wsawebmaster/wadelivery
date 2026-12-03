import { GradientText } from '@/components/ui/GradientText'
import { Button } from '@/components/ui/Button'
import { Reveal } from './Reveal'
import { ChatMockup } from './ChatMockup'

interface AutomationProps {
  onOpenLead: () => void
}

export function Automation({ onOpenLead }: AutomationProps) {
  return (
    <section className="section section-alt" id="automacao">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Atendimento organizado</span>
          <h2>Chega de perder tempo anotando pedidos <GradientText>à mão</GradientText></h2>
          <p>Do link no WhatsApp ao pedido pronto para produção: menos mensagens, menos erro e mais agilidade.</p>
        </Reveal>

        <div className="auto-grid">
          <ul className="auto-checklist">
            <li>Você compartilha o link do cardápio no WhatsApp, Instagram ou Google e o cliente pede sozinho</li>
            <li>O cliente escolhe produtos, adicionais, observações, endereço e forma de pagamento</li>
            <li>A taxa de entrega é calculada automaticamente pelo endereço, conforme sua configuração</li>
            <li>O pedido chega pronto e organizado no painel administrativo e no WhatsApp da loja</li>
            <li>Ao confirmar, o pedido pode ser impresso automaticamente para a produção</li>
            <li>O cliente acompanha a mudança de status no cardápio digital, sem precisar ligar</li>
            <li>Na próxima visita, o cliente pode repetir o último pedido com poucos toques</li>
            <li>Canal próprio, com 0% de comissão por pedido</li>
          </ul>

          <Reveal delay={150}>
            <ChatMockup />
          </Reveal>
        </div>

        <Reveal className="auto-footer">
          <p>Menos mensagens para responder, menos erros nos pedidos e muito mais agilidade no horário de pico.</p>
          <Button size="lg" onClick={onOpenLead}>
            &#128640; Quero receber pedidos prontos
            <span className="btn-arrow" aria-hidden="true">&#8594;</span>
          </Button>
        </Reveal>
      </div>
    </section>
  )
}
