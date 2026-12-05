import Link from 'next/link'
import { company } from '@/lib/landing'

interface LegalPlaceholderProps {
  title: string
}

/** Página provisória até o texto jurídico oficial ser publicado. */
export function LegalPlaceholder({ title }: LegalPlaceholderProps) {
  return (
    <main className="section legal-page">
      <div className="container container-narrow section-head">
        <h1>{title}</h1>
        <p>Este documento está sendo finalizado e será publicado aqui em breve.</p>
        {company.supportEmail && (
          <p>
            Dúvidas: <a href={`mailto:${company.supportEmail}`}>{company.supportEmail}</a>
          </p>
        )}
        <p>
          <Link href="/" className="btn btn-ghost btn-sm">Voltar ao início</Link>
        </p>
      </div>
    </main>
  )
}
