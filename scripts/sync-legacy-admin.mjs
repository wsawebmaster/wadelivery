// Sincroniza o painel administrativo legado (apps/admin) para
// apps/wadelivery/public/legacy-admin, servindo-o no mesmo origin do novo
// painel React em /admin (iframe /admin/legado) e compartilhando a sessão JWT.
//
// Uso:
//   node scripts/sync-legacy-admin.mjs
//   npm run sync:legacy
//
// Roda antes de `dev`/`build`. Se a origem (apps/admin) não existir — como em
// builds isolados da Vercel — mantém a cópia já versionada em public/legacy-admin.
import { cpSync, existsSync, mkdirSync, readFileSync, writeFileSync, rmSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const scriptDir = dirname(fileURLToPath(import.meta.url))
const repoRoot = resolve(scriptDir, '..')

const sourceDir = resolve(repoRoot, 'apps', 'admin')
const destDir = join(repoRoot, 'public', 'legacy-admin')

const FILES = ['index.html', 'app.js', 'styles.css', 'escpos.js', 'serialpos.js', 'api-config.js']
const DIRS = ['assets']

function sanitizeLegacyAdminApp() {
  const appJsPath = join(destDir, 'app.js')
  if (!existsSync(appJsPath)) {
    throw new Error('[sync-legacy-admin] app.js não encontrado na cópia pública.')
  }

  const appJs = readFileSync(appJsPath, 'utf8')
  // O painel publicado não leva logins de demonstração. Versões antigas de apps/admin
  // ainda podem ter o bloco; nele, o objeto é trocado por um vazio (e nada mais o usa).
  const devProfilesPattern = /const DEV_PROFILES\s*=\s*\{[\s\S]*?\};/
  const sanitizedAppJs = appJs.replace(devProfilesPattern, 'const DEV_PROFILES = {};')
  if (/\bpassword\s*:\s*['"][^'"]+['"]/i.test(sanitizedAppJs)) {
    throw new Error('[sync-legacy-admin] A cópia pública ainda contém senha literal.')
  }

  if (sanitizedAppJs !== appJs) writeFileSync(appJsPath, sanitizedAppJs)
}

if (!existsSync(join(sourceDir, 'index.html'))) {
  console.log('[sync-legacy-admin] origem não encontrada em apps/admin — mantendo cópia versionada.')
  sanitizeLegacyAdminApp()
  process.exit(0)
}

rmSync(destDir, { recursive: true, force: true })
mkdirSync(destDir, { recursive: true })

for (const file of FILES) {
  cpSync(join(sourceDir, file), join(destDir, file))
}

for (const dir of DIRS) {
  cpSync(join(sourceDir, dir), join(destDir, dir), { recursive: true })
}

sanitizeLegacyAdminApp()

// Injeta, no topo do api-config.js, o suporte a ?api=<URL> (definido pelo
// painel React) e a substituição opcional do placeholder por LEGACY_API_BASE_URL.
const apiConfigPath = join(destDir, 'api-config.js')
let apiConfig = readFileSync(apiConfigPath, 'utf8')

/** Origem (protocolo + host + porta) de uma URL http(s), ou '' se não for uma. */
function originOf(value) {
  try {
    const url = new URL(String(value || '').trim())
    return url.protocol === 'https:' || url.protocol === 'http:' ? url.origin : ''
  } catch {
    return ''
  }
}

// Segurança: o ?api= só vale para a API oficial (a mesma do painel Next) ou para o próprio
// computador/rede de desenvolvimento. Antes qualquer endereço era aceito, e um link
// /legacy-admin/index.html?api=https://outro-servidor fazia o painel, no domínio verdadeiro,
// mandar o token salvo e a senha digitada para esse servidor.
const allowedApiOrigins = [...new Set(
  [process.env.NEXT_PUBLIC_API_BASE_URL, process.env.LEGACY_API_BASE_URL].map(originOf).filter(Boolean)
)]
if (process.env.VERCEL && !allowedApiOrigins.length) {
  // Sem a API oficial o painel publicado ficaria sem backend: falha o build e o deploy anterior continua.
  throw new Error('[sync-legacy-admin] NEXT_PUBLIC_API_BASE_URL ausente no build: o painel não saberia qual API aceitar.')
}

const shim =
  '/* legacy-admin: API base definida por /admin via ?api= (só a API oficial ou o ambiente local) */\n' +
  '(function () {\n' +
  `  var allowed = ${JSON.stringify(allowedApiOrigins)};\n` +
  '  function isLoopback(host) { return host === "localhost" || host === "127.0.0.1" || host === "[::1]"; }\n' +
  '  try {\n' +
  "    var q = new URLSearchParams(window.location.search).get('api');\n" +
  '    if (!q) return;\n' +
  '    var url = new URL(q);\n' +
  '    var host = url.hostname.toLowerCase();\n' +
  '    var ok = (url.protocol === "https:" || url.protocol === "http:") &&\n' +
  '      (allowed.indexOf(url.origin) !== -1 || isLoopback(host) || host === String(window.location.hostname || "").toLowerCase());\n' +
  '    if (ok) window.API_BASE_URL = String(q).replace(/\\/$/, \'\');\n' +
  '    else if (allowed.length) window.API_BASE_URL = allowed[0];\n' +
  '    if (!ok) console.warn("[legacy-admin] ?api= ignorado: endereço que não é a API oficial.");\n' +
  '  } catch (_) { /* ignore */ }\n' +
  '})();\n'

const injected = process.env.LEGACY_API_BASE_URL
if (injected) {
  apiConfig = apiConfig.replace('__API_BASE_URL__', String(injected).replace(/\/$/, ''))
}

writeFileSync(apiConfigPath, shim + apiConfig)

console.log(`[sync-legacy-admin] copiado apps/admin → public/legacy-admin (${FILES.length} arquivos + ${DIRS.length} pasta).`)
