using Catalog.Api.Platform.Payments;
using Catalog.Api.Platform;
using Catalog.Api.Platform.Endpoints;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Catalog.Api;
using Catalog.Api.Data;
using Microsoft.AspNetCore.HttpOverrides;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("service", "catalog-api")
    .WriteTo.Console()
    .CreateLogger();

builder.Host.UseSerilog();

var persistence = builder.Configuration["Persistence"] ?? "Json";
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? [
        "http://localhost:8080",
        "http://localhost:5500",
        "http://127.0.0.1:8080",
        "http://localhost:8081",
        "http://127.0.0.1:8081"
    ];

builder.Services.AddMemoryCache(options => options.TrackStatistics = true);
builder.Services.AddSingleton<Catalog.Api.Repositories.CatalogCacheInvalidator>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Catalog.Api.MultiTenancy.TenantContext>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<TrafficStatsService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TrafficStatsService>());
builder.Services.AddHttpClient("geo", client =>
{
    // Nominatim exige UA identificável; Open-Meteo/ViaCEP/AwesomeAPI também aceitam.
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "FabinLanchesDelivery/1.0 (+https://delivery-fabin.vercel.app; contato via painel admin)");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.Timeout = TimeSpan.FromSeconds(12);
});
builder.Services.AddSingleton<GeoService>();

// Cliente para a API remota (ferramentas de loja: comparar/sync/backup entre ambientes).
builder.Services.AddHttpClient("remote", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "FabinLanchesDelivery-Tools/1.0 (ferramentas de loja do painel Dev)");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.Timeout = TimeSpan.FromSeconds(30);
});

var usePostgres = string.Equals(persistence, "PostgreSQL", StringComparison.OrdinalIgnoreCase)
    || string.Equals(persistence, "Postgres", StringComparison.OrdinalIgnoreCase);

string? dbConn = null;
if (usePostgres)
{
    var conn = builder.Configuration.GetConnectionString("Postgres")
        ?? builder.Configuration.GetConnectionString("Default")
        ?? "Host=localhost;Port=5432;Database=delivery_catalog;Username=delivery;Password=delivery";
    dbConn = conn;
    builder.Services.AddScoped<StoreProvisioningService>();
    builder.Services.AddScoped<Catalog.Api.Data.TenantRlsInterceptor>();
    builder.Services.AddDbContext<CatalogDbContext>((sp, opt) =>
        opt.UseNpgsql(conn)
           .AddInterceptors(sp.GetRequiredService<Catalog.Api.Data.TenantRlsInterceptor>()));
    builder.Services.AddScoped<ICatalogRepository, EfCatalogRepository>();
    builder.Services.AddScoped<IPlatformStoreRepository, EfPlatformStoreRepository>();
    builder.Services.AddScoped<IAdminUserRepository, EfAdminUserRepository>();
    builder.Services.AddScoped<IPinSessionStore, EfPinSessionStore>();
    // Confirmação do e-mail do cadastro (link "Confirmar e criar senha").
    builder.Services.AddScoped<Catalog.Api.Services.EmailConfirmationService>();
    // Cobrança de mensalidades: fim do teste grátis, vencimento e bloqueio automático.
    builder.Services.AddHostedService<Catalog.Api.Services.BillingWorker>();
    builder.Services.AddSingleton<Catalog.Api.Services.StoreCleanupService>();

    // Barramento de invalidação de cache (LISTEN/NOTIFY no PostgreSQL) — somente com
    // Persistence=PostgreSQL; o modo Json (usado pelos testes) não registra o serviço.
    builder.Services.AddHostedService(sp => new Catalog.Api.Services.CatalogInvalidationListener(
        dbConn,
        sp.GetRequiredService<Catalog.Api.Repositories.CatalogCacheInvalidator>(),
        sp.GetRequiredService<ILogger<Catalog.Api.Services.CatalogInvalidationListener>>()));
}
else
{
    builder.Services.AddSingleton<ICatalogRepository, JsonCatalogRepository>();
    builder.Services.AddSingleton<IPlatformStoreRepository, JsonPlatformStoreRepository>();
    builder.Services.AddSingleton<IAdminUserRepository, JsonAdminUserRepository>();
    builder.Services.AddSingleton<IPinSessionStore>(sp =>
        new InMemoryPinSessionStore());
}

builder.Services.AddSingleton(new DbExplorerService(dbConn));

builder.Services.AddScoped<SignupGuardService>();
builder.Services.AddScoped<TrialFingerprintService>();
builder.Services.AddHttpClient("captcha", c => c.Timeout = TimeSpan.FromSeconds(10));
// Verificação do domínio do e-mail no cadastro (MX via DNS-over-HTTPS, timeout curto).
builder.Services.AddHttpClient(EmailDomainValidator.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(3));
builder.Services.AddSingleton<EmailDomainValidator>();
// E-mails transacionais pela API do Brevo (Email:Brevo:ApiKey; HTTPS, para onde o SMTP de saída é bloqueado)
// ou por SMTP (desligado por padrão: Email:Enabled).
builder.Services.AddHttpClient(SmtpEmailSender.BrevoHttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
// Aviso ao dono da plataforma quando uma loja se cadastra (Telegram só de envio + e-mail, os dois; Notify:Enabled).
builder.Services.AddHttpClient(NewStoreNotifier.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<INewStoreNotifier, NewStoreNotifier>();
// Busca de fotos para produtos (Pexels/Unsplash; chaves em ImageSearch:*, opcionais).
builder.Services.AddHttpClient(Catalog.Api.Services.StockPhotoService.PexelsClient, c => c.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddHttpClient(Catalog.Api.Services.StockPhotoService.UnsplashClient, c => c.Timeout = TimeSpan.FromSeconds(8));
// Pixabay recebe a chave na URL: sem o log padrão do HttpClient (que registraria o endereço).
// Sem User-Agent (o padrão do .NET) o Pixabay só aceita uma consulta a cada ~10 s (429 "Rate limit exceeded").
builder.Services.AddHttpClient(Catalog.Api.Services.StockPhotoService.PixabayClient, c =>
{
    c.Timeout = TimeSpan.FromSeconds(8);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("WaDelivery/1.0 (+https://wadelivery.com.br)");
}).RemoveAllLoggers();
builder.Services.AddSingleton<Catalog.Api.Services.StockPhotoService>();
builder.Services.AddHttpClient(Catalog.Api.Platform.Prospects.OsmPlacesClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(70));
// Histórico de ações da plataforma (auditoria).
builder.Services.AddSingleton<Catalog.Api.Services.PlatformAuditService>();
// Módulo da plataforma: casos de uso, interfaces do repositório, opções de cobrança e relógio.
builder.Services.AddPlatformModule();
// Cobrança automática das mensalidades (Asaas). Desligada por padrão (Payments:Enabled + chave).
builder.Services.AddPaymentsModule(builder.Configuration);
// Visão consolidada das lojas para o painel da plataforma (pedidos, acessos, produtos).
builder.Services.AddSingleton<Catalog.Api.Services.PlatformOverviewService>();
// Progresso do checklist "Complete sua loja" (tabela store_onboarding; sem banco, desligado).
builder.Services.AddScoped<Catalog.Api.Services.StoreOnboardingService>();
builder.Services.AddScoped<Catalog.Api.Services.MarketingCounters>();
// "Indique e ganhe": vínculo no cadastro, leitura (lojista e Dev) e crédito aplicado pelo Dev.
builder.Services.AddScoped<Catalog.Api.Services.ReferralService>();
// Troca de segmento pela plataforma (cores, logo padrão e produtos de exemplo).
builder.Services.AddSingleton<Catalog.Api.Services.SegmentApplier>();
builder.Services.AddScoped<ICaptchaValidationService, CaptchaValidationService>();

// Resolução de subdomínio → loja (x-tenant-slug). Funciona em Json (slug padrão) e PostgreSQL com cache em memória.
builder.Services.AddScoped<TenantResolverService>(sp => new TenantResolverService(
    dbConn,
    sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<ICatalogRepository>(),
    sp.GetRequiredService<IMemoryCache>(),
    sp.GetRequiredService<ILogger<TenantResolverService>>()));

builder.Services.AddScoped<StoreStatsService>(sp => new StoreStatsService(
    dbConn,
    sp.GetRequiredService<IPlatformStoreReader>(),
    sp.GetRequiredService<TrafficStatsService>(),
    sp.GetRequiredService<ILogger<StoreStatsService>>()));
// Pedidos do teste grátis e do mês (planos por volume), usados pela cobrança da plataforma.
builder.Services.AddScoped<IStoreOrderCounter>(sp => sp.GetRequiredService<StoreStatsService>());
builder.Services.AddScoped<RemoteStoreToolsService>(sp => new RemoteStoreToolsService(
    dbConn,
    sp.GetRequiredService<IPlatformStoreReader>(),
    sp.GetRequiredService<IPlatformStoreActivityRepository>(),
    sp.GetRequiredService<ICatalogRepository>(),
    sp.GetRequiredService<StoreStatsService>(),
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<IWebHostEnvironment>(),
    sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<ILogger<RemoteStoreToolsService>>()));
// Backup das lojas do remoto (botão "Ferramentas" de /admin/lojas): exportação + espelho no local.
builder.Services.AddHttpClient("remote-backup", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("WaDelivery-Backup/1.0 (ferramentas do painel Dev)");
    client.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddScoped<Catalog.Api.Platform.Backup.PlatformBackupService>(sp => new Catalog.Api.Platform.Backup.PlatformBackupService(
    dbConn,
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<IWebHostEnvironment>(),
    sp.GetRequiredService<Catalog.Api.Repositories.CatalogCacheInvalidator>(),
    sp.GetRequiredService<Catalog.Api.Services.PlatformOverviewService>(),
    sp.GetRequiredService<IPlatformAuditLog>(),
    sp.GetRequiredService<RemoteStoreToolsService>(),
    sp.GetRequiredService<ILogger<Catalog.Api.Platform.Backup.PlatformBackupService>>()));

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    throw new InvalidOperationException(
        "Jwt:Key não configurada. Defina a variável de ambiente Jwt__Key ou a configuração segura equivalente.");
}

var allowInsecure = builder.Configuration.GetValue("Security:AllowInsecureDefaults", false);
if (builder.Environment.IsProduction()
    && !allowInsecure
    && jwtKey.Contains("ChangeMe", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException(
        "Jwt:Key inseguro em Production. Defina uma chave forte ou Security:AllowInsecureDefaults=true apenas em demos.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "delivery-catalog",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "delivery-clients",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            RoleClaimType = ClaimTypes.Role
        };
    });
builder.Services.AddAuthorization(options =>
{
    // Operação da loja (cardápio, config, dashboard de vendas)
    options.AddPolicy("StoreAdmin", p => p.RequireRole(StaffRoles.Admin, StaffRoles.AdminLoja));
    // Plataforma SaaS (lista de lojas clientes)
    options.AddPolicy("PlatformDev", p => p.RequireRole(StaffRoles.Dev));
    // Compat: endpoints antigos DevOnly = Admin da loja
    options.AddPolicy("DevOnly", p => p.RequireRole(StaffRoles.Admin, StaffRoles.AdminLoja));
    options.AddPolicy("OrdersStaff", p => p.RequireRole(StaffRoles.Admin, StaffRoles.AdminLoja, StaffRoles.Atendimento, StaffRoles.Garçom));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.SetIsOriginAllowed(origin => Catalog.Api.CorsLan.IsOriginAllowed(origin, corsOrigins, builder.Environment.IsDevelopment()))
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync("{\"error\":\"Muitas tentativas. Aguarde alguns minutos e tente novamente.\"}", ct);
    };
    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:login",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Link "Confirmar e criar senha" e reenvio: limite próprio (não divide com o login).
    options.AddPolicy("email-confirmation", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:email-confirmation",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("store-signup", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:signup",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("SignupQuota:RateLimitPermit", 5),
                Window = TimeSpan.FromMinutes(builder.Configuration.GetValue("SignupQuota:RateLimitWindowMinutes", 15)),
                QueueLimit = 0
            }));
    // Consulta "o teste grátis ainda está disponível?" do cadastro: limite próprio para não gastar o do cadastro.
    options.AddPolicy("trial-check", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:trial-check",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0
            }));
    // Webhook do Asaas: chamadas do servidor do intermediador (token no header); limite folgado por IP.
    options.AddPolicy("payments-webhook", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:payments-webhook",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("image-search", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:image-search",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("geo", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:geo",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("analytics-landing", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:landing",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("analytics-pageview", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:pv",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 40,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("analytics-hit", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{httpContext.Connection.RemoteIpAddress}:hit",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 600,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddOpenApi();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 17 * 1024 * 1024;
});

if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])
    || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService("catalog-api"))
        .WithTracing(t => t
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddOtlpExporter());
}

