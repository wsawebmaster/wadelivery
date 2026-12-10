/**
 * Comparativo do WaDelivery com outras plataformas de delivery (página /admin/comparativo,
 * só perfil Dev). ATUALIZE ESTE ARQUIVO a cada funcionalidade entregue: mude a coluna
 * `wadelivery`, marque a sugestão como feita (`doneAt`) e registre em `CHANGELOG`.
 *
 * Dados dos concorrentes: valores públicos aproximados, pesquisados em 01/12/2026 e revistos em
 * 09/12/2026 nas páginas oficiais de planos (iFood Parceiros, anota.ai, cardapioweb.com, goomer.com.br/planos,
 * menudino.com/restaurante).
 * Preços, planos e módulos mudam com frequência — confira nos sites antes de usar
 * em material comercial. Onde não há confirmação, use 'unknown' em vez de afirmar.
 */

export type Support = 'yes' | 'partial' | 'no' | 'na' | 'unknown'

export interface Competitor {
  key: string
  name: string
  kind: string
  pricing: string
}

export interface FeatureRow {
  feature: string
  /** Situação no WaDelivery e observação curta. */
  wadelivery: { status: Support; note?: string }
  others: Record<string, Support>
}

export interface Suggestion {
  priority: 1 | 2 | 3 | 4
  title: string
  detail: string
  /** Data (AAAA-MM-DD) em que foi entregue; ausente = pendente. */
  doneAt?: string
}

export const COMPARATIVO_UPDATED_AT = '2026-12-10'

export const COMPETITORS: Competitor[] = [
  { key: 'ifood', name: 'iFood', kind: 'Marketplace (o cliente acha a loja no app) — referência de outro segmento', pricing: 'Comissão de 12% (entrega própria) ou 23% (entregador iFood) + 3,2% nos pedidos pagos no app; mensalidade de R$ 110 ou R$ 150 só acima de R$ 1.800/mês (1º mês grátis)' },
  { key: 'anota', name: 'Anota AI', kind: 'Robô de WhatsApp + cardápio digital (adquirida pelo iFood)', pricing: 'Sem comissão por pedido; R$ 99,99/mês até 150 pedidos, R$ 199,99 até 250 e R$ 299,99 acima (anual: R$ 99,99/mês sem limite); 7 dias grátis; pagamento online com taxa (Pix 0,99%, cartão 3,49% a 4,69%)' },
  { key: 'cardapioweb', name: 'Cardápio Web', kind: 'Cardápio digital próprio + mesas e comandas', pricing: 'Sem comissão; planos Delivery, Mesas e Premium de ~R$ 170 a ~R$ 625/mês conforme a operação (a página não detalha os módulos)' },
  { key: 'goomer', name: 'Goomer', kind: 'Cardápio digital + pedido na mesa (QR), tablet e totem', pricing: 'Grátis até 30 pedidos/mês (depois R$ 1,39 por pedido); Básico R$ 99,90, Automatizar R$ 184,90 e Integrar R$ 299,90/mês (40% menos no anual); QR Code na mesa +R$ 70/mês' },
  { key: 'consumer', name: 'Consumer (MenuDino)', kind: 'PDV (Windows), cardápio digital e emissor fiscal', pricing: 'Sem comissão; MenuDino Grátis para até 30 pedidos/mês e Assinatura R$ 179,90/mês no plano anual (pedidos ilimitados, PDV Windows incluso)' },
]

export const WADELIVERY_PRICING = 'Sem comissão: teste grátis de 15 dias ou 30 pedidos, depois Essencial R$ 100 (até 80 pedidos/mês), Crescimento R$ 150 (até 200) e Pro Ilimitado R$ 230; passar do limite só avisa'

