# Publicação segura do WaDelivery (backend e banco compartilhados com a Fabin)

**Situação conferida em 11/12/2026:** tudo o que está no ar — o WaDelivery e a Fabin, cliente ativo — sai deste repositório (`wsawebmaster/wadelivery`), branch **`release`**. Um push na `release` publica as seis partes abaixo de uma vez. O projeto `D:\delivery` (`wsawebmaster/delivery`) não é mais a origem de nada publicado.

| Parte | Onde roda | Origem |
|---|---|---|
| Site, cadastro e painel da plataforma | Vercel, projeto `wadelivery` (`wadelivery.com.br`) | raiz do repositório (Next.js) |
| Cardápio da Fabin | Vercel, projeto `delivery-fabin` (`delivery-fabin.vercel.app`) | `apps/storefront` |
| Painel da Fabin | Vercel, projeto `delivery-admin-fabin` (`delivery-admin-five.vercel.app` / `delivery-admin-fabin.vercel.app`) | `apps/admin` |
| catalog-api | Railway, projeto `delivery`, serviço `clever-forgiveness` | `services/catalog-api` |
| orders-api | Railway, projeto `delivery`, serviço `delivery` | `services/orders-api` |
| gateway (público) | Railway, projeto `delivery`, serviço `adequate-upliftment` (`adequate-upliftment-production-af86.up.railway.app`) | `services/gateway` |
| Banco | PostgreSQL do mesmo projeto na Railway | — |

O WaDelivery e a Fabin usam **o mesmo backend e o mesmo banco**. Qualquer publicação precisa manter a Fabin funcionando exatamente como hoje — por isso o ensaio de compatibilidade (abaixo) antes de cada mudança de backend. Os projetos da Fabin na Vercel só copiam os arquivos estáticos (build de ~4 s) e obedecem à mesma trava (`ignoreCommand`: só a `release` publica).

