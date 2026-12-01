'use client'

import { useEffect } from 'react'
import { useRouter } from 'next/navigation'
import { captureSignupOrigin } from '@/lib/attribution'
import { trackLanding } from '@/lib/landing-track'
import { BackgroundOrbs } from '@/components/sections/BackgroundOrbs'
import { ScrollProgress } from '@/components/sections/ScrollProgress'
import { LandingEffects } from '@/components/sections/LandingEffects'
import { Navbar } from '@/components/layout/Navbar'
import { Hero } from '@/components/sections/Hero'
import { Channels } from '@/components/sections/Channels'
import { Automation } from '@/components/sections/Automation'
import { Problems } from '@/components/sections/Problems'
import { Solutions } from '@/components/sections/Solutions'
import { Comparison } from '@/components/sections/Comparison'
import { HowItWorks } from '@/components/sections/HowItWorks'
import { AllIncluded } from '@/components/sections/AllIncluded'
import { Plans } from '@/components/sections/Plans'
import { FAQ } from '@/components/sections/FAQ'
import { FinalCTA } from '@/components/sections/FinalCTA'
import { Footer } from '@/components/layout/Footer'

export function LandingClient() {
  const router = useRouter()

  // Marketing (aba Marketing do painel Dev): origem da visita e funil, só contagens.
  useEffect(() => {
    captureSignupOrigin()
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
      <Navbar onOpenLead={openLead} />

      {/* id="inicio" fica só no hero (alvo do link da marca); antes havia dois elementos com o mesmo id */}
      <main>
        <Hero onOpenLead={openLead} />
        <Channels />
        <Automation onOpenLead={openLead} />
        <Problems />
        <Solutions />
        <Comparison onOpenLead={openLead} />
        <HowItWorks />
        <AllIncluded />
        <Plans />
        <FAQ />
        <FinalCTA onOpenLead={openLead} />
      </main>

      <Footer onOpenLead={openLead} />
    </>
  )
}