var app = builder.Build();

var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
var trustedProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var trustedNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
if (trustedProxies.Length > 0 || trustedNetworks.Length > 0)
{
    forwardedOptions.KnownProxies.Clear();
    forwardedOptions.KnownIPNetworks.Clear();
    foreach (var proxy in trustedProxies)
        if (IPAddress.TryParse(proxy, out var ip)) forwardedOptions.KnownProxies.Add(ip);
    foreach (var network in trustedNetworks)
    {
        var parts = network.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var prefix) && int.TryParse(parts[1], out var prefixLength))
            forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, prefixLength));
    }
    app.UseForwardedHeaders(forwardedOptions);
}

if (usePostgres)
{
    for (var attempt = 1; attempt <= 20; attempt++)
    {
        try
        {
            await DbSeeder.EnsureStoreSchemaAsync(app.Services);
            await DbSeeder.SeedAsync(app.Services, app.Configuration);
            await DbSeeder.EnsureStaffUsersAsync(app.Services, app.Configuration);
            // Garçom padrão (sem senha conhecida) nas lojas que ainda não têm garçom (exceto a Fabin); protege os antigos com 123456/1234.
            await DbSeeder.EnsureDefaultWaitersAsync(app.Services, app.Configuration);
            // Um Teste Grátis por lojista: impressões das lojas criadas antes da regra (idempotente).
            using (var trialScope = app.Services.CreateScope())
                await trialScope.ServiceProvider.GetRequiredService<TrialFingerprintService>()
                    .BackfillAsync(BillingOptions.ProtectedStores(app.Configuration), CancellationToken.None);
            break;
        }
        catch (Exception ex) when (attempt < 20)
        {
            Log.Warning(ex, "PostgreSQL ainda não pronto (tentativa {Attempt}/20). Aguardando…", attempt);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}

// Cobrança automática ligada sem chave (no Docker, o "$" da chave do Asaas no .env sem aspas simples vira vazio).
var paymentsOptions = app.Services.GetRequiredService<PaymentsOptions>();
if (paymentsOptions.Enabled && !paymentsOptions.IsActive)
    Log.Warning("Cobrança automática: Payments:Enabled=true, mas a chave do Asaas está vazia; nada será cobrado. No .env, use aspas simples: PAYMENTS_ASAAS_API_KEY='$aact_...'.");
else if (paymentsOptions.IsActive)
    Log.Information("Cobrança automática ligada (Asaas {Ambiente}).", paymentsOptions.IsSandbox ? "sandbox" : "produção");

// Cabeçalhos de segurança em todas as respostas da API (inclusive uploads e erros).
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), usb=()";
    await next();
});

app.UseSerilogRequestLogging();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TenantSlugMiddleware>();
app.UseAuthorization();
app.MapControllers();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

var uploadsRoot = Catalog.Api.Platform.UploadsPath.Resolve(app.Configuration, app.Environment);

void ApplyUploadsCacheHeaders(Microsoft.AspNetCore.StaticFiles.StaticFileResponseContext ctx)
{
    ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Context.Response.Headers["X-Frame-Options"] = "DENY";
    // Logos padrão são SVG: aberto direto no navegador, nenhum script ou recurso externo roda.
    if (ctx.File.Name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        ctx.Context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
    if (ctx.Context.Request.Path.StartsWithSegments("/uploads"))
        ctx.Context.Response.Headers["Cache-Control"] = "no-cache";
}

app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = ApplyUploadsCacheHeaders });

var defaultUploadsRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads");
if (!string.Equals(Path.GetFullPath(uploadsRoot), Path.GetFullPath(defaultUploadsRoot), StringComparison.OrdinalIgnoreCase))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        RequestPath = "/uploads",
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsRoot),
        OnPrepareResponse = ApplyUploadsCacheHeaders
    });
}

try
{
    using var scope = app.Services.CreateScope();
    var repo = scope.ServiceProvider.GetRequiredService<ICatalogRepository>();
    var catalog = await repo.GetCatalogAsync(CancellationToken.None);
    var referenced = catalog.Categories.SelectMany(c => c.Items).Select(i => i.ImageUrl);
    // O catálogo lido aqui é só o da loja padrão. Com outras lojas no mesmo banco, a pasta antiga
    // uploads/products também guarda fotos delas: a varredura apagaria fotos em uso. Nesse caso
    // ela não roda (cada loja apaga a própria foto ao trocar ou excluir o produto).
    var otherStores = await OtherStoresExistAsync(scope.ServiceProvider, app.Configuration);
    if (otherStores)
    {
        Log.Information("GC de imagens: há outras lojas no banco; varredura de uploads/products ignorada");
    }
    else if (catalog.Categories.All(c => c.Items.Count == 0))
    {
        Log.Information("GC de imagens: catálogo sem produtos no boot, varredura de órfãos ignorada");
    }
    else
    {
        var removed = ImageStorage.CleanupOrphanedProductImages(referenced, uploadsRoot);
        if (removed > 0) Log.Information("GC de imagens: {Count} órfã(s) removida(s) em uploads/products", removed);
    }

    var missingImages = ImageStorage.FindMissingProductImages(
        catalog.Categories.SelectMany(c => c.Items)
            .Select(i => (i.Id, i.Name, i.ImageUrl)),
        uploadsRoot);
    if (missingImages.Count > 0)
    {
        Log.Warning("Imagens ausentes no boot: {Count} produto(s) referenciam /uploads/ sem arquivo em disco: {Items}",
            missingImages.Count,
            string.Join(", ", missingImages.Select(m => $"{m.Name} ({m.ImageUrl})")));
    }
}
catch (Exception ex)
{
    Log.Warning(ex, "GC de imagens órfãs não executado no startup");
}

var api = app.MapGroup("/api/v1");

api.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "catalog-api",
    persistence,
    utc = DateTime.UtcNow
}));

api.MapGet("/store", async (HttpRequest request, ICatalogRepository repo, IPlatformStoreReader platform, TenantContext tenant, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado. Forneça o cabeçalho X-Tenant-Slug." });

    var store = await repo.GetStoreAsync(ct);
    List<PlatformStoreDto> platformStores;
    try
    {
        platformStores = await platform.ListAsync(ct);
    }
    catch
    {
        platformStores = [];
    }

    var origin = request.Headers.Origin.FirstOrDefault()
        ?? request.Headers.Referer.FirstOrDefault();
    var active = Catalog.Api.StoreAvailability.Resolve(store.StoreName, origin, platformStores, storeId);
    return Results.Ok(store with { Active = active });
});

// Paletas padrão por segmento (cadastro de loja e painel → Aparência). Público e estático.
api.MapGet("/segment-palettes", () => Results.Ok(new
{
    defaultPalette = Catalog.Api.Services.SegmentPalettes.Default,
    segments = Catalog.Api.Services.SegmentPalettes.All
}));

