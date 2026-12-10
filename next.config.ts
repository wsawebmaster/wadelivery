import type { NextConfig } from 'next'

const nextConfig: NextConfig = {
  // Desenvolvimento pelo IP da rede (celular): libera os recursos de dev (/_next, HMR)
  // para origens de rede privada. Não afeta o build de produção.
  allowedDevOrigins: ['192.168.*.*', '10.*.*.*', '172.*.*.*'],
  /**
   * Cabeçalhos de segurança em todas as respostas (site, painel e apps publicados em public/).
   * `SAMEORIGIN` + `frame-ancestors 'self'` impedem embutir o painel em outro site (clickjacking),
   * mas mantêm os iframes do próprio painel (`/{slug}/admin` → `/legacy-admin/index.html`).
   * Permissions-Policy bloqueia só o que nenhuma tela usa (câmera, microfone, geolocalização).
   * USB e porta serial ficam liberados: o painel da loja imprime direto na impressora térmica
   * (`apps/admin/escpos.js` = WebUSB, `serialpos.js` = Web Serial), inclusive dentro do iframe
   * de `/{slug}/admin`. Tela cheia, autoplay e área de transferência também ficam (vídeo da
   * landing, botões "Copiar").
   */
  async headers() {
    const securityHeaders = [
      { key: 'X-Content-Type-Options', value: 'nosniff' },
      { key: 'X-Frame-Options', value: 'SAMEORIGIN' },
      { key: 'Content-Security-Policy', value: "frame-ancestors 'self'" },
      { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
      { key: 'Permissions-Policy', value: 'camera=(), microphone=(), geolocation=()' },
    ]
    return [{ source: '/(.*)', headers: securityHeaders }]
  },
}

export default nextConfig
