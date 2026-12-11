'use client'

import { useEffect } from 'react'
import { useRouter } from 'next/navigation'
import { captureReferral, captureSignupOrigin } from '@/lib/attribution'
import { trackLanding } from '@/lib/landing-track'
import { BackgroundOrbs } from '@/components/sections/BackgroundOrbs'
import { ScrollProgress } from '@/components/sections/ScrollProgress'
import { LandingEffects } from '@/components/sections/LandingEffects'
import { Navbar } from '@/components/layout/Navbar'
import { Hero } from '@/components/sections/Hero'
import { BeforeAfter } from '@/components/sections/BeforeAfter'
import { HowItWorks } from '@/components/sections/HowItWorks'
import { DemoVideo } from '@/components/sections/DemoVideo'
import { Channels } from '@/components/sections/Channels'
import { Reactivation } from '@/components/sections/Reactivation'
import { Comparison } from '@/components/sections/Comparison'
import { Plans } from '@/components/sections/Plans'
import { FAQ } from '@/components/sections/FAQ'
import { FinalCTA } from '@/components/sections/FinalCTA'
import { Footer } from '@/components/layout/Footer'
import { WhatsAppFloat } from '@/components/ui/WhatsAppFloat'
import { BackToTop } from '@/components/ui/BackToTop'
import { SeasonalEffects } from '@/components/seasonal/SeasonalEffects' // Tema sazonal
import { useSeasonalTheme } from '@/components/seasonal/useSeasonalTheme' // Tema sazonal
import type { SeasonalChoices, SeasonalTheme } from '@/lib/seasonal' // Tema sazonal
import '@/styles/seasonal.css' // Tema sazonal

interface LandingClientProps {
  /** Tema sazonal (Natal/Réveillon) na data em que a página foi gerada; ver lib/seasonal.ts. */
  seasonal?: SeasonalTheme | null
  /** Escolhas do painel Dev (/admin/site); null = automático pela data, resolvido no navegador. */
  seasonalChoices?: SeasonalChoices
}

export function LandingClient({ seasonal: initialSeasonal = null, seasonalChoices }: LandingClientProps) {
  const router = useRouter()
  const seasonal = useSeasonalTheme(seasonalChoices, initialSeasonal) // Tema sazonal

  // Marketing (aba Marketing do painel Dev): origem da visita e funil, só contagens.
  useEffect(() => {
    captureSignupOrigin()
    captureReferral()
    trackLanding({ event: 'visit', key: 'home' })

    // Cliques nos links da landing (planos, WhatsApp) sem alterar cada seção.
    function onClick(event: MouseEvent) {
      const link = (event.target as Element | null)?.closest?.('a')
      const href = link?.getAttribute('href') || ''
      if (href.startsWith('/criar-loja?plano=')) trackLanding({ event: 'cta', key: 'plano' })
      else if (href === '#planos') trackLanding({ event: 'cta', key: 'ver-planos' })
      else if (/wa\.me|whatsapp/i.test(href)) trackLanding({ event: 'cta', key: 'whatsapp' })
    }
    document.addEventListener('click', onClick)

    // Seção de planos vista na tela.
    const plans = document.getElementById('planos')
    const observer = plans && 'IntersectionObserver' in window
      ? new IntersectionObserver((entries) => {
          if (entries.some((e) => e.isIntersecting)) {
            trackLanding({ event: 'visit', key: 'planos' })
            observer?.disconnect()
          }
        }, { threshold: 0.3 })
      : null
    if (plans && observer) observer.observe(plans)

    return () => {
      document.removeEventListener('click', onClick)
      observer?.disconnect()
    }
  }, [])

  function openLead() {
    trackLanding({ event: 'cta', key: 'criar-loja' })
    router.push('/criar-loja')
  }

  return (
    <>
      <ScrollProgress />
      <LandingEffects />
      <BackgroundOrbs />
      <SeasonalEffects theme={seasonal} /> {/* Tema sazonal */}
      <Navbar onOpenLead={openLead} seasonal={seasonal} />

      {/* id="inicio" fica só no hero (alvo do link da marca); antes havia dois elementos com o mesmo id */}
      <main>
        <Hero onOpenLead={openLead} />
        <BeforeAfter />
        <HowItWorks />
        <DemoVideo />
        <Channels />
        <Reactivation onOpenLead={openLead} />
        <Comparison />
        <Plans />
        <FAQ />
        <FinalCTA onOpenLead={openLead} />
      </main>

      <Footer onOpenLead={openLead} seasonal={seasonal} />
      <BackToTop />
      <WhatsAppFloat />
    </>
  )
}
