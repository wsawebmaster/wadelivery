#!/usr/bin/env node
// Executa o script de ambiente local certo para o sistema operacional.
//   Windows: scripts/<nome>.ps1 (PowerShell; Docker no Ubuntu WSL).
//   Linux/macOS: scripts/<nome>.sh (bash; Docker nativo).
// Uso: node scripts/run-platform.mjs <nome> [argumentos...]
// Os argumentos seguem o estilo do PowerShell (-Build, -LegacyFronts, -NoBrowser, -KeepDocker);
// os scripts .sh aceitam esses nomes e também --build, --legacy-fronts etc.
import { spawnSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const scriptsDir = dirname(fileURLToPath(import.meta.url))
const [name, ...args] = process.argv.slice(2)

if (!name) {
  console.error('Uso: node scripts/run-platform.mjs <nome-do-script> [argumentos...]')
  process.exit(1)
}

const isWindows = process.platform === 'win32'
let command
let commandArgs

if (isWindows) {
  const file = join(scriptsDir, `${name}.ps1`)
  if (!existsSync(file)) {
    console.error(`Script não encontrado: ${file}`)
    process.exit(1)
  }
  command = 'powershell'
  commandArgs = ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', file, ...args]
} else {
  const file = join(scriptsDir, `${name}.sh`)
  if (!existsSync(file)) {
    console.error(`Script não encontrado para ${process.platform}: ${file}`)
    process.exit(1)
  }
  command = 'bash'
  commandArgs = [file, ...args]
}

const result = spawnSync(command, commandArgs, { stdio: 'inherit' })
if (result.error) {
  console.error(`Falha ao executar ${command}: ${result.error.message}`)
  process.exit(1)
}
process.exit(result.status ?? 1)