> **Decisão de 24/11/2026:** o wadelivery.com.br ganha **backend e banco próprios** (projeto novo na Railway). A Fabin continua no backend atual, sem nenhuma alteração. O roteiro está em [Backend próprio do WaDelivery](#backend-próprio-do-wadelivery). As seções seguintes (backend compartilhado) só valem se um dia a Fabin migrar para esta versão.
>
> **Situação em 11/12/2026:** o backend próprio **ainda não foi criado**. A Fabin já migrou para esta versão (cardápio, painel e backend saem deste repositório, tabela acima), então valem as seções de backend compartilhado e o ensaio de compatibilidade. O roteiro abaixo continua válido para quando a separação for feita.

## Backend próprio do WaDelivery

O resultado é o mesmo fluxo do ambiente local no wadelivery.com.br:
- quem se cadastra em `/criar-loja` vira uma loja no banco e aparece em `/admin/lojas`;
- `/fabin` redireciona para o site real da Fabin.

Nada é feito no projeto da Fabin na Railway nem nos projetos `delivery-fabin` e `delivery-admin-fabin` da Vercel.

### 1. Projeto novo na Railway

Crie um projeto **novo** (não use o da Fabin) com quatro serviços:

| Serviço | Origem | Dockerfile (`RAILWAY_DOCKERFILE_PATH`) | Acesso |
|---|---|---|---|
| Postgres | template PostgreSQL da Railway | — | só rede privada |
| catalog-api | GitHub `wsawebmaster/wadelivery`, branch `release`, raiz do repositório | `services/catalog-api/Dockerfile` | só rede privada; **volume** em `/app/wwwroot/uploads` |
| orders-api | idem | `services/orders-api/Dockerfile` | só rede privada |
| gateway | idem | `services/gateway/Dockerfile` | domínio público (ex.: `api.wadelivery.com.br`) |

- Os três serviços .NET escutam na porta 8080: defina `PORT=8080` em cada um.
- Gere o domínio do gateway antes do primeiro deploy, porque a Vercel precisa dele.
- Configure o health check do gateway em `/api/v1/health`, e o do catalog-api também em `/api/v1/health`.

### 2. Variáveis na Railway

Gere segredos **novos**; não reaproveite os da Fabin. `Jwt__Key` precisa de 32 caracteres ou mais e deve ser **igual** no catalog-api e no orders-api.

**catalog-api**
```
ASPNETCORE_ENVIRONMENT=Production
PORT=8080
Persistence=PostgreSQL
ConnectionStrings__Postgres=Host=${{Postgres.PGHOST}};Port=${{Postgres.PGPORT}};Database=${{Postgres.PGDATABASE}};Username=${{Postgres.PGUSER}};Password=${{Postgres.PGPASSWORD}}
PublicApp__BaseUrl=https://wadelivery.com.br
Cors__Origins__0=https://wadelivery.com.br
Cors__Origins__1=https://www.wadelivery.com.br
Jwt__Key=<segredo novo>
Admin__Username=<usuário>      Admin__Password=<senha forte>
Dev__Username=<usuário>        Dev__Password=<senha forte>
Atendimento__Username=<usuário> Atendimento__Password=<senha forte>
Security__AllowInsecureDefaults=false
Captcha__Enabled=true
Captcha__Provider=turnstile
Captcha__SiteKey=<site key real do Turnstile>
Captcha__SecretKey=<secret key real do Turnstile>
Security__SignupIpSalt=<texto aleatório>
ForwardedHeaders__KnownNetworks__0=fd12::/16
ForwardedHeaders__KnownNetworks__1=10.0.0.0/8
Tenancy__DefaultStoreId=0
ImageSearch__UnsplashAccessKey=<opcional, gratuita>
ImageSearch__PixabayApiKey=<opcional, gratuita>
Prospecting__MaxSearchesPerDay=<opcional, padrão 100; a busca da Prospecção usa o OpenStreetMap, gratuito e sem chave>
```

**orders-api**
```
ASPNETCORE_ENVIRONMENT=Production
PORT=8080
ConnectionStrings__Postgres=<a mesma do catalog-api>
RabbitMq__Enabled=false
Jwt__Key=<o mesmo do catalog-api>
Jwt__Issuer=delivery-catalog
Jwt__Audience=delivery-clients
CatalogApi__BaseUrl=http://${{catalog-api.RAILWAY_PRIVATE_DOMAIN}}:8080
Cors__Origins__0=https://wadelivery.com.br
Cors__Origins__1=https://www.wadelivery.com.br
Tenancy__DefaultStoreId=0
Security__AllowInsecureDefaults=false
```

**gateway**
```
ASPNETCORE_ENVIRONMENT=Production
PORT=8080
CatalogApi__BaseUrl=http://${{catalog-api.RAILWAY_PRIVATE_DOMAIN}}:8080
ReverseProxy__Clusters__catalog__Destinations__d1__Address=http://${{catalog-api.RAILWAY_PRIVATE_DOMAIN}}:8080/
ReverseProxy__Clusters__orders__Destinations__d1__Address=http://${{orders-api.RAILWAY_PRIVATE_DOMAIN}}:8080/
ForwardedHeaders__TrustEdge=true
```

Por que algumas dessas variáveis:
- **`Tenancy__DefaultStoreId=0`.** Neste banco todos os fronts enviam a loja, por slug ou `?tenant=`. A loja padrão só existe para os fronts antigos da Fabin, que não usam este backend.
- **`ForwardedHeaders__TrustEdge=true` (gateway) e `KnownNetworks` (catalog).** Sem elas, o catalog-api enxerga o IP do proxy da Railway em vez do IP do visitante. Todos os cadastros contariam como um único IP, e o limite de `SignupQuota:PerIpPerDay` (2 por dia) travaria o cadastro de todo mundo.
- **Rotinas automáticas.** `Billing__AutoBlockEnabled` e `Signup__CleanupEnabled` ficam desligadas por padrão. Ligue-as depois de conferir o fluxo.

O banco novo começa limpo. O seeder cria a loja 1, uma cópia de demonstração com slug `fabin`, e ela nunca aparece ao público, porque `/fabin` redireciona para o site real.

O usuário padrão do Postgres da Railway é superusuário e ignora o RLS. Isso basta para o teste. Para produção de verdade, crie um papel sem `BYPASSRLS` (veja o AGENTS.md).

### 3. Vercel (projeto do wadelivery.com.br)

Defina as variáveis em *Settings → Environment Variables*, no ambiente Production:
```
API_BASE_URL=https://<domínio do gateway>
NEXT_PUBLIC_API_BASE_URL=https://<domínio do gateway>
PUBLIC_APP_BASE_URL=https://wadelivery.com.br
NEXT_PUBLIC_TURNSTILE_SITE_KEY=<site key real do Turnstile>
FABIN_PUBLIC_URL=https://delivery-fabin.vercel.app
FABIN_ADMIN_URL=https://delivery-admin-fabin.vercel.app
```

No Turnstile (Cloudflare), cadastre os domínios `wadelivery.com.br` e `www.wadelivery.com.br` na site key.

Em *Settings → Git*, troque a **Production Branch** para `release`. Sem isso, um push na `release` gera só uma prévia, e o wadelivery.com.br continua na versão antiga da `main`.

### 4. Publicar

1. Criar a branch `release` a partir de `feat/painel-lojista-cobranca` e enviar com `git push origin release`. A Railway e a Vercel buildam a partir dela; a `main` fica intocada.
2. Esperar o gateway responder em `https://<domínio do gateway>/api/v1/health`.
3. Conferir no wadelivery.com.br:
   - a landing;
   - um cadastro em `/criar-loja` com CAPTCHA, que deve mostrar a senha temporária;
   - a loja nova abrindo em `/{slug}` e o painel em `/{slug}/admin`;
   - a loja nova listada em `/admin/lojas` (login Dev);
   - `/fabin` redirecionando para o site real.
4. Fazer um pedido de teste no cardápio da loja nova e confirmá-lo no painel.

**Rollback:** promova o deployment anterior na Vercel, ou volte a Production Branch para `main`. O backend novo pode ser desligado sem afetar ninguém.

## Travas já incluídas no código

| Trava | Onde | Efeito |
|---|---|---|
| Deploy da Vercel só sob comando | `vercel.json`, `apps/admin/vercel.json`, `apps/storefront/vercel.json` (`ignoreCommand`) | Push em `main` ou em qualquer outra branch **não publica nada**. Builda somente na branch `release` ou com `WADELIVERY_DEPLOY_ENABLED=1` no projeto da Vercel. |
| `/fabin` vai para o site real | `middleware.ts`, `lib/external-stores.ts` | Com `FABIN_PUBLIC_URL` (e `FABIN_ADMIN_URL`) na Vercel, `/fabin`, `/fabin/admin`, `fabin.*` e `?tenant=fabin` redirecionam (307) para a produção atual. Nenhum pedido cai no sistema errado. |
| Loja padrão sem tenant | `Tenancy:DefaultStoreId = 1` nos dois `appsettings.json` | Os fronts atuais da Fabin não enviam `X-Tenant-Slug`. Sem a loja no pedido, o backend novo usa a loja 1, como a versão em produção. |
| Bloqueio automático desligado | `Billing:AutoBlockEnabled = false` | A rotina só marca "vencida", não tira loja do ar. |
| Expiração de lojas abandonadas desligada | `Signup:CleanupEnabled = false` | Nenhuma loja é desativada ou tem arquivos apagados automaticamente. |
| Fabin protegida | `Platform:ProtectedStoreIds = [1]` | Mesmo com as rotinas ligadas, a loja 1 nunca sofre ação automática. |
| Envio para o remoto bloqueado | `RemoteTools:AllowUpload = false` | `upload-to-remote` responde 403. As ferramentas só de leitura continuam. |

## O que o ensaio provou

Ensaio de 24/11/2026: código de produção (`D:\delivery`, `origin/main` de 17/09/2026) contra este projeto, em contêineres e banco isolados.

1. **Upgrade de esquema** (banco criado pelo backend de produção → backend novo):
   - 2 tabelas novas (`platform_audit`, `__EFMigrationsHistory`) e 27 colunas novas;
   - **nada removido ou alterado**.
2. **Fronts atuais da Fabin × backend novo**, todos OK, com zero requisições com erro e zero erros de JavaScript:
   - cardápio: loja, 86 produtos, 87 cards na tela;
   - login do painel;
   - pedido de retirada (201), lista, mudança de status e acompanhamento;
   - edição de produto e da loja;
   - frete;
   - painel com pedidos ao vivo.
3. **Rollback:** o backend de produção volta a rodar no banco já atualizado.
   - Todos os fluxos continuam OK, inclusive lendo os pedidos criados pela versão nova.
   - Voltar a versão é só redeploy do código, **sem restaurar banco**.
4. **Front novo × backend de produção:** cadastro de loja, `/{slug}` e o painel novo **não funcionam** (14 rotas inexistentes). Por isso a ordem é obrigatória: **backend primeiro, front depois**.
5. **Nenhuma ação automática** sobre a Fabin: continua ativa, sem bloqueio e sem registros de auditoria.

### Problemas encontrados e corrigidos antes de qualquer publicação

- **O backend novo não subia no banco da produção.** A migration criava o índice `IX_stores_Slug` antes de existir a coluna `Slug`, e a versão em produção não tem essa coluna. Corrigido na própria migration.
- **O cardápio da Fabin quebraria.** O backend novo exigia o cabeçalho de loja e respondia 400 nas chamadas públicas sem ele. Corrigido com `Tenancy:DefaultStoreId`.
- **O build em Release falhava.** O ImageSharp 3.2.0 exige licença comercial. Voltou para a 3.1.12, a mesma da produção.
  - A 3.1.12 tem alertas de segurança moderados conhecidos, os mesmos da versão em produção hoje.
  - Atualizar (versão corrigida ou licença) é uma decisão à parte.

### Mudanças de esquema depois do ensaio (repetir o ensaio antes de publicar)

- **Planos (30/11/2026):** colunas aditivas `platform_stores.RequestedPlan` (varchar 30) e `platform_stores.RequestedPlanAt` (timestamptz), criadas com `ADD COLUMN IF NOT EXISTS` no seeder. Nada é removido ou alterado.
  - `Plan` continua texto livre: o backend de produção roda com os valores novos (`starter`, `essencial`, `crescimento`, `pro`) como simples rótulo.
  - O cadastro novo nasce no Teste Grátis (15 dias ou 30 pedidos), uma cortesia com prazo; no fim, a rotina passa a loja para o Essencial (ou o plano pedido) com a mensalidade pendente. Sem `Billing:AutoBlockEnabled`, isso só marca vencida.
  - Nos planos pagos o limite de pedidos só avisa (nenhum pedido é recusado). A Fabin (loja protegida) não tem limite nem teste.
  - Lojas existentes não mudam de plano nem de mensalidade.
- **Um Teste Grátis por lojista (30/11/2026):** tabela aditiva `trial_fingerprints` (`CREATE TABLE IF NOT EXISTS`, só hashes) e colunas aditivas `platform_stores.TrialDeniedReason` (varchar 20), `TrialDeniedFrom` (uuid) e `RepeatSuspect` (boolean, padrão false). O boot preenche a tabela a partir das lojas do cadastro (idempotente, protegidas fora).
  - Defina `Security__TrialFingerprintSalt` na Railway (valor aleatório, nunca mais trocado). Sem ele vale `Security:SignupIpSalt` ou a chave JWT; trocar o sal depois faz o sistema "esquecer" quem já usou o teste.
- **Cobrança automática pelo Asaas (30/11/2026):** colunas aditivas em `platform_stores` (`GatewayCustomerId`, `GatewaySubscriptionId`, `AutoBillingStatus`, `AutoBillingError`, `AutoBillingValue`, `AutoBillingCycle`, `AutoBillingCheckedAt`, `NextInvoiceUrl`) e tabela aditiva `payment_events`. Desligada por padrão (`Payments:Enabled=false` no appsettings): sem as variáveis nada muda.
  - Para ligar: primeiro no **sandbox** (`Payments__Asaas__BaseUrl=https://api-sandbox.asaas.com/v3`), depois produção (`https://api.asaas.com/v3`). Variáveis na Railway: `Payments__Enabled=true`, `Payments__Asaas__ApiKey` (chave da conta Asaas, só no servidor) e `Payments__Asaas__WebhookToken` (texto aleatório).
  - No Asaas (Integrações → Webhooks): URL `https://<gateway>/api/v1/payments/webhooks/asaas`, o mesmo token, eventos de cobrança. A rota já passa pelo gateway (`/api/v1/{**catch-all}`).
  - A Fabin (protegida) nunca recebe assinatura. Lojas antigas só entram com "Ligar nesta loja" no painel Dev.
- **Indique e ganhe (08/12/2026):** colunas aditivas e nulas em `platform_stores` (`ReferredByStoreId` uuid, `ReferralSuspect` boolean, `ReferralRewardedAt` timestamptz, `ReferralRewardPaymentId` varchar 40) e índice `IX_platform_stores_ReferredByStoreId`, criados com `ADD COLUMN IF NOT EXISTS` no seeder. Nada muda nas lojas existentes; o backend anterior ignora as colunas. Testado localmente: boot sem erro, crédito aplicado (R$ 0, vencimento +1 mês), repetição recusada (409), estorno volta o crédito a pendente e quem indicou em teste é recusado.
- **Marmitaria: grupos de escolha e prato do dia (10/12/2026):** só a coluna aditiva e nula `products.AvailableDays` (varchar 20; "0,3,6" com 0 = domingo; nula = todos os dias), criada com `ADD COLUMN IF NOT EXISTS` no seeder. Os grupos de escolha usam o `ModifierGroupsJson` que já existia. Nada muda nas lojas existentes; o backend anterior ignora a coluna. Ensaiado (ver abaixo).

### Ensaio de 01/12/2026 (commit `6c325a8`, depois dos planos, teste único e Asaas)

Mesmo roteiro do ensaio anterior: código de produção (`D:\delivery`, `origin/main` de 17/09/2026, exportado com `git archive`) e fronts atuais da Fabin contra este código, em Docker isolado (`ensaio-*`, banco novo). Fluxos sem `X-Tenant-Slug`: loja, cardápio (86 produtos, 87 cards no navegador), login, pedido de retirada (201), lista, status, acompanhamento, dashboard, frete, edição de produto e da loja, mesas, cancelamento, sem erro de JavaScript nem requisição com erro.

| Rodada | Resultado |
|---|---|
| 1. Backend de produção | 20/20 |
| 2. Backend novo no mesmo banco | 20/20; loja e cardápio **idênticos** à rodada 1 (campos da produção iguais; só campos novos acrescentados) |
| 3. Rollback para o backend de produção | 20/20; lê os pedidos criados pela versão nova; loja e cardápio iguais à rodada 1 |

- **Esquema:** 94 colunas acrescentadas em 12 tabelas (incluindo as novas `trial_fingerprints`, `payment_events`, `store_onboarding`, `platform_settings`, `email_confirmation_tokens`); **nenhuma removida ou alterada**.
- **Fabin intocada:** nenhuma auditoria automática, nenhuma impressão de teste grátis, nenhum evento/assinatura do Asaas, ativa e sem bloqueio.
- **Na subida, o catalog-api novo leva alguns segundos aplicando o esquema** antes de atender (o gateway já responde e devolve 502 nesse intervalo). Na Railway, o health check do catalog-api evita trocar a versão antes de ela estar pronta.
- **Observação:** o seeder da produção cria o registro da Fabin em `platform_stores` com `Plan = "starter"`, que no código novo é o id do Teste Grátis. Como a loja 1 é protegida, nenhuma regra de teste se aplica (conferido); só o painel Dev exibe o rótulo "Teste Grátis" para ela. Não aplique plano na Fabin pelo painel Dev.

**Variáveis a acrescentar no catalog-api da Railway** (as atuais continuam): `Security__TrialFingerprintSalt=<texto aleatório, nunca mais trocado>`. **Não** defina `Payments__*` no primeiro deploy: a cobrança automática fica desligada até a Fabin ser conferida; depois, ligue primeiro com a chave do sandbox.

### Ensaio de 01/12/2026 — pizza meio a meio e combos

Agora a produção roda a branch `release`; o ensaio comparou a release publicada (`a598e64`) com o código novo, no mesmo banco isolado.

- Esquema: colunas aditivas `categories.HalfHalf` (boolean, padrão false) e `products.ComboItemsJson` (texto, nulo). O pedido ganhou o campo opcional `halfProductId` no item, gravado no `ItemsJson` (sem coluna nova).
- Rodadas: release 20/20, código novo 20/20 (mais o fluxo real: categoria meio a meio, combo, pedido cobrado pelo sabor mais caro e combinação inválida recusada) e rollback para a release 20/20, que lê o pedido meio a meio e o cardápio com o combo.

### Encomendas (01/12/2026)

- Esquema: colunas aditivas `products.LeadTimeValue` (int) e `LeadTimeUnit` (varchar 8), `stores.OrderCutoff` (varchar 5), `MaxAdvanceDays` (int) e `AcceptScheduledOrders` (boolean; nulo = desligada, como o padrão novo), `orders.ScheduledForUtc` (timestamptz). Tudo nulo por padrão: nenhuma loja muda até marcar um produto como sob encomenda. Ensaio release (`f75f1f5`) → novo → rollback: 20/20 nas três rodadas; no código novo, encomenda sem data e antes do prazo recusadas, encomenda válida gravada com `ScheduledForUtc`, pedido comum ignora a data; o rollback lê a encomenda e o cardápio. Repetido com a chave "Aceitar encomendas" (release `f75f1f5` → novo → rollback): 20/20 nas três rodadas; a loja e o cardápio da Fabin devolvem exatamente os mesmos valores (só três campos novos na loja); cardápio e painel novos no navegador contra o backend novo do ensaio: pedido comum sem data, encomenda com data gravada, encomendas pausadas (selo, + bloqueado, servidor recusa, pedido comum segue) e o painel com o filtro Encomendas, sem erro de JavaScript nem 5xx; o pedido comum lê o cardápio uma vez só, como antes.

### Aba Marketing (01/12/2026)

- Esquema: colunas aditivas `platform_stores.SignupUtmSource`, `SignupUtmMedium`, `SignupUtmCampaign` (varchar 60), `SignupReferrer` (varchar 100), `SignupHowFound` (varchar 30) e a tabela aditiva `marketing_daily` (dia, evento, chave, contagem), sem RLS e sem dado de pessoa.
- Rota pública nova `POST /api/v1/analytics/landing` (passa pelo catch-all do gateway), com limite próprio.

### Ensaio de 08/12/2026 — Indique e ganhe (release `97b4775` → `74175d6` → rollback)

Feito no Linux: as duas versões exportadas com `git archive` para `.dev/ensaio` (ignorada pelo git; o Docker não enxerga pastas temporárias isoladas), projeto `ensaio-*`, portas 55100/55432, banco novo e rotinas automáticas desligadas como em produção. Fluxos da Fabin sem `X-Tenant-Slug` (loja, cardápio com 86 produtos, status, login, motivos de cancelamento, abrir pedidos, pedido de retirada 201, lista, aceitar, acompanhamento pelo token, dashboard, frete, edição da loja e de produto, mesas, cancelamento, aviso de cobrança, lista da plataforma pelo Dev, pedidos de outras rodadas).

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 21/21 |
| 2. Código novo no mesmo banco | 23/23 (mais `GET /admin/referrals` da Fabin = desligado e indicações da Fabin no Dev); loja e cardápio **idênticos** à rodada 1; registro da plataforma só com os 4 campos novos |
| 3. Rollback para a release | 21/21; lê os pedidos criados pela versão nova; loja e cardápio idênticos à rodada 1; também 21/21 com os 4 campos de indicação **preenchidos** no registro da Fabin |

- **Esquema:** só as 4 colunas aditivas de `platform_stores` (e o índice); nada removido ou alterado. Nenhum erro nos logs das três rodadas.
- **Fabin intocada:** ativa, sem bloqueio, nenhuma auditoria automática nem impressão de teste grátis.
- **Front novo × backend antigo:** `GET /admin/referrals` dá 404 e o painel do lojista só esconde o card.
- **Cuidados ao repetir:** as duas versões geram imagens com o mesmo nome (`ensaio-catalog-api` etc.), então **toda troca de versão precisa de `--build`** (confira pela rota nova: 404 = release). Se o PostgreSQL for recriado entre as rodadas (a pasta de origem muda), reinicie também o orders-api: com conexões antigas no pool, o primeiro pedido dá 500 (57P01).
- **Observação já existente na release:** ao ligar, o backend grava `""` no `LogoUrl` da Fabin em `platform_stores` quando estava nulo (a loja não tem logo). Acontece igual na release e no código novo.

### Ensaio de 10/12/2026 — Marmitaria: grupos de escolha e prato do dia (release `6901b28` → `f820dbb` → rollback)

Feito no Windows com o Docker do WSL: as duas versões exportadas com `git archive` para `.dev/ensaio/release` e `.dev/ensaio/novo`, com uma pasta `data` única para as duas. Em cada cópia do `docker-compose.yml`: contêineres `ensaio-*`, portas 55100/55432, build Release e `Billing__AutoBlockEnabled`/`Signup__CleanupEnabled` em `"false"`, como em produção. Projeto `ensaio`, banco novo, `--build` a cada troca de versão e reinício do orders-api depois de cada troca. Fluxos da Fabin sem `X-Tenant-Slug`: health, loja, cardápio (86 produtos), status da loja, login, motivos de cancelamento, pedido de retirada (201), lista, aceitar, acompanhamento pelo token, dashboard, frete, edição de produto sem mudança, edição da loja, mesas, aviso de cobrança e cancelamento.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 17/17 |
| 2. Código novo no mesmo banco | 19/19 (mais: gravar `availableDays` num produto da Fabin e pedido com ele fora do dia recusado com `day_unavailable`); loja **idêntica** à rodada 1; cardápio idêntico exceto pelo campo novo `availableDays` (nulo) em cada produto |
| 3. Rollback para a release | 17/17 com a coluna **preenchida** num produto; loja e cardápio idênticos à rodada 1 (a release ignora a coluna e segue vendendo o produto) |

- **Esquema:** só a coluna aditiva `products.AvailableDays`; nada removido ou alterado.
- **Logs:** nenhuma linha de erro (ERR/FTL/fail/Unhandled) no catalog-api, orders-api e gateway.
- **Front novo × backend antigo:** o painel envia `availableDays`, que o backend antigo ignora (os dias não ficam gravados); o cardápio sem o campo trata todos os produtos como servidos todos os dias. A tela "Monte sua marmita" usa os grupos que o backend antigo já devolve.

### Ensaio de 10/12/2026 — Ferramentas: backup das lojas do remoto (release `7bd6535` → `407cdc3` → rollback)

Mesmo roteiro do ensaio anterior (Windows + Docker do WSL, `.dev/ensaio/release` e `.dev/ensaio/novo` por `git archive`, projeto `ensaio`, portas 55100/55432, build Release, rotinas automáticas em `"false"`, banco novo, `--build` e reinício do orders-api a cada troca). Fluxos da Fabin sem `X-Tenant-Slug`: health, loja, cardápio (86 produtos), status da loja, login do administrador, motivos de cancelamento, pedido de retirada (201), lista, aceitar, acompanhamento pelo token, dashboard, frete, cardápio do painel, edição de produto sem mudança, edição da loja, mesas, aviso de cobrança, cancelamento, pedidos de outras rodadas, login Dev e lista da plataforma pelo Dev.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 22/22 (`GET /admin/tools/export` = 404) |
| 2. Código novo no mesmo banco | 25/25: mais a exportação (lista com 1 loja; Fabin com 103 produtos e 3 pedidos, **sem** `BackPassword`, `BackUsername`, `DatabaseUrl`, `ApiKey` nem `PasswordHash`), recusada sem login (401) e para o administrador da loja (403); loja, cardápio e os 76 campos do registro da plataforma **idênticos** à rodada 1 |
| 3. Rollback para a release | 22/22; lê os pedidos das rodadas 1 e 2; loja e cardápio idênticos à rodada 1 |

- **Esquema:** nenhuma alteração (só rotas novas, todas do perfil Dev).
- **Logs:** nenhuma linha de erro (ERR/FTL/fail/Unhandled) no catalog-api, orders-api e gateway nas três rodadas.
- **Backup de ponta a ponta** (antes do ensaio, com um segundo ambiente como remoto): loja criada no local com cardápio, mesa, pedido (Id remapeado, a mesa acompanhou), pagamento e 3 imagens; depois, segundo pagamento, preço e pedido novos aplicados e o que só existia no local substituído; a comparação seguinte deu zero diferenças. O modo "backend próprio" (Fabin) não foi exercitado para não consultar o backend real dela.
- **Para usar:** depois do deploy, `TOOLS_REMOTE_BASE_URL` (endereço do gateway, não o do site) e `TOOLS_REMOTE_DEV_USERNAME/PASSWORD` no `.env` local e recriar o catalog-api.

### Ensaio de 10/12/2026 — Garçom padrão sem senha conhecida (release `8a5374d` → código novo → rollback)

Mesmo roteiro do ensaio anterior (`git archive` da release e da árvore de trabalho, projeto `ensaio`, banco novo, `--build` e reinício do orders-api a cada troca). Além dos 25 fluxos da Fabin, uma loja criada pelo Dev na rodada 1 (versão publicada: garçom `garcom-garcom-ensaio` com a senha `123456`).

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 25/25; o garçom da loja nova entra com `123456` (200) — a falha corrigida |
| 2. Código novo no mesmo banco | 25/25; boot: "1 conta(s) com senha/PIN iniciais conhecidos foram protegidas"; login com `123456` = 401; loja, cardápio (86 produtos) e os 76 campos da Fabin idênticos à rodada 1 |
| 3. Rollback para a release | 25/25; lê os pedidos das três rodadas; o garçom continua recusado com `123456` (401) |

- **Esquema:** nenhuma alteração (usa colunas que já existem: `PasswordHash`, `PinHash`, `MustChangePassword`).
- **Logs:** nenhuma linha de erro no catalog-api, orders-api e gateway.
- **Produção:** só a Fabin, protegida e sem garçom padrão — o boot não deve alterar nenhuma conta. Lojas que já usavam o garçom padrão precisam definir senha e PIN na Equipe ("Definir senha" / "Definir PIN").

### Ensaio de 10/12/2026 — Busca de cliente com pedidos de mesa (release `0d052de` → código novo → rollback)

Mesmo roteiro (Windows + Docker do WSL, `git archive` da release em `.dev/ensaio/release` e `novo` = release + `CustomerOrderSearch.cs`, projeto `ensaio`, banco novo, `--build` a cada troca). Antes da rodada 1, o banco do ensaio recebeu consumo no local ligado e uma mesa. Além dos fluxos da Fabin, a busca de cliente (`GET /orders/customers/search`): pedido de retirada por nome e por telefone, pedido de mesa feito pela equipe com nome e outro sem nome ("Cliente").

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 27/27; a busca não traz o pedido de mesa (comportamento antigo) |
| 2. Código novo no mesmo banco | 28/28; a busca traz o pedido de mesa com nome ("Mesa 1") e continua ignorando a mesa sem nome; loja e cardápio idênticos à rodada 1 |
| 3. Rollback para a release | 28/28; volta a não trazer mesas; lê os pedidos das três rodadas; loja e cardápio idênticos |

- **Esquema:** nenhuma alteração (só o filtro da consulta).
- **Logs:** orders-api e gateway sem erro. No catalog-api, só `57P01` logo após a troca de pasta (PostgreSQL recriado; conexões antigas no pool), com o cardápio público vazio por alguns segundos; reiniciar o catalog-api junto com o orders-api a cada troca evita (feito na rodada 3).
- **Roteiro:** o fluxo de status atual exige Confirmado (`Accepted`) antes de Em preparo; o passo "aceitar pedido" do teste segue a próxima etapa indicada pelo servidor.

### Ensaio de 10/12/2026 — Cabeçalhos de segurança, CORS sem rede local em produção e painel sem logins de demonstração (release `b2571a2` → código novo → rollback)

Mesmo roteiro (Windows + Docker do WSL, `git archive` da release; `novo` = release + as alterações de segurança, projeto `ensaio`, banco novo com consumo no local e uma mesa, `--build` e reinício do catalog-api e do orders-api a cada troca). Além dos fluxos da Fabin e da busca de cliente, no código novo: cabeçalhos no gateway, numa resposta repassada pela API e num 404; CORS com a origem configurada (liberada) e com uma origem de rede privada (recusada fora de desenvolvimento); logo PNG enviado e servido com `image/png` + `nosniff`.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 27/27 |
| 2. Código novo no mesmo banco | 34/35 na primeira tentativa: as respostas repassadas pelo gateway saíam com os cabeçalhos duplicados (`DENY, DENY`), porque as APIs já os mandam e o proxy os copia. Corrigido no gateway (valores gravados no `OnStarting`, substituindo os da API) → 36/36; loja e cardápio idênticos à rodada 1 |
| 3. Rollback para a release | 28/28; lê os pedidos das três rodadas; loja e cardápio idênticos |

- **Esquema:** nenhuma alteração.
- **Logs:** nenhum erro fora o `57P01` esperado na troca de pasta (logs da rodada 3; os contêineres da rodada 2 foram recriados no rollback).
- **Site (Next, `next start` local):** `/`, `/fabin/admin`, `/legacy-admin/index.html`, `/storefront/index.html` e `/fabin` com `nosniff`, `SAMEORIGIN`, `frame-ancestors 'self'`, `Referrer-Policy` e `Permissions-Policy`; scripts e CSS com o tipo correto. No site a `Permissions-Policy` **não** bloqueia USB nem serial: o painel da loja imprime por WebUSB/Web Serial dentro do iframe de `/{slug}/admin`.
- **Produção:** o CORS deixa de aceitar origens de rede local (localhost, 192.168…) quando `ASPNETCORE_ENVIRONMENT` não é `Development`; os domínios publicados precisam estar em `Cors__Origins` (como já estão para o painel e o cardápio). Quem abrir o cardápio ou o painel por um endereço local apontando para a API de produção deixa de conseguir.

### Ensaio de 10/12/2026 — Aviso de loja nova por Telegram e e-mail juntos (release `8a3961c` → código novo → rollback)

Mesmo roteiro (Windows + Docker do WSL, `git archive` da release em `.dev/ensaio/release` e `novo` = release + `EmailSender.cs`/`NewStoreNotifier.cs` e testes, projeto `ensaio`, banco novo, `--build` e reinício do catalog-api e do orders-api a cada troca). O aviso fica desligado no ensaio (nenhuma mensagem real é enviada); a nova regra é coberta pelos testes de unidade.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 22/22 |
| 2. Código novo no mesmo banco | 31/31 (inclui cabeçalhos e CORS); loja e cardápio idênticos à rodada 1 |
| 3. Rollback para a release | 23/23; loja e cardápio idênticos |

- **Esquema:** nenhuma alteração.
- **Logs:** nenhum erro no catalog-api, orders-api e gateway.
- **Produção:** `Email__From`, `Email__FromName`, `Email__Smtp__*` (Gmail com senha de app) e `Notify__Email__To` cadastrados no catalog-api; `Email__Enabled` ficou ausente no primeiro momento e foi ligado (`true`) em seguida, a pedido, para os lojistas receberem o "Confirmar e criar senha".
- **Descoberto na loja de teste:** a Railway **bloqueia SMTP de saída** (portas 25/465/587) nos planos Free, Trial e Hobby — o Gmail dava "tempo esgotado" e cada cadastro esperava ~15–20 s. `Email__Enabled` voltou a `false` e o envio passou a poder sair pela **API do Brevo** (HTTPS): `Email__Brevo__ApiKey` no catalog-api (o SMTP fica ignorado quando a chave existe). Ver [E-mail em produção (Brevo)](#e-mail-em-produção-brevo).

### Ensaio de 11/12/2026 — Envio de e-mail pela API do Brevo (release `52ba9d1` → código novo → rollback)

Mesmo roteiro (`git archive` da release; `novo` = release + `EmailSender.cs`, `Program.cs` e testes). Feito à meia-noite: como a Fabin do ensaio fecha às 23:55, o `ScheduleJson` da loja 1 **do banco do ensaio** foi aberto 00:00–23:59 antes da rodada 1 (sem isso o pedido de teste dá 409 `store_unavailable` nas três versões). Envio de e-mail desligado no ensaio; o envio real pelo Brevo foi testado à parte (HTTP 201) e a regra pelos testes de unidade.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 22/22 |
| 2. Código novo no mesmo banco | 31/31; loja e cardápio idênticos |
| 3. Rollback para a release | 23/23; loja e cardápio idênticos |

- **Esquema:** nenhuma alteração. **Logs:** nenhum erro.
- **Brevo:** a conta precisa estar **sem bloqueio por IP** (Segurança → IPs autorizados): a Railway sai por IPs que mudam. Use a chave de **API** (`xkeysib-…`), não a SMTP.

### Ensaio de 11/12/2026 — Prospecção: leads perto de você, data do mapa e segmento pelo mapa (release `58a3a8f` → `9e3885e` → rollback)

Mesmo roteiro (Windows + Docker do WSL, `git archive` da release publicada e do commit novo em `.dev/ensaio/release` e `novo`, projeto `ensaio`, portas 55100/55432, build Release, rotinas automáticas em `"false"`, banco novo, `--build` e reinício do catalog-api e do orders-api a cada troca). Além dos fluxos da Fabin, o roteiro `.dev/ensaio/prospects.mjs`: lead criado na versão publicada (com endereço), lido, localizado e editado no código novo e editado/contatado de novo no rollback.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 22/22; prospecção 5/5 (cria lead; `POST …/prospects/locate` e `GET …/prospects/segment-suggestions` = 405, rotas inexistentes) |
| 2. Código novo no mesmo banco | 31/31, loja e cardápio idênticos; prospecção 8/8: o lead antigo vem com `latitude`/`longitude`/`geoSource`/`osmEditedAt` nulos, "Localizar" grava a posição pelo endereço, a revisão de segmentos responde (só leitura), mudar o endereço limpa a posição e ela é refeita |
| 3. Rollback para a release | 23/23, loja e cardápio idênticos; prospecção 6/6: a release lista, edita, registra contato e cria lead com as colunas novas preenchidas |

- **Esquema:** colunas aditivas e nulas `prospects.Latitude`, `Longitude` (double precision), `GeoSource` (varchar 20) e `OsmEditedAt` (timestamptz); nada removido. A tabela `prospects` não é lida pela Fabin.
- **Logs:** nenhum erro no catalog-api, orders-api e gateway do ensaio (rodada de rollback) nem no catalog-api local com o código novo, usado nos testes de tela.
- **Depois do deploy:** na aba Leads, "Localizar leads" (posição e data do mapa dos leads já cadastrados) e "Revisar segmentos pelo mapa" (troca só o que o Dev marcar).

### Ensaio de 11/12/2026 — Localização dos leads em produção: cidade pelo Open-Meteo e "Tentar de novo" (release `11940aa` → código novo → rollback)

Depois do deploy de `11940aa`, "Localizar leads" em produção localizou 91 de 245 leads e marcou 154 como "falhou": nos logs da Railway, o Photon recusa conexão e o Nominatim responde 629 (limite) a pedidos em série; só o Open-Meteo atende, e ele só entende o nome da cidade. Correção: leads só com cidade usam `GeoService.GeocodeCityAsync` (Open-Meteo pelo nome, estado conferido pela UF, cache), endereços com 1,1 s entre consultas, cidade inexistente fica "falhou" (antes a busca por texto achava um ponto qualquer) e `POST …/prospects/locate?retryFailed=true` reprocessa os que falharam. Sem alteração de esquema.

| Rodada | Resultado |
|---|---|
| 1. Release publicada | 22/22; localização 6/6 (cria leads só com cidade, com endereço e com cidade inexistente — esta ganha posição errada, o comportamento corrigido) |
| 2. Código novo no mesmo banco | 31/31, loja e cardápio idênticos; localização 9/9: centro de Sertãozinho pelo Open-Meteo, cidade inexistente = "falhou" sem posição, "tentar de novo" reprocessa, endereço mantido, revisão de segmentos responde |
| 3. Rollback para a release | 23/23, loja e cardápio idênticos; localização 6/6 (lê, edita, registra contato e localiza) |

- **Logs:** nenhum erro no catalog-api, orders-api e gateway (rodadas 2 e 3).
- **Depois do deploy:** "Tentar de novo" no painel (ou `locate?retryFailed=true`) para os 154 leads marcados como "falhou".

### E-mail em produção (Brevo)

1. Conta gratuita em brevo.com (300 e-mails/dia). Em **Remetentes, domínios e IPs → Remetentes**, adicionar `wadelivery.com.br@gmail.com` e confirmar pelo link que chega nessa caixa.
2. Em **SMTP e API → Chaves de API**, gerar uma chave (`xkeysib-…`). Ela fica só na variável `Email__Brevo__ApiKey` do catalog-api (nunca no front nem no repositório).
3. Publicar o código com o envio pelo Brevo e só então ligar `Email__Enabled=true` (o aviso de loja nova por e-mail não depende dela).
4. Depois, com domínio próprio: autenticar `wadelivery.com.br` no Brevo (SPF/DKIM/DMARC no DNS) e trocar `Email__From` — sem mudança de código.

## Etapa 0 — Conferir nos painéis (antes do primeiro push)

- **Vercel**, projeto(s) ligado(s) a `wsawebmaster/wadelivery`:
  - branch de produção, domínios e se previews de outras branches estão ativos;
  - variáveis `NEXT_PUBLIC_API_BASE_URL` e `API_BASE_URL` em Production e Preview;
  - **Root Directory**: a trava cobre a raiz, `apps/admin` e `apps/storefront`.
- **Railway**, cada serviço (catalog, orders, gateway): **de qual repositório e branch** faz deploy. Antes da migração o esperado era `wsawebmaster/delivery`; desde então (11/12/2026) os três publicam de `wsawebmaster/wadelivery`, branch `release` — um push na `release` vai direto para a produção da Fabin.
- O push em si é seguro com a trava da Vercel: o código vai para o GitHub e nada é publicado.

## Roteiro de publicação (quando decidir)

1. **Backup:** `pg_dump` do PostgreSQL da Railway, guardado fora do servidor.
2. **Backend:** trocar a origem dos serviços na Railway para este código, com as variáveis atuais mantidas (Cors, Jwt, conexões).
   - **Antes de trocar**, conferir que o serviço tem health check, para que uma versão que não sobe não substitua a atual.
   - Não definir `Billing__AutoBlockEnabled`, `Signup__CleanupEnabled` nem `RemoteTools__AllowUpload`: os padrões seguros valem.
3. **Conferência com os fronts atuais da Fabin:**
   - abrir o cardápio e o painel;
   - fazer um pedido de teste de retirada, confirmar e cancelar;
   - conferir frete e edição de produto.
4. **Front do WaDelivery:**
   - na Vercel, definir `FABIN_PUBLIC_URL` e `FABIN_ADMIN_URL`, mais as chaves reais do Turnstile;
   - publicar pela branch `release`, ou com `WADELIVERY_DEPLOY_ENABLED=1`;
   - conferir que `/fabin` redireciona.
5. **Ligar as rotinas aos poucos,** se e quando quiser: `Billing__AutoBlockEnabled=true` e depois `Signup__CleanupEnabled=true`. A Fabin continua protegida.

## Aviso de loja nova (opcional)

Desligado por padrão. Para ser avisado a cada cadastro, defina no backend `NOTIFY_ENABLED=true`,
`NOTIFY_TELEGRAM_BOT_TOKEN` e `NOTIFY_TELEGRAM_CHAT_ID` (bot criado no @BotFather, só de envio) e
`NOTIFY_EMAIL_TO`; os dois canais recebem cada cadastro. O e-mail usa o envio de `Email__*` (API do
Brevo com `Email__Brevo__ApiKey` — obrigatório na Railway, que bloqueia SMTP fora do plano Pro — ou SMTP
`Email__Smtp__Host/Port/Username/Password` em outros servidores) e **não** precisa de `Email__Enabled=true`
— essa chave liga o "Confirmar e criar senha" aos lojistas. SMTP com Gmail: `smtp.gmail.com`, porta 587,
usuário = o próprio endereço, senha = senha de app (exige verificação em duas etapas na conta). O token fica só na variável de ambiente do servidor. A mensagem não leva e-mail, WhatsApp, documento nem senha do dono; falha no aviso nunca
afeta o cadastro. Sem coluna nova nem migration.

## Rollback

| Parte | Como voltar |
|---|---|
| Backend | Redeploy do deployment anterior na Railway. O esquema novo é aditivo e a versão anterior roda nele (ensaiado). |
| Front | Remover `WADELIVERY_DEPLOY_ENABLED` e promover o deployment anterior na Vercel. |
| Banco | Só em último caso, restaurar o `pg_dump` do passo 1. Os pedidos feitos depois dele se perdem. |

## Como repetir o ensaio

1. Exportar o código de produção sem alterar o `D:\delivery`: `git -C D:\delivery archive origin/main | tar -x -C <pasta>`.
2. Subir em projeto Docker isolado: nomes `ensaio-*`, portas 55100, 55432, 58080 e 58081, volume `ensaio_pgdata`.
3. Rodar o teste de fluxos da Fabin, sem `X-Tenant-Slug`, em três momentos: backend antigo, depois backend novo, depois backend antigo de novo.
