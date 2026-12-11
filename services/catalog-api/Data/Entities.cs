namespace Catalog.Api.Data;

public class CategoryEntity
{
    public string Id { get; set; } = string.Empty;
    public int StoreId { get; set; } = 1;
    public string Title { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    /// <summary>Quando false, a categoria não aparece no cardápio público.</summary>
    public bool ShowInMenu { get; set; } = true;
    /// <summary>Pizzaria: os produtos desta categoria podem ser pedidos meio a meio (2 sabores, cobra o mais caro).</summary>
    public bool HalfHalf { get; set; }
    public List<ProductEntity> Products { get; set; } = [];
}

public class ProductEntity
{
    public string Id { get; set; } = string.Empty;
    /// <summary>Tenant/loja dona deste produto. Multi-tenancy row-level.</summary>
    public int StoreId { get; set; } = 1;
    public string CategoryId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    /// <summary>Preço da porção média (categoria Porções).</summary>
    public decimal? PriceMedia { get; set; }
    /// <summary>Preço da porção inteira (categoria Porções).</summary>
    public decimal? PriceInteira { get; set; }
    public bool Available { get; set; } = true;
    /// <summary>Quando false, o produto fica só no admin e não aparece no cardápio público.</summary>
    public bool ShowInMenu { get; set; } = true;
    public string? ImageUrl { get; set; }
    /// <summary>Texto livre opcional (legado / observação).</summary>
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    /// <summary>JSON com os grupos de modificadores do produto (adicionais cobrados etc.).</summary>
    public string? ModifierGroupsJson { get; set; }
    /// <summary>Selo de destaque no card (ver CatalogInputValidation.ProductBadges); null = sem selo.</summary>
    public string? Badge { get; set; }
    /// <summary>Combo: JSON com os itens incluídos (ComboItemDto). O preço do combo é o Price do produto.</summary>
    public string? ComboItemsJson { get; set; }
    /// <summary>Sob encomenda: prazo mínimo de preparo (null = pronta entrega). Unidade em LeadTimeUnit.</summary>
    public int? LeadTimeValue { get; set; }
    /// <summary>"days" (conta com o horário de corte da loja) ou "hours".</summary>
    public string? LeadTimeUnit { get; set; }
    /// <summary>Prato do dia: dias da semana "0,3,6" (0 = domingo); null = todos os dias. Ver ProductDays.</summary>
    public string? AvailableDays { get; set; }
    public CategoryEntity? Category { get; set; }
    public List<ProductIngredientEntity> ProductIngredients { get; set; } = [];
}

public class IngredientEntity
{
    public string Id { get; set; } = string.Empty;
    /// <summary>Tenant/loja dona deste ingrediente. Multi-tenancy row-level.</summary>
    public int StoreId { get; set; } = 1;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    /// <summary>Categoria opcional para organizar o acervo de ingredientes no painel.</summary>
    public string? CategoryId { get; set; }
    public bool Available { get; set; } = true;
    public List<ProductIngredientEntity> ProductIngredients { get; set; } = [];
}

public class ProductIngredientEntity
{
    public string ProductId { get; set; } = string.Empty;
    public string IngredientId { get; set; } = string.Empty;
    /// <summary>Ordem do ingrediente neste produto.</summary>
    public int SortOrder { get; set; }
    /// <summary>Ingrediente principal deste produto — o cliente não pode remover ao personalizar.</summary>
    public bool IsPrincipal { get; set; }
    public ProductEntity? Product { get; set; }
    public IngredientEntity? Ingredient { get; set; }
}

public class AdminUserEntity
{
    public int Id { get; set; }
    /// <summary>Tenant/loja vinculada ao usuário. Null = Dev global (acesso todas as lojas).</summary>
    public int? StoreId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = "Admin";
    /// <summary>Nome de exibição opcional definido pelo próprio usuário no painel admin.</summary>
    public string? DisplayName { get; set; }
    /// <summary>Hash do PIN de 4 dígitos (camada adicional sobre o JWT) para autorizar ações dine-in sensíveis.</summary>
    public string? PinHash { get; set; }
    /// <summary>
    /// Senha definida por outra pessoa (temporária do cadastro ou redefinida pela plataforma/
    /// administrador): o painel exige trocar antes de continuar.
    /// </summary>
    public bool MustChangePassword { get; set; }
    /// <summary>E-mail (o usuário) confirmado pelo link enviado no cadastro.</summary>
    public DateTime? EmailConfirmedAt { get; set; }
}

/// <summary>
/// Link de confirmação de e-mail do cadastro ("Confirmar e criar senha"). Só o hash SHA-256 do
/// token é guardado; nome e slug da loja ficam copiados aqui porque a tabela stores tem RLS e a
/// confirmação é feita sem login.
/// </summary>
public class EmailConfirmationTokenEntity
{
    public long Id { get; set; }
    public int AdminUserId { get; set; }
    public int? StoreId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string StoreName { get; set; } = string.Empty;
    public string StoreSlug { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// Sessão de PIN validado (camada adicional ao JWT). Cria um "desbloqueio" curto
/// que autoriza o mesmo usuário autenticado a executar ações dine-in sensíveis
/// (financeiras/finalização) sem redigitar o PIN a cada ação. Em modo Json o
/// armazenamento é em memória (IPinSessionStore); em PostgreSQL é a tabela pin_sessions.
/// </summary>
/// <summary>Histórico de ações da plataforma sobre as lojas (quem fez o quê e quando).</summary>
/// <summary>Configuração da plataforma editável pelo painel Dev (chave/valor; tabela platform_settings).</summary>
/// <summary>Progresso do checklist "Complete sua loja" (tabela aditiva store_onboarding, sem RLS).</summary>
/// <summary>Impressão (hash) de quem já usou o Teste Grátis; sobrevive à exclusão da loja (sem FK).</summary>
public class TrialFingerprintEntity
{
    public long Id { get; set; }
    /// <summary>document | phone | email | address.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
    public Guid PlatformStoreId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Evento de webhook do intermediador já recebido (idempotência: o Asaas entrega "ao menos uma vez").</summary>
public class PaymentEventEntity
{
    public long Id { get; set; }
    public string Provider { get; set; } = "asaas";
    public string EventId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string? PaymentId { get; set; }
    public Guid? PlatformStoreId { get; set; }
    /// <summary>Resultado: paid | duplicate | reversed | invoice | ignored | unknown-store | error.</summary>
    public string? Outcome { get; set; }
    public string? Error { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}

public class StoreOnboardingEntity
{
    public int StoreId { get; set; }
    /// <summary>Ids separados por vírgula das etapas confirmadas à mão.</summary>
    public string ConfirmedSteps { get; set; } = string.Empty;
    /// <summary>Ids separados por vírgula das etapas concluídas no último envio do painel.</summary>
    public string DoneSteps { get; set; } = string.Empty;
    public int TotalSteps { get; set; }
    public int DoneCount { get; set; }
    public string? FirstPendingStep { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class PlatformSettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Possível cliente da plataforma (prospecção no painel Dev). Tabela aditiva <c>prospects</c>,
/// sem RLS e sem FK: não é dado de loja. PlaceId identifica o lugar no Google Places.
/// </summary>
public class ProspectEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? PlaceId { get; set; }
    /// <summary>google | manual</summary>
    public string Source { get; set; } = "manual";
    public string Name { get; set; } = string.Empty;
    public string? Segment { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    /// <summary>Só dígitos com DDI (ex.: 5519999998888); null quando o telefone não é celular.</summary>
    public string? WhatsApp { get; set; }
    public string? Instagram { get; set; }
    public string? Website { get; set; }
    public string? MapsUrl { get; set; }
    public double? Rating { get; set; }
    public int? RatingCount { get; set; }
    public int Score { get; set; }
    /// <summary>novo | contatado | respondeu | agendado | teste | ativo | outro_sistema | perdido | nao_contatar</summary>
    public string Status { get; set; } = "novo";
    /// <summary>Quando entrou na situação atual (para "parado há N dias"). Coluna aditiva; antigos recebem a data no boot.</summary>
    public DateTime? StatusChangedAt { get; set; }
    public int Touches { get; set; }
    public DateTime? LastContactAt { get; set; }
    /// <summary>Canal do último contato (whatsapp | instagram | ligacao | presencial | email). Coluna aditiva.</summary>
    public string? LastChannel { get; set; }
    /// <summary>Onde o lead foi encontrado (ProspectRules.FoundViaOptions). Coluna aditiva.</summary>
    public string? FoundVia { get; set; }
    public DateTime? NextActionAt { get; set; }
    public string? LostReason { get; set; }
    /// <summary>Já usa cardápio digital? "sim" | "nao" | null (não sei).</summary>
    public string? DigitalMenu { get; set; }
    /// <summary>Qual (chave da lista do painel, ex. "anota", ou texto livre em "Outro").</summary>
    public string? DigitalMenuName { get; set; }
    /// <summary>Horário de funcionamento (subconjunto do opening_hours do OSM, OpeningHours.Normalize). Coluna aditiva.</summary>
    public string? OpeningHours { get; set; }
    /// <summary>Posição do lead (para ordenar por distância). Colunas aditivas.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>De onde veio a posição: mapa (OSM) | endereco | cidade (aproximada) | falhou. Coluna aditiva.</summary>
    public string? GeoSource { get; set; }
    /// <summary>Última edição do lugar no OpenStreetMap (cadastro antigo pode estar desatualizado). Coluna aditiva.</summary>
    public DateTime? OsmEditedAt { get; set; }
    public string? Notes { get; set; }
    public Guid? PlatformStoreId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PlaceFetchedAt { get; set; }
}

/// <summary>
/// Histórico do lead (tabela aditiva <c>prospect_history</c>, sem RLS e sem FK): contatos enviados
/// (com a mensagem), contatos anteriores informados à mão, mudanças de situação e anotações.
/// Apagado junto com o lead.
/// </summary>
public class ProspectHistoryEntity
{
    public long Id { get; set; }
    public Guid ProspectId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    /// <summary>criado | contato | anterior | situacao | nota</summary>
    public string Kind { get; set; } = "nota";
    public string? Channel { get; set; }
    /// <summary>Número do toque (contato) ou total informado (anterior).</summary>
    public int? Step { get; set; }
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    /// <summary>Texto enviado (contato), até 2000 caracteres.</summary>
    public string? Message { get; set; }
    /// <summary>Abordagem da mensagem (tempo | economia; ProspectRules.MessageAngles). Coluna aditiva.</summary>
    public string? Angle { get; set; }
    public string? Note { get; set; }
}

public class PlatformAuditEntity
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    /// <summary>Usuário que executou (ex.: "dev") ou "sistema" para rotinas automáticas.</summary>
    public string Actor { get; set; } = "sistema";
    /// <summary>Código da ação (ex.: payment.register, store.block, segment.change).</summary>
    public string Action { get; set; } = string.Empty;
    public Guid? PlatformStoreId { get; set; }
    public int? StoreId { get; set; }
    /// <summary>Detalhes em JSON (valores, resumo aplicado).</summary>
    public string? Details { get; set; }
}

public class PinSessionEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Usuário de staff (admin_users.Id) que validou o PIN.</summary>
    public int AdminUserId { get; set; }
    /// <summary>Tenant/loja da sessão.</summary>
    public int StoreId { get; set; } = 1;
    /// <summary>Token opaco retornado ao cliente — nunca expõe dados do usuário.</summary>
    public string SessionId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

/// <summary>Lojas clientes da plataforma (painel Dev) — não é a config operacional da loja.</summary>
public class PlatformStoreEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? FrontUrl { get; set; }
    public string? FrontNotes { get; set; }
    public string? BackUrl { get; set; }
    public string? BackNotes { get; set; }
    public string? DatabaseInfo { get; set; }
    public string? DatabaseUrl { get; set; }
    public string? AdminUrl { get; set; }
    public string? LocalFrontUrl { get; set; }
    public string? LocalBackUrl { get; set; }
    public string? LocalAdminUrl { get; set; }
    public string? LocalDatabaseUrl { get; set; }
    public decimal MonthlyFee { get; set; }
    public bool Courtesy { get; set; }
    public DateTime? CourtesyUntil { get; set; }
    public string PaymentStatus { get; set; } = "pending"; // pending | paid | overdue | courtesy
    public DateTime? LastPaymentAt { get; set; }
    public DateTime? NextDueAt { get; set; }
    public string? PaymentNotes { get; set; }
    public string PaymentsJson { get; set; } = "[]";
    /// <summary>Ciclo da cobrança em meses: 1 (mensal), 3, 6 ou 12.</summary>
    public int BillingCycleMonths { get; set; } = 1;
    /// <summary>Dia fixo do vencimento (1–28). Nulo = segue a data do último vencimento.</summary>
    public int? DueDay { get; set; }
    /// <summary>Desconto (%) sobre a mensalidade × meses do ciclo.</summary>
    public decimal DiscountPercent { get; set; }
    /// <summary>Reajuste agendado: nova mensalidade que passa a valer em PendingFeeFrom.</summary>
    public decimal? PendingMonthlyFee { get; set; }
    public DateTime? PendingFeeFrom { get; set; }
    /// <summary>Último lembrete de cobrança enviado (fila de lembretes do dia).</summary>
    public DateTime? LastReminderAt { get; set; }
    /// <summary>Plano pago pedido pelo lojista (cadastro pela landing ou painel); a plataforma ativa e limpa.</summary>
    public string? RequestedPlan { get; set; }
    public DateTime? RequestedPlanAt { get; set; }
    /// <summary>Cadastro sem Teste Grátis porque documento/telefone/e-mail já usou o teste (document|phone|email).</summary>
    public string? TrialDeniedReason { get; set; }
    /// <summary>Loja da plataforma que já tinha usado o teste (pode ter sido excluída).</summary>
    public Guid? TrialDeniedFrom { get; set; }
    /// <summary>Sinal fraco de repetição (mesmo endereço ou IP de outro cadastro recente): só para o Dev conferir.</summary>
    public bool RepeatSuspect { get; set; }
    // Cobrança automática (Platform/Payments, Asaas). Tudo nulo = só registro manual.
    public string? GatewayCustomerId { get; set; }
    public string? GatewaySubscriptionId { get; set; }
    /// <summary>requested | pending_document | active | failed | canceled | disabled (AutoBillingRules).</summary>
    public string? AutoBillingStatus { get; set; }
    public string? AutoBillingError { get; set; }
    /// <summary>Valor e ciclo (meses) enviados ao Asaas: diferença do atual = atualizar a assinatura.</summary>
    public decimal? AutoBillingValue { get; set; }
    public int? AutoBillingCycle { get; set; }
    /// <summary>Última conciliação com o Asaas (cobre webhook perdido).</summary>
    public DateTime? AutoBillingCheckedAt { get; set; }
    // Origem do cadastro (marketing, SignupAttribution): campanha UTM, site de origem e "Como conheceu?".
    public string? SignupUtmSource { get; set; }
    public string? SignupUtmMedium { get; set; }
    public string? SignupUtmCampaign { get; set; }
    public string? SignupReferrer { get; set; }
    public string? SignupHowFound { get; set; }
    // "Indique e ganhe" (Services/Referrals.cs). Tudo nulo = loja sem indicação.
    /// <summary>Loja da plataforma que indicou esta (link /?indicacao={slug}).</summary>
    public Guid? ReferredByStoreId { get; set; }
    /// <summary>Mesmo documento/WhatsApp/e-mail de quem indicou: só para o Dev conferir.</summary>
    public bool? ReferralSuspect { get; set; }
    /// <summary>"Cliente desde" informado pelo Dev (ex.: loja que já era cliente antes da plataforma). Nulo = data do cadastro.</summary>
    public DateOnly? ClientSince { get; set; }
    /// <summary>Crédito (1 mês grátis) já aplicado em quem indicou, e o lançamento usado.</summary>
    public DateTime? ReferralRewardedAt { get; set; }
    public string? ReferralRewardPaymentId { get; set; }
    public string? NextInvoiceUrl { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>Bloqueada automaticamente por mensalidade em atraso (desbloqueia ao pagar).</summary>
    public bool BillingBlocked { get; set; }
    /// <summary>Desbloqueio manual de loja em atraso: o bloqueio automático aguarda até esta data.</summary>
    public DateTime? BillingBlockSuspendedUntil { get; set; }
    /// <summary>SHA-256 (com sal) do IP de quem criou a loja: limite de cadastros por conexão.</summary>
    public string? SignupIpHash { get; set; }
    /// <summary>Loja de teste desativada por abandono (dono nunca acessou o painel).</summary>
    public DateTime? AbandonedAt { get; set; }
    /// <summary>Arquivos enviados da loja abandonada já foram apagados.</summary>
    public DateTime? FilesPurgedAt { get; set; }
    /// <summary>Loja excluída pelo painel da plataforma (exclusão lógica). Os arquivos enviados
    /// são apagados pela limpeza após Signup:PurgeFilesAfterDays; reativar limpa a marca.</summary>
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Tenant/loja vinculada (stores.Id). Nulo em instalação JSON de tenant único.</summary>
    public int? StoreId { get; set; }
    public string? Cnpj { get; set; }
    public string? RazaoSocial { get; set; }
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? AddressNumber { get; set; }
    public string? Cep { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? LogoUrl { get; set; }
    /// <summary>Status operacional: active | setup | inactive (fonte de verdade do badge).</summary>
    public string Status { get; set; } = "active";
    /// <summary>Plano: basic | premium | trial.</summary>
    public string? Plan { get; set; }
    /// <summary>Segmento de mercado: Açougue, Gás, Hamburgueria, Lanchonete, Pizzaria ou personalizado.</summary>
    public string? Segment { get; set; }
    public string? Domain { get; set; }
    public string? ApiKey { get; set; }
    public string? WebhookUrl { get; set; }
    /// <summary>Credenciais admin da API remota (usadas por Comparar/Sincronizar).</summary>
    public string? BackUsername { get; set; }
    public string? BackPassword { get; set; }
    public string GalleryJson { get; set; } = "[]";
    public DateTime? LastAccessAt { get; set; }
    /// <summary>Snapshot de estatísticas da loja (acessos ao cardápio + pedidos), serializado em camelCase.</summary>
    public string? StatsJson { get; set; }
}