api.MapGet("/store/status", async (ICatalogRepository repo, TenantContext tenant, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado. Forneça o cabeçalho X-Tenant-Slug." });

    var store = await repo.GetStoreAsync(ct);
    var utcNow = DateTime.UtcNow;
    var open = Catalog.Api.StoreSchedule.IsOpenNow(store, utcNow);
    var onBreak = Catalog.Api.StoreSchedule.IsOnBreakNow(store, utcNow);
    var accepting = store.AcceptingOrders && open && !onBreak;

    string? message = null;
    if (!accepting)
    {
        if (!store.AcceptingOrders)
            message = "Pedimos desculpas, no momento não estamos recebendo pedidos.";
        else if (onBreak)
            message = "Estamos em intervalo e voltaremos em breve.";
        else
            message = "Estamos fechados no momento.";
    }

    return Results.Ok(new
    {
        storeName = store.StoreName,
        acceptingOrders = store.AcceptingOrders,
        open,
        onBreak,
        accepting,
        extendedCloseUntilUtc = store.ExtendedCloseUntilUtc,
        message
    });
});

api.MapGet("/tenant/resolve", async (HttpRequest request, TenantResolverService resolver, CancellationToken ct) =>
{
    var slug = request.Headers["x-tenant-slug"].FirstOrDefault();
    var tenant = await resolver.ResolveAsync(slug, ct);
    return tenant is null
        ? Results.NotFound(new { error = "Loja não encontrada para este subdomínio." })
        : Results.Ok(tenant);
});

api.MapGet("/tenant/{slug}", async (string slug, TenantResolverService resolver, CancellationToken ct) =>
{
    var tenant = await resolver.ResolveAsync(slug, ct);
    return tenant is null
        ? Results.NotFound(new { error = "Loja não encontrada para este slug." })
        : Results.Ok(tenant);
});

api.MapGet("/catalog", async (HttpRequest request, ICatalogRepository repo, IPlatformStoreReader platform, TenantContext tenant, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado. Forneça o cabeçalho X-Tenant-Slug." });

    var store = await repo.GetStoreAsync(ct);
    List<PlatformStoreDto> platformStores;
    try { platformStores = await platform.ListAsync(ct); }
    catch { platformStores = []; }
    var origin = request.Headers.Origin.FirstOrDefault()
        ?? request.Headers.Referer.FirstOrDefault();
    if (!Catalog.Api.StoreAvailability.Resolve(store.StoreName, origin, platformStores, storeId))
        return Results.Json(new { error = "Loja inativa. Entre em contato com o Administrador." }, statusCode: 403);

    var catalog = await repo.GetCatalogAsync(ct);
    return Results.Ok(new CatalogDto(catalog.Categories
        .Where(c => c.ShowInMenu && !CatalogInputValidation.IsHiddenMenuCategory(c.Id, c.Title))
        .Select(c => c with
        {
            Items = c.Items
                .Where(i => i.Available && i.ShowInMenu)
                .Select(i => i with
                {
                    Ingredients = i.Ingredients?.Where(ing => ing.Available).ToList() ?? []
                })
                .ToList()
        })
        .Where(c => c.Items.Count > 0)
        .ToList()));
});

api.MapPost("/geo/geocode", async (GeocodeRequest body, GeoService geo, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(body.Query) || body.Query.Trim().Length > 300)
        return Results.BadRequest(new { error = "Informe o endereço para geocodificar." });

    var result = await geo.GeocodeAsync(body.Query.Trim(), ct);
    return result is null
        ? Results.NotFound(new { error = "Endereço não encontrado." })
        : Results.Ok(result);
}).RequireRateLimiting("geo");

api.MapPost("/delivery/quote", async (DeliveryQuoteRequest body, ICatalogRepository repo, GeoService geo, TenantContext tenant, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado. Forneça o cabeçalho X-Tenant-Slug." });

    var store = await repo.GetStoreAsync(ct);
    // Configurada = loja com coordenadas e taxa/km > 0 (por km) ou taxa mínima > 0 com
    // taxa/km 0 (taxa fixa dentro do raio).
    if (store.Latitude is null || store.Longitude is null
        || (store.DeliveryFeePerKm <= 0 && store.MinDeliveryFee <= 0))
    {
        return Results.Ok(new DeliveryQuoteResponse(
            false,
            "Entrega não configurada. Defina o endereço da loja, a taxa (por km ou fixa) e o limite no painel.",
            0, 0, store.MaxDeliveryKm, false, "unconfigured",
            store.DeliveryFeePerKm, store.MinDeliveryFee));
    }

    double customerLat;
    double customerLon;
    if (body.Latitude is not null && body.Longitude is not null)
    {
        customerLat = body.Latitude.Value;
        customerLon = body.Longitude.Value;
    }
    else
    {
        GeocodeResponse? geoResult = null;
        var cepDigits = string.IsNullOrWhiteSpace(body.Cep)
            ? ""
            : new string(body.Cep.Where(char.IsDigit).ToArray());
        var number = string.IsNullOrWhiteSpace(body.Number)
            ? ""
            : body.Number.Trim();
        var street = string.IsNullOrWhiteSpace(body.Address) ? "" : body.Address.Trim();
        var streetWithNumber = string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(street)
            ? street
            : $"{street}, {number}";

        // Com número, prioriza geocode do endereço completo (CEP sozinho costuma cair no centro do logradouro).
        if (!string.IsNullOrWhiteSpace(streetWithNumber) && !string.IsNullOrWhiteSpace(number))
        {
            var preciseParts = new[] { streetWithNumber, body.Neighborhood, body.City, body.State, "Brasil" }
                .Where(p => !string.IsNullOrWhiteSpace(p));
            var preciseQuery = string.Join(", ", preciseParts);
            if (cepDigits.Length == 8)
                preciseQuery = $"{preciseQuery}, {cepDigits}";
            geoResult = await geo.GeocodeAsync(preciseQuery, ct);
        }

        if (geoResult is null && cepDigits.Length == 8)
            geoResult = await geo.GeocodeByCepAsync(cepDigits, ct);

        if (geoResult is null)
        {
            var parts = new[] { streetWithNumber, body.Neighborhood, body.City, body.State, "Brasil" }
                .Where(p => !string.IsNullOrWhiteSpace(p));
            var query = string.Join(", ", parts);
            if (!string.IsNullOrWhiteSpace(body.Cep))
                query = $"{query}, {body.Cep}";
            geoResult = await geo.GeocodeAsync(query, ct);
        }

        if (geoResult is null)
        {
            return Results.Ok(new DeliveryQuoteResponse(
                false,
                "Não foi possível localizar o endereço do cliente no mapa.",
                0, 0, store.MaxDeliveryKm, false, "geocode-failed",
                store.DeliveryFeePerKm, store.MinDeliveryFee));
        }

        customerLat = geoResult.Latitude;
        customerLon = geoResult.Longitude;
    }

    var distance = GeoService.HaversineKm(
        store.Latitude.Value, store.Longitude.Value, customerLat, customerLon);
    var within = store.MaxDeliveryKm <= 0 || (decimal)distance <= store.MaxDeliveryKm;
    var fee = 0m;
    if (within)
    {
        // Distância × taxa/km, piso na mínima, sempre arredondado para cima em R$ 0,50.
        fee = (decimal)distance * store.DeliveryFeePerKm;
        if (store.MinDeliveryFee > 0 && fee < store.MinDeliveryFee)
            fee = store.MinDeliveryFee;
        fee = DeliveryFeeRounding.RoundUpToHalfReal(fee);
    }

    return Results.Ok(new DeliveryQuoteResponse(
        within,
        within ? null : $"Fora da área de entrega (máx. {store.MaxDeliveryKm} km). Distância: {distance} km.",
        distance,
        fee,
        store.MaxDeliveryKm,
        within,
        store.DeliveryFeePerKm > 0 ? "km" : "fixed",
        store.DeliveryFeePerKm,
        store.MinDeliveryFee));
}).RequireRateLimiting("geo");

api.MapPost("/auth/login", async (LoginRequest body, AuthService auth, CancellationToken ct) =>
{
    var err = CatalogInputValidation.ValidateLogin(body);
    if (err is not null)
        return Results.BadRequest(new { error = err });

    var result = await auth.LoginAsync(body, ct);
    return result is null ? Results.Unauthorized() : Results.Ok(result);
}).RequireRateLimiting("login");

// Acesso de suporte: o Dev recebe um código de uso único (POST …/platform-stores/{id}/support-access) e o
// painel da loja o troca aqui por uma sessão de administrador dessa loja (o slug vem em X-Tenant-Slug).
api.MapPost("/auth/support-access/exchange", async (Catalog.Api.Platform.Stores.SupportAccessExchangeRequest body, HttpContext http, Catalog.Api.Platform.Stores.ISupportAccessService support, CancellationToken ct) =>
{
    var slug = http.Request.Headers["X-Tenant-Slug"].ToString();
    var session = await support.ExchangeAsync(body?.Code, slug, ct);
    return session is null
        ? Results.Json(new { error = "Link de suporte expirado ou já usado." }, statusCode: StatusCodes.Status401Unauthorized)
        : Results.Ok(session);
}).RequireRateLimiting("email-confirmation");

// ── Confirmação do e-mail do cadastro (sem login: o token do link é a credencial) ──
api.MapGet("/auth/email-confirmation", async (string? token, IServiceProvider sp, CancellationToken ct) =>
{
    var confirmation = sp.GetService<EmailConfirmationService>();
    if (confirmation is null) return Results.Ok(new { state = "invalid" });
    var info = await confirmation.InspectAsync(token, ct);
    return Results.Ok(new { state = info.State, storeName = info.StoreName, storeSlug = info.StoreSlug, email = info.Email });
}).RequireRateLimiting("email-confirmation");

api.MapPost("/auth/email-confirmation", async (ConfirmEmailRequest body, IServiceProvider sp, CancellationToken ct) =>
{
    var confirmation = sp.GetService<EmailConfirmationService>();
    if (confirmation is null) return Results.BadRequest(new { error = "Link inválido." });
    var err = CatalogInputValidation.ValidateNewPassword(body?.NewPassword);
    if (err is not null) return Results.BadRequest(new { error = err });
    var (outcome, slug, username) = await confirmation.ConfirmAsync(body!.Token, body.NewPassword!, ct);
    return outcome switch
    {
        EmailConfirmationService.ConfirmOutcome.Ok => Results.Ok(new { ok = true, storeSlug = slug, username }),
        EmailConfirmationService.ConfirmOutcome.Expired => Results.BadRequest(new { error = "Este link expirou. Entre no painel com a senha temporária e peça um novo e-mail.", state = "expired" }),
        EmailConfirmationService.ConfirmOutcome.Used => Results.BadRequest(new { error = "Este link já foi usado. Entre no painel com a senha que você criou.", state = "used" }),
        _ => Results.BadRequest(new { error = "Link inválido.", state = "invalid" }),
    };
}).RequireRateLimiting("email-confirmation");

