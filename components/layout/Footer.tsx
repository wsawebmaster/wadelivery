import Link from 'next/link'
import { company, landingLinks, navLinks, offer } from '@/lib/landing'
import type { SeasonalTheme } from '@/lib/seasonal'
import { SeasonalLogoDecor } from '@/components/seasonal/SeasonalLogoDecor'

interface FooterProps {
  onOpenLead: () => void
  /** Tema sazonal: enfeite na marca. */
  seasonal?: SeasonalTheme | null
}

export function Footer({ onOpenLead, seasonal = null }: FooterProps) {
  return (
    <footer className="footer">
      <div className="container footer-inner">
        <div className="footer-brand">
          <a href="#inicio" className="brand">
            <span className="brand-mark" aria-hidden="true">
              <img className="brand-mark-img" src="/brand/wadelivery-icone-app.svg" alt="" width={38} height={38} />
              <SeasonalLogoDecor theme={seasonal} />
            </span>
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