export const FEATURES: FeatureRow[] = [
  { feature: 'Cardápio online com link próprio da loja', wadelivery: { status: 'yes', note: '/{slug} com SEO e prévia no WhatsApp; tema claro/escuro que segue o aparelho' }, others: { ifood: 'partial', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Sem comissão por pedido no canal próprio', wadelivery: { status: 'yes', note: 'só mensalidade fixa' }, others: { ifood: 'no', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Pedido pela mesa (QR Code) e garçom', wadelivery: { status: 'yes', note: 'cartão do QR para imprimir' }, others: { ifood: 'no', anota: 'partial', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Balcão e telefone com busca do cliente', wadelivery: { status: 'yes', note: '"Repetir pedido"' }, others: { ifood: 'no', anota: 'partial', cardapioweb: 'yes', goomer: 'no', consumer: 'yes' } },
  { feature: 'Taxa de entrega calculada pelo endereço', wadelivery: { status: 'yes', note: 'raio ou bairro' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Proteção contra preço adulterado no navegador', wadelivery: { status: 'yes' }, others: { ifood: 'yes', anota: 'unknown', cardapioweb: 'unknown', goomer: 'unknown', consumer: 'unknown' } },
  { feature: 'Pagamento online (Pix com confirmação automática ou cartão)', wadelivery: { status: 'no', note: 'só mostra a chave Pix' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Acompanhamento do pedido pelo cliente', wadelivery: { status: 'yes', note: 'link com status por pedido' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Domínio ou aplicativo próprio da loja', wadelivery: { status: 'no', note: 'endereço /{slug}; domínio próprio é sugestão' }, others: { ifood: 'no', anota: 'unknown', cardapioweb: 'unknown', goomer: 'unknown', consumer: 'yes' } },
  { feature: 'Atendimento automático no WhatsApp', wadelivery: { status: 'no', note: 'só abre o link' }, others: { ifood: 'no', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'partial' } },
  { feature: 'Cupom de desconto / promoção', wadelivery: { status: 'no' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'partial' } },
  { feature: 'Fidelidade / cashback', wadelivery: { status: 'no' }, others: { ifood: 'partial', anota: 'partial', cardapioweb: 'yes', goomer: 'yes', consumer: 'unknown' } },
  { feature: 'Pizza meio a meio / combos', wadelivery: { status: 'yes', note: '2 sabores pelo mais caro; combo com itens fixos e preço de/por' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Grupos de escolha no produto (tamanho, carne, guarnições, com mínimo e máximo)', wadelivery: { status: 'yes', note: 'o cliente monta o item numa tela antes do carrinho; modelos prontos para marmitaria' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Prato do dia (produto só em certos dias da semana)', wadelivery: { status: 'yes', note: 'fora do dia o produto some do cardápio e o pedido é recusado' }, others: { ifood: 'unknown', anota: 'unknown', cardapioweb: 'unknown', goomer: 'unknown', consumer: 'unknown' } },
  { feature: 'Pedido agendado', wadelivery: { status: 'partial', note: 'encomendas: prazo do produto e data/hora escolhidas; pedido comum agendado ainda não' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Controle de estoque / pausar item esgotado', wadelivery: { status: 'partial', note: 'só disponível/indisponível' }, others: { ifood: 'partial', anota: 'partial', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Gestão de entregadores', wadelivery: { status: 'no' }, others: { ifood: 'yes', anota: 'partial', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Tela da cozinha (KDS)', wadelivery: { status: 'no' }, others: { ifood: 'no', anota: 'partial', cardapioweb: 'yes', goomer: 'yes', consumer: 'partial' } },
  { feature: 'Nota fiscal (NFC-e)', wadelivery: { status: 'no' }, others: { ifood: 'no', anota: 'partial', cardapioweb: 'yes', goomer: 'no', consumer: 'yes' } },
  { feature: 'Integração com iFood (pedidos do iFood no mesmo painel)', wadelivery: { status: 'no' }, others: { ifood: 'na', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'unknown' } },
  { feature: 'Avaliação do pedido pelo cliente', wadelivery: { status: 'no' }, others: { ifood: 'yes', anota: 'unknown', cardapioweb: 'yes', goomer: 'partial', consumer: 'unknown' } },
  { feature: 'Impressão de cupom (cozinha/balcão)', wadelivery: { status: 'yes' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Relatórios de vendas', wadelivery: { status: 'yes', note: 'período anterior, canais, horários, dias e produtos; CSV' }, others: { ifood: 'yes', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'yes' } },
  { feature: 'Reativação de clientes inativos (lista + WhatsApp)', wadelivery: { status: 'yes', note: '30/60/90 dias, mensagem pronta via wa.me' }, others: { ifood: 'partial', anota: 'yes', cardapioweb: 'yes', goomer: 'partial', consumer: 'partial' } },
  { feature: 'Cadastro de loja sozinho com teste grátis', wadelivery: { status: 'yes', note: 'teste grátis de 15 dias ou 30 pedidos, um por lojista, e cardápio de exemplo pronto em 14 segmentos' }, others: { ifood: 'partial', anota: 'yes', cardapioweb: 'partial', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Plano grátis permanente (pedidos limitados)', wadelivery: { status: 'no', note: 'só o teste de 15 dias ou 30 pedidos' }, others: { ifood: 'no', anota: 'no', cardapioweb: 'unknown', goomer: 'yes', consumer: 'yes' } },
  { feature: 'Fotos dos produtos de bancos gratuitos (busca pelo nome)', wadelivery: { status: 'yes', note: 'Unsplash e Pixabay; tirar o fundo é opcional' }, others: { ifood: 'unknown', anota: 'unknown', cardapioweb: 'unknown', goomer: 'unknown', consumer: 'unknown' } },
  { feature: 'Personalização visual (cores, card, logo, layout)', wadelivery: { status: 'yes', note: 'forte; tema claro/escuro, logo e ícone pelo assistente' }, others: { ifood: 'no', anota: 'partial', cardapioweb: 'yes', goomer: 'yes', consumer: 'partial' } },
]

export const STRENGTHS: string[] = [
  'Sem comissão: o lojista paga só a mensalidade fixa, a partir de R$ 100 no Essencial (R$ 150 no Crescimento). Num mês de R$ 10 mil, o iFood ficaria com cerca de R$ 1.520 cobrando 12% de comissão ou R$ 2.620 cobrando 23%, já somando a taxa do pagamento no app.',
  'Mesa (QR Code e garçom), balcão, telefone e delivery no mesmo painel — a maioria dos concorrentes de cardápio digital faz bem só uma dessas frentes.',
  'Atendimento por telefone completo: busca do cliente e "Repetir pedido", recurso que normalmente só os sistemas de gestão completa têm.',
  'Encomendas (bolos, tortas, kits) com prazo por produto, data e faixa de horário escolhidas pelo cliente dentro do funcionamento da loja, com corte e antecedência configuráveis.',
  'Visual personalizável (cores, modelos de card, exibição vertical/horizontal, logo e ícone) e cadastro rápido com cardápio de exemplo por segmento.',
  'Preço e taxa de entrega calculados no servidor: pedido alterado no navegador não passa.',
  'Relatórios de vendas comparados ao período anterior e reativação de clientes com mensagem pronta no WhatsApp, sem custo de integração.',
  '14 segmentos (de hamburgueria a padaria, adega e gás) com cores, logo e cardápio de exemplo com fotos já na criação da loja, e busca de fotos gratuitas pelo nome do produto.',
  'Indique e ganhe: cada lojista tem link e QR para indicar outras lojas e ganha 1 mês grátis por indicada que pagar — não encontramos programa parecido para restaurantes nos concorrentes comparados.',
]

export const SUGGESTIONS: Suggestion[] = [
  { priority: 1, title: 'Pix com confirmação automática', detail: 'QR Pix com o valor do pedido e baixa automática. A plataforma já usa o Asaas nas mensalidades; para o pedido, cada loja precisaria da própria conta (subconta Asaas, Mercado Pago ou Efí). Todos os concorrentes comparados já oferecem.' },
  { priority: 1, title: 'Cupons de desconto', detail: 'Valor ou percentual, frete grátis, primeira compra, validade e limite de uso.' },
  { priority: 1, title: 'Pizza meio a meio e combos', detail: 'Necessário para pizzarias (segmento já existe no cadastro).', doneAt: '2026-12-01' },
  { priority: 1, title: 'Pausar item esgotado e horário por produto', detail: 'Já dá para marcar o item indisponível com um toque e escolher os dias da semana do produto (prato do dia); falta vender só em certos horários (ex.: almoço).' },
  { priority: 1, title: 'Marmitaria: monte sua marmita e prato do dia', detail: 'Grupos de escolha com mínimo e máximo (tamanho, carne, guarnições quentes e frias) montados numa tela antes do carrinho, e produtos só em certos dias da semana.', doneAt: '2026-12-10' },
  { priority: 2, title: 'Programa de fidelidade', detail: '"A cada 10 pedidos, 1 grátis" ou cashback para o próximo pedido.' },
  { priority: 2, title: 'Avaliação depois da entrega', detail: 'Nota de 1 a 5 com comentário, visível no painel.' },
  { priority: 2, title: 'Reativação de clientes', detail: 'Clientes sem pedir há 30/60/90 dias, com mensagem pronta no WhatsApp (wa.me).', doneAt: '2026-11-26' },
  { priority: 3, title: 'Pedido agendado', detail: '"Entregar às 19h" e agendar com a loja fechada. Feito em parte: produtos sob encomenda já pedem data e horário; falta agendar pedido comum e aceitar com a loja fechada.' },
  { priority: 3, title: 'Entregadores', detail: 'Cadastro, atribuição, rota no Maps e fechamento do dia por entregador.' },
  { priority: 3, title: 'Relatórios de vendas', detail: 'Comparação com o período anterior, canais, horários de pico, dias da semana, produtos e CSV.', doneAt: '2026-11-26' },
  { priority: 3, title: 'Tela da cozinha (KDS)', detail: 'Pedidos em colunas na TV da cozinha, com tempo de preparo.' },
  { priority: 4, title: 'Cobrança automática das mensalidades', detail: 'Assinatura no Asaas ao fim do teste: fatura com Pix, boleto ou cartão, baixa e desbloqueio automáticos pelo webhook (registro manual continua).', doneAt: '2026-11-30' },
  { priority: 4, title: 'Domínio próprio da loja', detail: 'pedidos.minhaloja.com.br como item de plano mais caro.' },
  { priority: 4, title: 'Rever o limite do Essencial', detail: 'A Anota AI cobra R$ 99,99 até 150 pedidos/mês (anual sem limite) e o Goomer e o MenuDino têm plano grátis até 30 pedidos; o Essencial (R$ 100) para em 80. Avaliar subir o limite ou um plano grátis de entrada.' },
  { priority: 4, title: 'Planos em níveis', detail: 'Teste grátis (15 dias ou 30 pedidos) e planos por volume: Essencial, Crescimento e Pro Ilimitado, todos com todos os recursos.', doneAt: '2026-11-30' },
  { priority: 4, title: 'Um teste grátis por lojista', detail: 'Documento, WhatsApp ou e-mail que já usou o teste cria a loja direto no plano pago (o cadastro avisa antes); mesmo endereço ou IP só sinaliza no painel Dev.', doneAt: '2026-11-30' },
  { priority: 4, title: 'Confirmar o WhatsApp por código no cadastro', detail: 'Fecha a última brecha do teste grátis (chip e e-mail novos no teste rápido); depende de integração paga de SMS/WhatsApp.' },
  { priority: 4, title: 'Integração com iFood', detail: 'Grande e exige homologação; evita que o lojista use dois sistemas.' },
]

export const PRIORITY_LABEL: Record<Suggestion['priority'], string> = {
  1: 'Mais impacto na venda do lojista',
  2: 'Fidelização',
  3: 'Operação',
  4: 'Plataforma (dono do WaDelivery)',
}

export const NOT_NOW: string[] = [
  'Nota fiscal (NFC-e): certificado digital, regras por estado e responsabilidade fiscal — melhor integrar um sistema que já emite.',
  'Robô de WhatsApp com IA: API oficial paga por conversa e é o produto principal de concorrentes; o link wa.me com mensagem pronta resolve a maior parte.',
]

/** Histórico das mudanças no comparativo (mais recente primeiro). */
export const CHANGELOG: { date: string; text: string }[] = [
  { date: '2026-12-10', text: 'Marmitaria: grupos de escolha no produto (tamanho, carne, guarnições quentes e frias, com mínimo e máximo), tela "Monte sua marmita" no cardápio e prato do dia por dia da semana. Novas linhas no comparativo para os dois recursos.' },
  { date: '2026-12-09', text: 'Comparativo revisto nas páginas oficiais dos concorrentes: a Anota AI baixou para R$ 99,99/mês até 150 pedidos (R$ 199,99 até 250; R$ 299,99 acima); o Goomer publica Básico R$ 99,90, Automatizar R$ 184,90 e Integrar R$ 299,90, com tela da cozinha e fidelidade no Automatizar; o Cardápio Web vai de ~R$ 170 a ~R$ 625/mês, com nota fiscal, KDS e avaliações; o MenuDino tem plano grátis até 30 pedidos e assinatura de R$ 179,90/mês no anual. Novas linhas: plano grátis permanente e fotos de bancos gratuitos; nova sugestão para rever o limite do Essencial.' },
  { date: '2026-12-09', text: 'Cardápio com tema claro/escuro (também na Fabin), que segue o aparelho até o cliente escolher; lojas sem ícone próprio usam o emoji do segmento no atalho e na aba do navegador.' },
  { date: '2026-12-09', text: 'Fotos dos produtos: a busca pelo nome passa a trazer também o Pixabay, junto com o Unsplash. Chave Pix com máscara pelo tipo (CPF, CNPJ, telefone, e-mail ou aleatória).' },
  { date: '2026-12-09', text: 'Site novo do WaDelivery: marca oficial, vídeo de demonstração (som no primeiro toque e tela cheia), botão do WhatsApp, voltar ao topo e prévia com a marca ao compartilhar o link nas redes e no WhatsApp.' },
  { date: '2026-12-09', text: 'A equipe do WaDelivery pode criar a loja completa pelo painel (cardápio de exemplo, logo, garçom e dono com senha temporária), para implantação assistida.' },
  { date: '2026-12-08', text: 'Indique e ganhe: cada lojista tem link, QR e mensagem pronta para indicar outras lojas e ganha 1 mês grátis por indicada que pagar a primeira mensalidade.' },
  { date: '2026-12-08', text: 'Cardápio: logo da loja em destaque ao tocar ou passar o mouse, ampliado no visualizador, e horário de funcionamento sem "fechados" com a loja aberta.' },
  { date: '2026-12-07', text: 'Prospecção de lojas no painel da plataforma (busca no mapa sem custo, quadro de etapas, histórico e mensagens com abordagem medida), uso interno da equipe.' },
  { date: '2026-12-04', text: 'Pizzarias: meio a meio já vem ligado nas categorias de pizza. Acesso de suporte: a equipe entra no painel da loja sem pedir a senha ao lojista.' },
  { date: '2026-12-02', text: 'Toda loja nova já vem com um garçom pronto para usar (login e PIN na aba Equipe, com aviso para trocar a senha).' },
  { date: '2026-12-09', text: 'Novos segmentos de loja: japonês, pastelaria, esfiharia, adega e padaria, cada um com cores, cardápio de exemplo e dados para buscadores (padaria como Bakery; adega como loja, com aviso de venda para maiores de 18 anos nos exemplos). A busca de lojas da prospecção também passou a encontrar e classificar esses segmentos.' },
  { date: '2026-12-01', text: 'Comparativo revisado com preços e planos públicos dos concorrentes pesquisados em 01/12/2026: iFood passou a mostrar comissão, taxa do pagamento e mensalidade, o Goomer o plano grátis e a Anota AI as faixas de preço. O item "Saipos / Consumer" foi desfeito (são produtos diferentes): Consumer/MenuDino entra comparado à parte e o Saipos sai por ser um sistema de gestão (PDV/fiscal), com foco diferente do canal de pedidos. Entraram o Cardápio Web, a linha "sem comissão por pedido", acompanhamento do pedido, domínio/app próprio e tela da cozinha (KDS); a ordem recomendada agora mostra só as sugestões pendentes.' },
  { date: '2026-12-01', text: 'Produtos sob encomenda (bolos, tortas, kits): o produto tem prazo de preparo em dias ou horas, o cliente escolhe dia e horário para receber dentro do funcionamento da loja, com horário de corte e antecedência máxima definidos pela loja; o painel mostra a data no pedido e no cupom, tem o filtro "Encomendas" e não marca a encomenda como atrasada antes do dia.' },
  { date: '2026-12-01', text: 'Aba Marketing no painel da plataforma: de onde vêm os cadastros (campanhas com UTM, "Como conheceu?" e site de origem), conversão do teste em pagante, receita por plano, segmentos, cidades, coortes e o funil da landing até a loja criada, sem cookies nem ferramentas externas.' },
  { date: '2026-12-01', text: 'Pizza meio a meio nas pizzarias (dois sabores da categoria, cobra o mais caro; o servidor confere e monta o nome para a cozinha) e categoria Combos em todas as lojas: combo com itens fixos e preço promocional, exibido no cardápio como "de R$ X por R$ Y" com os itens incluídos.' },
  { date: '2026-12-01', text: 'Mensagem de boas-vindas para o WhatsApp Business, personalizada com o nome da loja, o segmento e o link do cardápio digital.' },
  { date: '2026-12-01', text: 'CPF/CNPJ da fatura com máscara automática e suporte ao CNPJ alfanumérico (formato novo da Receita).' },
  { date: '2026-12-01', text: 'A Fabin passa a ter o painel novo (aba Assinatura, cobrança pelo Asaas quando ligada) e pode personalizar o visual do cardápio, com volta ao visual original.' },
  { date: '2026-12-01', text: 'Pagamento registrado pela equipe quita a fatura em aberto no Asaas (e o estorno a reabre), evitando cobrança em dobro; no sandbox, "Simular pagamento" testa a baixa automática sem dinheiro real.' },
  { date: '2026-12-01', text: 'Painel do lojista ganha a aba Assinatura e pagamentos: plano, situação da mensalidade com "Pagar agora", forma de pagamento, faturas com comprovante e histórico de pagamentos.' },
  { date: '2026-11-30', text: 'Cobrança automática das mensalidades pelo Asaas (desligada até configurar a chave): ao fim do teste a loja recebe a fatura com Pix, boleto ou cartão; o pagamento entra sozinho, desbloqueia a loja e aparece no painel; o lojista paga pelo botão "Pagar agora".' },
  { date: '2026-11-30', text: 'Um Teste Grátis por lojista: documento, WhatsApp ou e-mail que já usou o teste cria a loja direto no plano pago (o cadastro avisa antes); mesmo endereço ou IP só sinaliza à plataforma. O registro é só por hash e continua valendo depois da exclusão da loja.' },
  { date: '2026-11-30', text: 'Planos na landing (seção Planos) e no cadastro: Teste Grátis de 15 dias ou 30 pedidos (o que vier primeiro), Essencial R$ 100, Crescimento R$ 150 e Pro Ilimitado R$ 230.' },
  { date: '2026-11-30', text: 'Loja nova nasce no Teste Grátis e, ao fim dele, passa para o Essencial com a mensalidade pendente (ou para o plano escolhido); o lojista acompanha prazo e pedidos do teste e o uso do mês nos planos pagos (aviso a partir de 80%, sem recusar pedidos) e pede outro plano no painel; a plataforma aplica o plano e vê pedidos de upgrade e lojas acima do limite.' },
  { date: '2026-11-30', text: 'Tipo de pão só na Fabin e em lojas de Hamburgueria ou Lanchonete (cardápio e painel); açougues, marmitarias e demais segmentos não perguntam o pão.' },
  { date: '2026-11-30', text: 'Segmento Açaí passa a usar o identificador acai (o antigo assai continua aceito e é convertido; histórico antigo exibido como Açaí).' },
  { date: '2026-11-30', text: 'Novos segmentos de loja: salgaderia, confeitaria, açougue e gás e água, cada um com cores, cardápio de exemplo com fotos e dados para buscadores adequados (confeitaria como Bakery; açougue e gás como loja).' },
  { date: '2026-11-30', text: 'Dashboard do lojista animado: cards em cascata, números contando, gráficos crescendo e barra da meta enchendo (só ao entrar ou trocar o período, respeitando reduzir movimento).' },
  { date: '2026-11-30', text: 'Boas-vindas no primeiro acesso do lojista (começar pelo primeiro passo ou fazer o tour) e tour guiado do painel, que pode ser refeito pelo menu da conta.' },
  { date: '2026-11-30', text: 'Progresso do onboarding salvo no servidor (vale em qualquer aparelho) e painel Configuração das lojas no Dev, mostrando em que etapa cada lojista está parado.' },
  { date: '2026-11-30', text: 'Onboarding: fase Primeiro pedido (ativar alertas e testar som, pedido de teste, divulgar com link, QR Code e WhatsApp) e tela de Pedidos vazia que ensina o próximo passo.' },
  { date: '2026-11-30', text: 'Onboarding do lojista em fases (Pronto para vender, Cardápio, Sua cara), com Resolver levando direto ao campo, cartão só no Dashboard e progresso no menu (Configurar loja), que abre o checklist de qualquer aba.' },
  { date: '2026-11-30', text: 'Pedidos do lojista: a lista não é mais redesenhada inteira a cada atualização (foco, rolagem e menus se mantêm) e o card destaca o próximo passo, com Prévia, Alterar itens e Cancelar no menu ⋯.' },
  { date: '2026-11-30', text: 'Painel do lojista: busca de pedidos por número, cliente, telefone ou item; Loja com Salvar fixo e aviso de alterações não salvas; produtos agrupados por categoria com filtro por situação; reordenar por toque e teclado; menu de ações na Equipe; login como formulário.' },
  { date: '2026-11-30', text: 'Painel do lojista: menu em grupos com Mesas, aba no endereço, ícones SVG, foco visível e avisos de erro destacados; ligar/desligar produto não apaga mais a descrição nem os ingredientes principais.' },
  { date: '2026-11-29', text: 'Novo layout do dashboard do lojista: KPIs com ícone, variação e mini gráfico, período em botões, card Agora com os últimos pedidos, meta diária de faturamento (neste navegador) e dicas de pico e melhor dia.' },
  { date: '2026-11-26', text: 'Dashboard do lojista unificado com o relatório de vendas (um só painel e uma só exportação).' },
  { date: '2026-11-26', text: 'Relatórios de vendas e reativação de clientes entregues no dashboard do lojista.' },
  { date: '2026-11-26', text: 'Comparativo criado.' },
]