api.MapGet("/auth/me", async (ClaimsPrincipal user, AuthService auth, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();

    var role = user.FindFirstValue(ClaimTypes.Role)
        ?? user.FindFirstValue("role")
        ?? StaffRoles.Atendimento;

    var username = user.Identity?.Name ?? "";
    var displayName = await auth.GetDisplayNameAsync(username, ct);

    return Results.Ok(new
    {
        username,
        role,
        storeId = int.TryParse(user.FindFirstValue("store_id"), out var sid) ? (int?)sid : null,
        displayName,
        mustChangePassword = await auth.GetMustChangePasswordAsync(username, ct)
    });
}).RequireAuthorization();

api.MapPatch("/auth/profile", async (UpdateProfileRequest body, ClaimsPrincipal user, AuthService auth, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();

    var err = CatalogInputValidation.ValidateUpdateProfile(body);
    if (err is not null)
        return Results.BadRequest(new { error = err });

    var (result, updated) = await auth.UpdateOwnProfileAsync(user.Identity?.Name ?? "", body.DisplayName, ct);
    return result switch
    {
        AccountUpdateResult.Ok => Results.Ok(updated),
        AccountUpdateResult.ConfigManaged => Results.BadRequest(new
        {
            error = "Este usuário é gerenciado pela configuração do servidor. Defina o nome de exibição no ambiente de implantação."
        }),
        _ => Results.BadRequest(new { error = "Usuário não encontrado na base local." })
    };
}).RequireAuthorization();

api.MapPost("/auth/change-password", async (ChangePasswordRequest body, ClaimsPrincipal user, AuthService auth, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();

    var err = CatalogInputValidation.ValidateChangePassword(body);
    if (err is not null)
        return Results.BadRequest(new { error = err });

    var result = await auth.ChangeOwnPasswordAsync(
        user.Identity?.Name ?? "", body.CurrentPassword, body.NewPassword, ct);
    return result switch
    {
        AccountUpdateResult.Ok => Results.Ok(new { ok = true }),
        AccountUpdateResult.WrongPassword => Results.BadRequest(new { error = "Senha atual incorreta." }),
        AccountUpdateResult.ConfigManaged => Results.BadRequest(new
        {
            error = "Este usuário é gerenciado pela configuração do servidor. Altere a senha no ambiente de implantação."
        }),
        _ => Results.BadRequest(new { error = "Usuário não encontrado na base local." })
    };
}).RequireRateLimiting("login").RequireAuthorization();

// Loja bloqueada: painel do lojista só para consulta (escritas recusadas com 423).
var admin = api.MapGroup("/admin").RequireAuthorization("DevOnly").AddEndpointFilter<StoreBlockedWriteFilter>();

admin.MapPatch("/store", async (PatchStoreRequest body, ICatalogRepository repo, TenantContext tenant, HttpContext http, CancellationToken ct) =>
{
    var err = CatalogInputValidation.ValidatePatchStore(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    var touchesFees = body.DeliveryFeePerKm is not null || body.MinDeliveryFee is not null;
    var current = touchesFees ? await repo.GetStoreAsync(ct) : null;
    // Taxas de entrega em múltiplos de R$ 0,50 (o valor já gravado continua aceito).
    if (current is not null && !MoneyRules.IsAllowed(body.DeliveryFeePerKm, current.DeliveryFeePerKm))
        return Results.BadRequest(new { error = MoneyRules.Message("Taxa por km") });
    if (current is not null && !MoneyRules.IsAllowed(body.MinDeliveryFee, current.MinDeliveryFee))
        return Results.BadRequest(new { error = MoneyRules.Message("Taxa mínima") });
    var before = body.LogoUrl is not null || body.IconUrl is not null ? current ?? await repo.GetStoreAsync(ct) : null;
    await repo.UpdateStoreAsync(body, ct);
    var after = await repo.GetStoreAsync(ct);
    if (body.LogoUrl is not null) await SyncPlatformLogoAsync(http.RequestServices, tenant, after.LogoUrl, ct);
    if (before is not null)
    {
        // Logo/ícone trocado ou removido ("Voltar ao padrão"): apaga o arquivo antigo da loja.
        var inUse = new[] { after.LogoUrl, after.IconUrl, after.BannerUrl, after.CoverUrl };
        StoreUploads.DeleteReplaced(before.LogoUrl, after.LogoUrl, tenant.Slug, uploadsRoot, inUse);
        StoreUploads.DeleteReplaced(before.IconUrl, after.IconUrl, tenant.Slug, uploadsRoot, inUse);
    }
    return Results.Ok(after);
});

// Situação da mensalidade da própria loja (banner do painel do lojista).
// Aviso "Confirme seu e-mail" do painel da loja e reenvio do link.
admin.MapGet("/email-confirmation", async (ClaimsPrincipal user, IServiceProvider sp, CancellationToken ct) =>
{
    var confirmation = sp.GetService<EmailConfirmationService>();
    if (confirmation is null) return Results.Ok(new { enabled = false, confirmed = false, pending = false });
    var status = await confirmation.GetStatusAsync(user.Identity?.Name ?? "", ct);
    return Results.Ok(new { enabled = status.Enabled, email = status.Email, confirmed = status.Confirmed, pending = status.Pending, lastSentAt = status.LastSentAt });
});

admin.MapPost("/email-confirmation/resend", async (ClaimsPrincipal user, IServiceProvider sp, CancellationToken ct) =>
{
    var confirmation = sp.GetService<EmailConfirmationService>();
    if (confirmation is null) return Results.BadRequest(new { error = "Envio de e-mail indisponível." });
    return await confirmation.ResendAsync(user.Identity?.Name ?? "", ct) switch
    {
        EmailConfirmationService.ResendOutcome.Sent => Results.Ok(new { ok = true }),
        EmailConfirmationService.ResendOutcome.AlreadyConfirmed => Results.Ok(new { ok = true, alreadyConfirmed = true }),
        EmailConfirmationService.ResendOutcome.TooSoon => Results.Json(new { error = $"Aguarde {EmailConfirmationService.ResendCooldownMinutes} minutos para pedir outro e-mail." }, statusCode: StatusCodes.Status429TooManyRequests),
        EmailConfirmationService.ResendOutcome.DailyLimit => Results.Json(new { error = "Limite de e-mails de hoje atingido. Tente novamente amanhã." }, statusCode: StatusCodes.Status429TooManyRequests),
        EmailConfirmationService.ResendOutcome.Disabled => Results.BadRequest(new { error = "Envio de e-mail indisponível." }),
        EmailConfirmationService.ResendOutcome.SendFailed => Results.Json(new { error = "Não foi possível enviar o e-mail agora. Tente novamente em alguns minutos." }, statusCode: StatusCodes.Status502BadGateway),
        _ => Results.BadRequest(new { error = "Este usuário não tem e-mail de cadastro para confirmar." }),
    };
}).RequireRateLimiting("email-confirmation");

// Progresso do checklist "Complete sua loja" da própria loja: o painel lê ao entrar (vale em qualquer
// aparelho) e grava quando muda. Sem banco responde enabled=false e o painel usa só o navegador.
admin.MapGet("/onboarding", async (TenantContext tenant, Catalog.Api.Services.StoreOnboardingService onboarding, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Loja não identificada." });
    return Results.Ok(await onboarding.GetAsync(storeId, ct));
});

admin.MapPut("/onboarding", async (Catalog.Api.Services.SaveOnboardingRequest body, TenantContext tenant, Catalog.Api.Services.StoreOnboardingService onboarding, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Loja não identificada." });
    return (await onboarding.SaveAsync(storeId, body, ct)).ToHttp();
});

admin.MapGet("/billing", async (TenantContext tenant, Catalog.Api.Platform.Billing.IPlatformBillingService billing, IServiceProvider sp, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado." });
    // Uso do plano (pedidos do teste ou do mês) é contado pelo próprio serviço (IStoreOrderCounter).
    return Results.Ok(await billing.GetStoreNoticeAsync(storeId, ct));
});

// Lojista pede um plano pago (a plataforma ativa; nada é cobrado até lá). Escrita: segue o
// StoreBlockedWriteFilter do grupo (loja bloqueada fica só consulta).
admin.MapPost("/billing/plan-request", async (PlanRequestBody body, TenantContext tenant, ClaimsPrincipal user,
    Catalog.Api.Platform.Billing.IPlatformBillingService billing, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado." });
    var actor = user.Identity?.Name ?? "lojista";
    var result = await billing.RequestPlanAsync(storeId, body.Plan, actor, ct);
    return result.Succeeded
        ? Results.Ok(new { requestedPlan = result.Value!.RequestedPlan })
        : result.ToHttp();
});

// "Indique e ganhe" (painel do lojista): link próprio e lojas indicadas, sem dados de contato. Só leitura.
admin.MapGet("/referrals", async (TenantContext tenant, Catalog.Api.Services.ReferralService referrals, CancellationToken ct) =>
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
        return Results.BadRequest(new { error = "Nenhum tenant foi informado." });
    return Results.Ok(await referrals.GetForStoreAsync(storeId, ct));
});

// Texto padrão da mensagem de WhatsApp do pedido (botão "Restaurar padrão" do painel).
admin.MapGet("/whatsapp-order-template/default", () =>
    Results.Ok(new { template = Catalog.Api.Services.WhatsAppOrderTemplate.Default }));

