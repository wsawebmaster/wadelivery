import type { MetadataRoute } from 'next'
import { SITE_URL } from '@/lib/site-url'

/**
 * /sitemap.xml para o Google: só as páginas públicas do site. Painéis e login ficam de fora (também no
 * robots); /termos e /privacidade entram quando tiverem o texto oficial (hoje são provisórias).
 */
export default function sitemap(): MetadataRoute.Sitemap {
  const lastModified = new Date()
  return [
    { url: `${SITE_URL}/`, lastModified, changeFrequency: 'weekly', priority: 1 },
    { url: `${SITE_URL}/criar-loja`, lastModified, changeFrequency: 'monthly', priority: 0.8 },
  ]
}
