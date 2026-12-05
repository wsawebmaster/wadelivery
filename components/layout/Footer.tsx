import Link from 'next/link'
import { company, landingLinks, navLinks, offer } from '@/lib/landing'

interface FooterProps {
  onOpenLead: () => void
}

export function Footer({ onOpenLead }: FooterProps) {
  return (
    <footer className="footer">
      <div className="container footer-inner">
        <div className="footer-brand">
          <a href="#inicio" className="brand">
            <span className="brand-mark" aria-hidden="true">&#x1F6D2;</span>
            <span className="brand-name">
              Wa<strong>Delivery</strong>
            </span>
          </a>
          <p>Cardápio digital, mesas, balcão e telefone no mesmo painel. 0% de comissão.</p>
          {company.supportEmail && (
            <p className="footer-contact">
              Suporte: <a href={`mailto:${company.supportEmail}`}>{company.supportEmail}</a>
            </p>
          )}
        </div>
        <nav className="footer-links" aria-label="Links do rodapé">
          {navLinks.map((link) => (
            <a key={link.href} href={link.href}>{link.label}</a>
          ))}
        </nav>
        <button type="button" className="btn btn-primary btn-sm" onClick={onOpenLead}>
          {offer.primaryCta}
        </button>
      </div>
      <div className="container footer-bottom">
        <span>
          &#169; {new Date().getFullYear()} {company.name} — Todos os direitos reservados.
          {company.document && <> · {company.document}</>}
        </span>
        <nav className="footer-legal" aria-label="Documentos legais">
          <Link href={landingLinks.terms}>Termos de Uso</Link>
          <Link href={landingLinks.privacy}>Política de Privacidade</Link>
        </nav>
      </div>
    </footer>
  )
}