var ops = api.MapGroup("/ops").RequireAuthorization("OrdersStaff").AddEndpointFilter<StoreBlockedWriteFilter>();
ops.MapGet("/accepting-orders", async (ICatalogRepository repo, CancellationToken ct) =>
{
    var store = await repo.GetStoreAsync(ct);
    return Results.Ok(new
    {
        acceptingOrders = store.AcceptingOrders,
        extendedCloseUntilUtc = store.ExtendedCloseUntilUtc,
        withinSchedule = Catalog.Api.StoreSchedule.IsOpenNow(store, DateTime.UtcNow)
            && !Catalog.Api.StoreSchedule.IsOnBreakNow(store, DateTime.UtcNow)
    });
});
ops.MapPatch("/accepting-orders", async (SetAcceptingOrdersRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var patch = new PatchStoreRequest { AcceptingOrders = body.AcceptingOrders };
    if (!body.AcceptingOrders)
        patch.ClearExtendedCloseUntil = true;
    await repo.UpdateStoreAsync(patch, ct);
    var store = await repo.GetStoreAsync(ct);
    return Results.Ok(new
    {
        acceptingOrders = store.AcceptingOrders,
        extendedCloseUntilUtc = store.ExtendedCloseUntilUtc,
        storeName = store.StoreName
    });
});
ops.MapPost("/extend-hours", async (ExtendHoursRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    if (body.Minutes is not (30 or 60))
        return Results.BadRequest(new { error = "Informe 30 ou 60 minutos." });

    var store = await repo.GetStoreAsync(ct);
    var until = Catalog.Api.StoreSchedule.ComputeExtendedCloseUntilUtc(store, DateTime.UtcNow, body.Minutes);
    await repo.UpdateStoreAsync(new PatchStoreRequest
    {
        AcceptingOrders = true,
        ExtendedCloseUntilUtc = until
    }, ct);
    store = await repo.GetStoreAsync(ct);
    return Results.Ok(new
    {
        acceptingOrders = store.AcceptingOrders,
        extendedCloseUntilUtc = store.ExtendedCloseUntilUtc,
        storeName = store.StoreName
    });
});

// ── PIN (camada adicional ao JWT p/ ações dine-in sensíveis) ──
var pin = api.MapGroup("/admin/pin").RequireAuthorization("OrdersStaff");

pin.MapGet("/status", async (ClaimsPrincipal user, IAdminUserRepository users, IPinSessionStore sessions, TenantContext tenant, CancellationToken ct) =>
{
    var username = user.Identity?.Name ?? "";
    if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(username))
        return Results.Unauthorized();

    var me = await users.FindByUsernameAsync(username, ct);
    if (me is null)
        return Results.Ok(new PinStatusResponse(HasPin: false, HasValidSession: false));

    var hasPin = await users.HasPinHashAsync(username, ct);
    return Results.Ok(new PinStatusResponse(HasPin: hasPin, HasValidSession: false));
});

pin.MapPost("/set", async (PinSetRequest body, ClaimsPrincipal user, IAdminUserRepository users, CancellationToken ct) =>
{
    var username = user.Identity?.Name ?? "";
    if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(username))
        return Results.Unauthorized();

    var pin = (body.Pin ?? "").Trim();
    if (pin.Length != 4 || !pin.All(char.IsDigit))
        return Results.BadRequest(new { error = "O PIN deve ter exatamente 4 dígitos." });

    var me = await users.FindByUsernameAsync(username, ct);
    if (me is null)
        return Results.BadRequest(new { error = "Usuário não encontrado na base local." });

    var ok = await users.SetPinHashAsync(username, BCrypt.Net.BCrypt.HashPassword(pin), ct);
    return ok
        ? Results.Ok(new { ok = true })
        : Results.BadRequest(new { error = "Não foi possível salvar o PIN." });
}).RequireRateLimiting("login");

pin.MapPost("/validate", async (PinValidateRequest body, ClaimsPrincipal user, IAdminUserRepository users, IPinSessionStore sessions, TenantContext tenant, IConfiguration config, CancellationToken ct) =>
{
    var username = user.Identity?.Name ?? "";
    if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(username))
        return Results.Unauthorized();

    var pin = (body.Pin ?? "").Trim();
    var me = await users.FindByUsernameAsync(username, ct);
    if (me is null)
        return Results.BadRequest(new { error = "Usuário não encontrado na base local." });

    if (!await users.HasPinHashAsync(username, ct))
        return Results.BadRequest(new { error = "PIN não configurado. Defina um PIN de 4 dígitos primeiro.", code = "pin_not_set" });

    if (!await users.VerifyPinHashAsync(username, pin, ct))
        return Results.BadRequest(new { error = "PIN incorreto.", code = "pin_invalid" });

    var minutes = int.TryParse(config["Pin:SessionMinutes"], out var m) && m > 0 ? m : 20;
    var expiresAt = DateTime.UtcNow.AddMinutes(minutes);
    var sessionId = await sessions.CreateAsync(me.Id, tenant.StoreId, expiresAt, ct);
    return Results.Ok(new PinValidateResponse(sessionId, expiresAt));
}).RequireRateLimiting("login");

pin.MapPost("/verify", async (PinSessionVerifyRequest body, ClaimsPrincipal user, IAdminUserRepository users, IPinSessionStore sessions, CancellationToken ct) =>
{
    var username = user.Identity?.Name ?? "";
    if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(username))
        return Results.Unauthorized();

    var sessionId = (body.SessionId ?? "").Trim();
    var me = await users.FindByUsernameAsync(username, ct);
    if (me is null)
        return Results.Ok(new PinSessionVerifyResponse(false, null, false));

    var hasPin = await users.HasPinHashAsync(username, ct);
    if (string.IsNullOrWhiteSpace(sessionId))
        return Results.Ok(new PinSessionVerifyResponse(false, null, hasPin));

    var valid = await sessions.IsValidAsync(sessionId, me.Id, ct);
    return Results.Ok(new PinSessionVerifyResponse(valid, null, hasPin));
});

pin.MapPost("/logout", async (PinSessionVerifyRequest body, ClaimsPrincipal user, IAdminUserRepository users, IPinSessionStore sessions, CancellationToken ct) =>
{
    var username = user.Identity?.Name ?? "";
    if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(username))
        return Results.Unauthorized();

    var sessionId = (body.SessionId ?? "").Trim();
    if (!string.IsNullOrWhiteSpace(sessionId))
        await sessions.RevokeAsync(sessionId, ct);
    return Results.Ok(new { ok = true });
});

// ── Gestão de garçons/equipe da loja (Admin) + PIN por garçom ──
// O cadastro pela aba Equipe é restrito ao papel Garçom (outros papéis são
// criados pela plataforma via /admin/platform-stores/{id}/users).
static bool IsGarcomStaffRole(string? role) =>
    string.Equals(role, "Garçom", StringComparison.OrdinalIgnoreCase)
    || string.Equals(role, "Garcom", StringComparison.OrdinalIgnoreCase);

var staff = api.MapGroup("/admin/staff").RequireAuthorization("StoreAdmin").AddEndpointFilter<StoreBlockedWriteFilter>();

