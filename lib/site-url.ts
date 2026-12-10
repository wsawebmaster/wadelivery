import { PRIMARY_DOMAIN } from './tenant-hosts'

/** Endereço público do site (metadataBase, sitemap e robots). `NEXT_PUBLIC_SITE_URL` opcional. */
export const SITE_URL = (process.env.NEXT_PUBLIC_SITE_URL?.trim() || `https://${PRIMARY_DOMAIN}`).replace(/\/+$/, '')