staff.MapGet("/", async (IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
    Results.Ok(await users.ListStoreUsersAsync(tenant.StoreId, ct)));

staff.MapPost("/", async (CreateStoreUserRequest body, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    if (!IsGarcomStaffRole(body.Role))
        return Results.BadRequest(new { error = "Este cadastro é restrito ao papel Garçom." });
    var err = CatalogInputValidation.ValidateStoreUser(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    if (await users.UsernameExistsAsync(body.Username.Trim(), ct))
        return Results.Conflict(new { error = "Este usuário já existe." });
    var created = await users.CreateAsync(body with { StoreId = tenant.StoreId }, ct);
    return Results.Created($"/api/v1/admin/staff/{created.Id}", created);
});

staff.MapPut("/{userId:int}", async (
    int userId, UpdateStoreUserRequest body, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    var target = await users.FindByIdAsync(userId, ct);
    if (target is null || target.StoreId != tenant.StoreId)
        return Results.NotFound(new { error = "Usuário não encontrado." });
    if (!IsGarcomStaffRole(body.Role))
        return Results.BadRequest(new { error = "Este cadastro é restrito ao papel Garçom." });
    var err = CatalogInputValidation.ValidateUpdateStoreUser(body, target);
    if (err is not null) return Results.BadRequest(new { error = err });
    StoreUserDto? updated;
    try
    {
        updated = await users.UpdateAsync(userId, body, ct);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
    return updated is null
        ? Results.NotFound(new { error = "Usuário não encontrado." })
        : Results.Ok(updated);
});

staff.MapPost("/{userId:int}/reset-password", async (
    int userId, ResetStoreUserPasswordRequest body, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    var target = await users.FindByIdAsync(userId, ct);
    if (target is null || target.StoreId != tenant.StoreId)
        return Results.NotFound(new { error = "Usuário não encontrado." });
    if (string.IsNullOrWhiteSpace(body.Password) || body.Password.Length < 6)
        return Results.BadRequest(new { error = "Senha muito curta (mín. 6 caracteres)." });
    await users.ResetPasswordAsync(userId, body.Password, ct);
    return Results.Ok(new { ok = true });
});

staff.MapDelete("/{userId:int}", async (int userId, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    var target = await users.FindByIdAsync(userId, ct);
    if (target is null || target.StoreId != tenant.StoreId)
        return Results.NotFound(new { error = "Usuário não encontrado." });
    await users.DeleteAsync(userId, ct);
    return Results.Ok(new { ok = true });
});

staff.MapPost("/{userId:int}/pin", async (int userId, PinSetRequest body, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    var target = await users.FindByIdAsync(userId, ct);
    if (target is null || target.StoreId != tenant.StoreId)
        return Results.NotFound(new { error = "Usuário não encontrado." });
    var pin = (body.Pin ?? "").Trim();
    if (pin.Length != 4 || !pin.All(char.IsDigit))
        return Results.BadRequest(new { error = "O PIN deve ter exatamente 4 dígitos." });
    await users.SetPinHashByUserIdAsync(userId, BCrypt.Net.BCrypt.HashPassword(pin), ct);
    return Results.Ok(new { ok = true });
}).RequireRateLimiting("login");

staff.MapDelete("/{userId:int}/pin", async (int userId, IAdminUserRepository users, TenantContext tenant, CancellationToken ct) =>
{
    var target = await users.FindByIdAsync(userId, ct);
    if (target is null || target.StoreId != tenant.StoreId)
        return Results.NotFound(new { error = "Usuário não encontrado." });
    await users.DeletePinHashByUserIdAsync(userId, ct);
    return Results.Ok(new { ok = true });
});

admin.MapGet("/catalog", async (ICatalogRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetCatalogAsync(ct)));

admin.MapPut("/categories", async (UpsertCategoryRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var request = body;
    if (string.IsNullOrWhiteSpace(body.Id))
    {
        var nextId = await repo.AllocateNextCategoryIdAsync(ct);
        request = body with { Id = nextId };
    }

    var err = CatalogInputValidation.ValidateCategory(request);
    if (err is not null) return Results.BadRequest(new { error = err });
    try
    {
        await repo.UpsertCategoryAsync(request, ct);
        return Results.Ok(await repo.GetCatalogAsync(ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapDelete("/categories/{id}", async (string id, ICatalogRepository repo, CancellationToken ct) =>
{
    try
    {
        await repo.DeleteCategoryAsync(id, ct);
        return Results.NoContent();
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapPost("/categories/{id}/move", async (string id, MoveItemRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    if (!CatalogInputValidation.IsSafeId(id))
        return Results.BadRequest(new { error = "Id inválido." });
    var err = CatalogInputValidation.ValidateMove(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    await repo.MoveCategoryAsync(id, body.Direction, ct);
    return Results.Ok(await repo.GetCatalogAsync(ct));
});

admin.MapPut("/categories/reorder", async (ReorderItemsRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var err = CatalogInputValidation.ValidateReorder(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    try
    {
        await repo.ReorderCategoriesAsync(body.Ids, ct);
        return Results.Ok(await repo.GetCatalogAsync(ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapGet("/ingredients", async (ICatalogRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetIngredientsAsync(ct)));

admin.MapPut("/ingredients", async (UpsertIngredientRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var request = body;
    if (string.IsNullOrWhiteSpace(body.Id))
    {
        var nextId = await repo.AllocateNextIngredientIdAsync(ct);
        request = body with { Id = nextId };
    }

    var err = CatalogInputValidation.ValidateIngredient(request);
    if (err is not null) return Results.BadRequest(new { error = err });
    if (!string.IsNullOrWhiteSpace(request.CategoryId))
    {
        var catalog = await repo.GetCatalogAsync(ct);
        var exists = catalog.Categories.Any(c => string.Equals(c.Id, request.CategoryId, StringComparison.OrdinalIgnoreCase));
        if (!exists)
            return Results.BadRequest(new { error = $"Categoria '{request.CategoryId}' não encontrada." });
    }
    try
    {
        await repo.UpsertIngredientAsync(request, ct);
        return Results.Ok(await repo.GetIngredientsAsync(ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapDelete("/ingredients/{id}", async (string id, ICatalogRepository repo, CancellationToken ct) =>
{
    if (!CatalogInputValidation.IsSafeId(id))
        return Results.BadRequest(new { error = "Id inválido." });
    try
    {
        await repo.DeleteIngredientAsync(id, ct);
        return Results.NoContent();
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapPost("/ingredients/{id}/move", async (string id, MoveItemRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    if (!CatalogInputValidation.IsSafeId(id))
        return Results.BadRequest(new { error = "Id inválido." });
    var err = CatalogInputValidation.ValidateMove(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    await repo.MoveIngredientAsync(id, body.Direction, ct);
    return Results.Ok(await repo.GetIngredientsAsync(ct));
});

admin.MapPut("/ingredients/reorder", async (ReorderItemsRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var err = CatalogInputValidation.ValidateReorder(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    try
    {
        await repo.ReorderIngredientsAsync(body.Ids, ct);
        return Results.Ok(await repo.GetIngredientsAsync(ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

    static async Task<ProductDto?> FindProductForImageCleanupAsync(ICatalogRepository repo, string id, CancellationToken ct)
    {
        var catalog = await repo.GetCatalogAsync(ct);
        foreach (var c in catalog.Categories)
        {
            var p = c.Items.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (p is not null) return p;
        }
        return null;
    }

    /// <summary>
    /// Verdadeiro se algum produto do catálogo ainda referencia a URL de imagem.
    /// Usado para nunca apagar um arquivo que é compartilhado por mais de um produto.
    /// </summary>
    static async Task<bool> IsImageUrlReferencedAsync(ICatalogRepository repo, string imageUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(imageUrl)) return false;
        var catalog = await repo.GetCatalogAsync(ct);
        return catalog.Categories
            .SelectMany(c => c.Items)
            .Any(i => !string.IsNullOrWhiteSpace(i.ImageUrl)
                && string.Equals(i.ImageUrl, imageUrl, StringComparison.OrdinalIgnoreCase));
    }

admin.MapPut("/products", async (UpsertProductRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var request = body;
    string? previousImageUrl = null;
    ProductDto? existingProduct = null;
    if (string.IsNullOrWhiteSpace(body.Id))
    {
        var nextId = await repo.AllocateNextProductIdAsync(ct);
        request = body with { Id = nextId };
    }
    else
    {
        existingProduct = await FindProductForImageCleanupAsync(repo, body.Id, ct);
        previousImageUrl = existingProduct?.ImageUrl;
    }

    var err = CatalogInputValidation.ValidateProduct(request)
        ?? MoneyRules.CheckProduct(request, existingProduct); // preços em múltiplos de R$ 0,50
    if (err is not null) return Results.BadRequest(new { error = err });
    try
    {
        await repo.UpsertProductAsync(request, ct);
        if (!string.IsNullOrWhiteSpace(previousImageUrl)
            && !string.Equals(previousImageUrl, request.ImageUrl, StringComparison.OrdinalIgnoreCase)
            && !await IsImageUrlReferencedAsync(repo, previousImageUrl, ct))
        {
            ImageStorage.TryDeleteUpload(previousImageUrl, uploadsRoot);
        }
        return Results.Ok(await repo.GetCatalogAsync(ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

admin.MapDelete("/products/{id}", async (string id, ICatalogRepository repo, CancellationToken ct) =>
{
    if (!CatalogInputValidation.IsSafeId(id))
        return Results.BadRequest(new { error = "Id inválido." });

    var existing = await FindProductForImageCleanupAsync(repo, id, ct);
    await repo.DeleteProductAsync(id, ct);
    if (!string.IsNullOrWhiteSpace(existing?.ImageUrl)
        && !await IsImageUrlReferencedAsync(repo, existing.ImageUrl, ct))
        ImageStorage.TryDeleteUpload(existing.ImageUrl, uploadsRoot);
    return Results.NoContent();
});

admin.MapPost("/products/{id}/move", async (string id, MoveItemRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    if (!CatalogInputValidation.IsSafeId(id))
        return Results.BadRequest(new { error = "Id inválido." });
    var err = CatalogInputValidation.ValidateMove(body);
    if (err is not null) return Results.BadRequest(new { error = err });
    await repo.MoveProductAsync(id, body.Direction, ct);
    return Results.Ok(await repo.GetCatalogAsync(ct));
});

admin.MapPut("/products/reorder", async (ReorderItemsRequest body, ICatalogRepository repo, CancellationToken ct) =>
{
    var err = CatalogInputValidation.ValidateReorder(body, requireCategory: true);
    if (err is not null) return Results.BadRequest(new { error = err });
    try
    {
        await repo.ReorderProductsAsync(body.CategoryId!, body.Ids, ct);
        return Results.Ok(await repo.GetCatalogAsync(ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
});

// Logo e ícone vão para a pasta da loja (uploads/stores/{slug}); o arquivo anterior é apagado.
// Sem slug na requisição (fronts antigos da Fabin) segue em /uploads, como antes.
async Task<IResult> SaveStoreImageAsync(HttpRequest request, ICatalogRepository repo, TenantContext tenant, string kind, CancellationToken ct)
{
    if (!request.HasFormContentType)
        return Results.BadRequest(new { error = "multipart/form-data esperado." });

    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    if (file is null)
        return Results.BadRequest(new { error = "Arquivo 'file' obrigatório." });

    var err = CatalogInputValidation.ValidateUpload(file, out var ext);
    if (err is not null) return Results.BadRequest(new { error = err });

    var before = await repo.GetStoreAsync(ct);
    var url = await StoreUploads.SaveAsync(file, uploadsRoot, tenant.Slug, kind, ext, ct);
    var isLogo = kind == "logo";
    await repo.UpdateStoreAsync(isLogo ? new PatchStoreRequest { LogoUrl = url } : new PatchStoreRequest { IconUrl = url }, ct);
    if (isLogo) await SyncPlatformLogoAsync(request.HttpContext.RequestServices, tenant, url, ct);

    var after = await repo.GetStoreAsync(ct);
    StoreUploads.DeleteReplaced(isLogo ? before.LogoUrl : before.IconUrl, url, tenant.Slug, uploadsRoot,
        after.LogoUrl, after.IconUrl, after.BannerUrl, after.CoverUrl);
    return isLogo ? Results.Ok(new { logoUrl = url }) : Results.Ok(new { iconUrl = url });
}

admin.MapPost("/logo", (HttpRequest request, ICatalogRepository repo, TenantContext tenant, CancellationToken ct) =>
    SaveStoreImageAsync(request, repo, tenant, "logo", ct));

admin.MapPost("/icon", (HttpRequest request, ICatalogRepository repo, TenantContext tenant, CancellationToken ct) =>
    SaveStoreImageAsync(request, repo, tenant, "icon", ct));

// "Voltar ao padrão" do logo: recria o logo padrão do cadastro (iniciais na cor principal da loja)
// na pasta da loja e apaga o logo anterior. Precisa do slug (pasta da loja).
admin.MapPost("/logo/default", async (ICatalogRepository repo, TenantContext tenant, HttpContext http, CancellationToken ct) =>
{
    var slug = tenant.Slug;
    if (StoreUploads.StoreFolder(slug) is null)
        return Results.BadRequest(new { error = "Logo padrão indisponível para esta loja." });

    var before = await repo.GetStoreAsync(ct);
    var color = CatalogInputValidation.IsHexColor(before.CorPrimaria) ? before.CorPrimaria! : "#1f6feb";
    var logoUrl = await DefaultLogo.SaveAsync(uploadsRoot, slug!, before.StoreName, color, ct);
    await repo.UpdateStoreAsync(new PatchStoreRequest { LogoUrl = logoUrl }, ct);
    await SyncPlatformLogoAsync(http.RequestServices, tenant, logoUrl, ct);
    var after = await repo.GetStoreAsync(ct);
    StoreUploads.DeleteReplaced(before.LogoUrl, logoUrl, slug, uploadsRoot, after.LogoUrl, after.IconUrl, after.BannerUrl, after.CoverUrl);
    return Results.Ok(new { logoUrl });
});

admin.MapPost("/product-image", async (HttpRequest request, TenantContext tenant, CancellationToken ct) =>
{
    if (!request.HasFormContentType)
        return Results.BadRequest(new { error = "multipart/form-data esperado." });

    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    if (file is null)
        return Results.BadRequest(new { error = "Arquivo 'file' obrigatório." });

    var err = CatalogInputValidation.ValidateProductImage(file);
    if (err is not null) return Results.BadRequest(new { error = err });

    var name = form["name"].ToString().Trim();
    if (name.Length > 120)
        return Results.BadRequest(new { error = "Nome do produto muito longo." });

    var currentImageUrl = form["currentImageUrl"].ToString().Trim();

    // keepBackground=true: foto de cena (ex.: banco de imagens) — mantém o fundo e recorta no quadrado.
    var keepBackground = string.Equals(form["keepBackground"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
    // Pasta da loja (uploads/stores/{slug}/products); sem slug, a antiga uploads/products.
    var imageUrl = await ImageStorage.SaveProductImageAsync(file.OpenReadStream(), uploadsRoot, ct, name, currentImageUrl,
        keepBackground: keepBackground, folder: StoreUploads.ProductsFolder(tenant.Slug));
    if (imageUrl is null)
        return Results.BadRequest(new { error = "Imagem inválida. Envie um arquivo PNG, JPG ou WEBP." });

    return Results.Ok(new { imageUrl });
});

// Busca de fotos para o produto (assistente de imagem do painel).
admin.MapGet("/image-search/status", (Catalog.Api.Services.StockPhotoService photos) =>
    Results.Ok(new { pexels = photos.PexelsEnabled, unsplash = photos.UnsplashEnabled, pixabay = photos.PixabayEnabled }));

admin.MapGet("/image-search", async (string? q, int? page, Catalog.Api.Services.StockPhotoService photos, CancellationToken ct) =>
{
    if (!photos.Enabled)
        return Results.Json(new { error = "Busca de imagens não configurada." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    if (!Catalog.Api.Services.StockPhotoService.IsValidQuery(q))
        return Results.BadRequest(new { error = "Digite de 2 a 80 caracteres para buscar." });
    var result = await photos.SearchAsync(q!, page ?? 1, ct);
    return Results.Ok(new { photos = result.Photos, hasMore = result.HasMore, broadenedTo = result.BroadenedTo });
}).RequireRateLimiting("image-search");

admin.MapGet("/image-search/photo", async (string? source, string? id, Catalog.Api.Services.StockPhotoService photos, CancellationToken ct) =>
{
    if (!Catalog.Api.Services.StockPhotoService.IsValidId(source, id))
        return Results.BadRequest(new { error = "Foto inválida." });
    var photo = await photos.DownloadAsync(source!, id!, ct);
    return photo is null
        ? Results.NotFound(new { error = "Não foi possível obter esta foto. Escolha outra." })
        : Results.File(photo.Bytes, photo.ContentType);
}).RequireRateLimiting("image-search");

admin.MapGet("/images/missing", async (ICatalogRepository repo, CancellationToken ct) =>
{
    var catalog = await repo.GetCatalogAsync(ct);
    var missing = ImageStorage.FindMissingProductImages(
        catalog.Categories.SelectMany(c => c.Items)
            .Select(i => (i.Id, i.Name, i.ImageUrl)),
        uploadsRoot);
    return Results.Ok(new { products = missing });
});

var analytics = api.MapGroup("/analytics");
analytics.MapPost("/pageview", (TrafficPageviewRequest? body, TrafficStatsService traffic, TenantContext tenant) =>
{
    var path = body?.Path;
    traffic.Record("pageview", string.IsNullOrWhiteSpace(path) ? "home" : path);
    // Também por loja (cardápio envia X-Tenant-Slug): base do "acessos 30d" no painel da plataforma.
    if (tenant.TryGetStoreId(out var pageStoreId) && pageStoreId > 0)
        traffic.Record("store", TrafficStatsService.StoreRoute(pageStoreId));
    return Results.StatusCode(StatusCodes.Status202Accepted);
}).RequireRateLimiting("analytics-pageview");

analytics.MapPost("/hit", (TrafficHitRequest? body, TrafficStatsService traffic) =>
{
    var route = !string.IsNullOrWhiteSpace(body?.Route)
        ? body!.Route
        : body?.Path;
    var count = body?.Count is > 0 and <= 500 ? body.Count.Value : 1;
    traffic.Record(body?.Source ?? "api", route, count);
    return Results.StatusCode(StatusCodes.Status202Accepted);
}).RequireRateLimiting("analytics-hit");

// Funil da landing (aba Marketing do painel Dev): contagens agregadas, sem cookie nem IP gravado.
analytics.MapPost("/landing", async (Catalog.Api.Services.LandingEventRequest? body, Catalog.Api.Services.MarketingCounters counters, HttpContext http, CancellationToken ct) =>
{
    await counters.RecordAsync(body, http.Request.Headers.UserAgent.ToString(), ct);
    return Results.StatusCode(StatusCodes.Status202Accepted);
}).RequireRateLimiting("analytics-landing");

// Temas sazonais da landing (Natal), lidos pelo servidor do site: público, só leitura, cache de 60 s.
api.MapGet("/site/seasonal", async (Catalog.Api.Platform.Settings.ISiteSeasonalService seasonal, HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "public, max-age=60";
    return Results.Ok(await seasonal.GetPublicAsync(ct));
});

// Cardápios das lojas ativas para o sitemap do site (público, só leitura: slug + data; cache de 10 min).
api.MapGet("/site/stores", async (TenantResolverService resolver, HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "public, max-age=600";
    return Results.Ok(new { items = await resolver.ListPublicStoresAsync(ct) });
});

api.MapGet("/admin/marketing/landing", async (Catalog.Api.Services.MarketingCounters counters, int? days, CancellationToken ct) =>
    Results.Ok(await counters.GetAsync(days ?? 30, ct))
).RequireAuthorization("PlatformDev");

api.MapGet("/admin/platform-traffic", (TrafficStatsService traffic, int? days) =>
    Results.Ok(traffic.GetSummary(days ?? 7))
).RequireAuthorization("PlatformDev");

// Métricas do cache em memória (IMemoryCache, TrackStatistics) — hit/miss ratio para
// acompanhar a redução de leituras no PostgreSQL. Requer o painel (papel Dev/plataforma).
api.MapGet("/admin/cache/stats", (IMemoryCache cache) =>
{
    var stats = cache.GetCurrentStatistics();
    if (stats is null)
    {
        return Results.Ok(new
        {
            tracked = false,
            message = "TrackStatistics desabilitado. Configure AddMemoryCache(options => options.TrackStatistics = true)."
        });
    }

    var total = stats.TotalHits + stats.TotalMisses;
    return Results.Ok(new
    {
        tracked = true,
        hits = stats.TotalHits,
        misses = stats.TotalMisses,
        totalRequests = total,
        hitRatio = total == 0 ? 0 : Math.Round((double)stats.TotalHits / total, 4),
        count = stats.CurrentEntryCount,
        estimatedSize = stats.CurrentEstimatedSize
    });
}).RequireAuthorization("PlatformDev");

// Estatísticas operacionais da loja atual (por tenant). Usado pelo painel Dev para
// buscar o snapshot remoto de uma loja e pelo próprio painel de loja quando hospedado.
var storeStats = api.MapGroup("/admin/platform").RequireAuthorization("StoreAdmin");
storeStats.MapGet("/store-stats", async (TenantContext tenant, StoreStatsService svc, CancellationToken ct) =>
    Results.Ok(await svc.ComputeAsync(tenant.StoreId, ct)));

// Painel da plataforma (lojas, cobrança, mídia, usuários e atividade): Platform/Endpoints.
api.MapPlatformStoreEndpoints();
// Cobrança automática: webhook do Asaas, ações do Dev e CPF/CNPJ do lojista (Platform/Payments).
api.MapPaymentEndpoints(admin);

var dbx = api.MapGroup("/admin/db").RequireAuthorization("PlatformDev");

dbx.MapGet("/tables", async (DbExplorerService svc, CancellationToken ct) =>
    svc.IsAvailable
        ? Results.Ok(await svc.GetTablesAsync(ct))
        : Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." }));

dbx.MapGet("/stores", async (DbExplorerService svc, CancellationToken ct) =>
    svc.IsAvailable
        ? Results.Ok(await svc.ListStoresAsync(ct))
        : Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." }));

dbx.MapGet("/tables/{table}/rows", async (
    string table,
    int storeId,
    string? q,
    string? orderBy,
    string? orderDir,
    int page,
    int pageSize,
    DbExplorerService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable)
        return Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." });
    try
    {
        var result = await svc.QueryRowsAsync(table, storeId, q, orderBy, orderDir, page, pageSize, ct);
        return result is null
            ? Results.NotFound(new { error = $"Tabela '{table}' não encontrada." })
            : Results.Ok(result);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

dbx.MapPost("/tables/{table}/rows", async (
    string table,
    int storeId,
    JsonElement body,
    DbExplorerService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable)
        return Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." });
    try
    {
        var row = await svc.InsertRowAsync(table, storeId, body, ct);
        return row is null
            ? Results.NotFound(new { error = $"Tabela '{table}' não encontrada." })
            : Results.Created($"/api/v1/admin/db/tables/{table}/rows", row);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

dbx.MapPut("/tables/{table}/rows", async (
    string table,
    int storeId,
    JsonElement body,
    DbExplorerService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable)
        return Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." });
    try
    {
        var row = await svc.UpdateRowAsync(table, storeId, body, ct);
        return row is null
            ? Results.NotFound(new { error = "Registro não encontrado (ou tabela inexistente)." })
            : Results.Ok(row);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

dbx.MapDelete("/tables/{table}/rows", async (
    string table,
    int storeId,
    [FromBody] JsonElement body,
    DbExplorerService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable)
        return Results.NotFound(new { error = "Explorador de banco disponível apenas com Persistence=PostgreSQL." });
    try
    {
        var deleted = await svc.DeleteRowAsync(table, storeId, body, ct);
        return deleted ? Results.NoContent() : Results.NotFound(new { error = "Registro não encontrado (ou tabela inexistente)." });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

var tools = api.MapGroup("/admin/tools").RequireAuthorization("PlatformDev");

static IResult ToolsUnavailable() =>
    Results.NotFound(new { error = "Ferramentas de loja disponíveis apenas com Persistence=PostgreSQL." });

// Logo da loja → registro da plataforma (é o que o painel Dev mostra). platform_stores não tem RLS.
// Nunca derruba a requisição do lojista: falha só vai para o log.
static async Task SyncPlatformLogoAsync(IServiceProvider services, TenantContext tenant, string? logoUrl, CancellationToken ct)
{
    if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0) return;
    try
    {
        var reader = services.GetService<IPlatformStoreReader>();
        var writer = services.GetService<IPlatformStoreWriter>();
        if (reader is null || writer is null) return;
        var record = (await reader.ListAsync(ct)).FirstOrDefault(p => p.StoreId == storeId);
        if (record is null) return;
        // Compara com o valor gravado: na loja padrão (Fabin) a lista vem espelhada com o logo do painel,
        // que já é o novo — sem isso o registro da plataforma nunca era atualizado (nem ao remover o logo).
        var stored = services.GetService<CatalogDbContext>() is { } db
            ? await db.PlatformStores.AsNoTracking().Where(p => p.Id == record.Id).Select(p => p.LogoUrl).FirstOrDefaultAsync(ct)
            : record.LogoUrl;
        var next = string.IsNullOrWhiteSpace(logoUrl) ? null : logoUrl;
        if (string.Equals(stored ?? "", next ?? "", StringComparison.Ordinal)) return;
        await writer.SetLogoAsync(record.Id, next, ct);
        services.GetService<PlatformOverviewService>()?.Invalidate();
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Logo da loja {StoreId} não sincronizado com o registro da plataforma", storeId);
    }
}

// Há lojas além da padrão no banco (platform_stores não tem RLS)? Na dúvida (erro ao consultar),
// responde que sim: a varredura de imagens órfãs só roda quando é certo que há uma única loja.
static async Task<bool> OtherStoresExistAsync(IServiceProvider services, IConfiguration config)
{
    var db = services.GetService<CatalogDbContext>();
    if (db is null) return false; // modo JSON: uma loja só
    var defaultStoreId = config.GetValue("Tenancy:DefaultStoreId", 1);
    if (defaultStoreId <= 0) defaultStoreId = 1;
    try
    {
        return await db.PlatformStores.AnyAsync(p => p.StoreId != null && p.StoreId != defaultStoreId);
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "GC de imagens: não foi possível verificar as lojas; varredura ignorada");
        return true;
    }
}

tools.MapGet("/{storeId:int}/status", async (int storeId, RemoteStoreToolsService svc, CancellationToken ct) =>
    svc.IsAvailable
        ? storeId <= 0
            ? Results.BadRequest(new { error = "StoreId inválido." })
            : Results.Ok(await svc.GetStatusAsync(storeId, ct))
        : ToolsUnavailable());

tools.MapGet("/{storeId:int}/compare", async (int storeId, RemoteStoreToolsService svc, CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.CompareAsync(storeId, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/backup", async (int storeId, RemoteStoreToolsService svc, CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.BackupAsync(storeId, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/sync-from-remote", async (
    int storeId,
    bool dryRun,
    bool skipDelete,
    SyncSelectionDto? selection,
    RemoteStoreToolsService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.SyncFromRemoteAsync(storeId, dryRun, skipDelete, selection, ct));
    }
    catch (NpgsqlException ex) when (ex.SqlState is PostgresErrorCodes.ForeignKeyViolation)
    {
        return Results.BadRequest(new
        {
            error = "Não foi possível aplicar o download porque existe uma referência inválida no catálogo remoto. Execute a simulação, confira os ingredientes vinculados e tente novamente."
        });
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/sync-preview", async (
    int storeId,
    bool skipDelete,
    SyncSelectionDto? selection,
    RemoteStoreToolsService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.SyncPreviewAsync(storeId, selection, skipDelete, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/orders-preview", async (
    int storeId,
    RemoteStoreToolsService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.OrdersPreviewAsync(storeId, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/orders-sync", async (
    int storeId,
    bool dryRun,
    RemoteStoreToolsService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.SyncOrdersAsync(storeId, dryRun, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/upload-to-remote", async (
    int storeId,
    bool dryRun,
    bool skipDelete,
    SyncSelectionDto? selection,
    RemoteStoreToolsService svc,
    IConfiguration config,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    // Escrever no ambiente remoto (produção) exige liberação explícita: RemoteTools:AllowUpload=true.
    // A prévia (dryRun) só compara e continua disponível.
    if (!dryRun && !config.GetValue("RemoteTools:AllowUpload", false))
        return Results.Json(new { error = "Envio para o ambiente remoto desativado (RemoteTools:AllowUpload). Nenhum dado foi alterado." }, statusCode: StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await svc.UploadToRemoteAsync(storeId, dryRun, skipDelete, selection, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapPost("/{storeId:int}/upload-preview", async (
    int storeId,
    bool skipDelete,
    SyncSelectionDto? selection,
    RemoteStoreToolsService svc,
    CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.UploadPreviewAsync(storeId, skipDelete, selection, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

tools.MapGet("/{storeId:int}/backups", async (int storeId, RemoteStoreToolsService svc, CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    return Results.Ok(await svc.ListBackupsAsync(storeId, ct));
});

tools.MapGet("/{storeId:int}/backups/{name}/zip", async (int storeId, string name, RemoteStoreToolsService svc, CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    var bytes = await svc.BuildBackupZipAsync(storeId, name, ct);
    if (bytes is null) return Results.NotFound(new { error = "Backup não encontrado." });
    return Results.File(bytes, "application/zip", $"backup-{name}.zip");
});

tools.MapPost("/{storeId:int}/stats", async (int storeId, RemoteStoreToolsService svc, CancellationToken ct) =>
{
    if (!svc.IsAvailable) return ToolsUnavailable();
    if (storeId <= 0) return Results.BadRequest(new { error = "StoreId inválido." });
    try
    {
        return Results.Ok(await svc.FetchRemoteStatsAsync(storeId, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

// ── Backup das lojas do remoto (Ferramentas de /admin/lojas) ──
// Exportação: o que outro ambiente (o local) baixa deste servidor. Nunca leva usuários, senhas nem
// credenciais de conexão (PlatformBackupRules.MachineColumns).
tools.MapGet("/export", async (Catalog.Api.Platform.Backup.PlatformBackupService backup, CancellationToken ct) =>
    backup.IsAvailable ? Results.Ok(await backup.IndexAsync(ct)) : ToolsUnavailable());

tools.MapGet("/export/{id:guid}", async (Guid id, Catalog.Api.Platform.Backup.PlatformBackupService backup, CancellationToken ct) =>
{
    if (!backup.IsAvailable) return ToolsUnavailable();
    var export = await backup.ExportAsync(id, ct);
    return export is null ? Results.NotFound(new { error = "Loja não encontrada." }) : Results.Ok(export);
});

// Lado local: lista do remoto, comparação e backup (uma loja por chamada; o painel percorre as escolhidas).
tools.MapGet("/remote/stores", async (Catalog.Api.Platform.Backup.PlatformBackupService backup, CancellationToken ct) =>
{
    if (!backup.IsAvailable) return ToolsUnavailable();
    try { return Results.Ok(await backup.ListRemoteAsync(ct)); }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
    { return Results.BadRequest(new { error = RemoteError(ex) }); }
});

tools.MapPost("/remote/stores/{id:guid}/compare", async (Guid id, Catalog.Api.Platform.Backup.PlatformBackupService backup, CancellationToken ct) =>
{
    if (!backup.IsAvailable) return ToolsUnavailable();
    try { return Results.Ok(await backup.CompareAsync(id, ct)); }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
    { return Results.BadRequest(new { error = RemoteError(ex) }); }
});

tools.MapPost("/remote/stores/{id:guid}/backup", async (Guid id, ClaimsPrincipal user, Catalog.Api.Platform.Backup.PlatformBackupService backup, CancellationToken ct) =>
{
    if (!backup.IsAvailable) return ToolsUnavailable();
    try { return Results.Ok(await backup.BackupAsync(id, PlatformAuditService.ActorOf(user), ct)); }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
    { return Results.BadRequest(new { error = RemoteError(ex) }); }
    catch (PostgresException ex)
    {
        Log.Warning(ex, "Backup da loja {Id} do remoto não aplicado", id);
        return Results.BadRequest(new { error = $"Nada foi alterado: o banco local recusou os dados do remoto ({ex.SqlState}: {ex.MessageText})." });
    }
});

static string RemoteError(Exception ex) => ex switch
{
    TaskCanceledException => "O remoto demorou demais para responder. Tente de novo.",
    HttpRequestException => $"Não foi possível falar com o remoto: {ex.Message}",
    _ => ex.Message,
};

app.Run();

public partial class Program;
