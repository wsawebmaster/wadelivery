using System.Security.Cryptography;
using System.Text;
using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>
/// "Impressões" de quem já usou o Teste Grátis (um teste por lojista). Só hashes SHA-256 com sal do
/// servidor ficam gravados (tabela trial_fingerprints, LGPD: nada em texto puro) e eles sobrevivem à
/// exclusão e ao purge da loja — senão bastaria excluir e cadastrar de novo.
/// Fortes (documento, WhatsApp, e-mail) tiram o teste; fracos (endereço, IP) só sinalizam ao Dev.
/// </summary>
public static class TrialFingerprint
{
    public const string Document = "document";
    public const string Phone = "phone";
    public const string Email = "email";
    public const string Address = "address";

    public static readonly string[] StrongKinds = [Document, Phone, Email];

    /// <summary>Forma canônica do valor (null quando não serve de identificador).</summary>
    public static string? Canonicalize(string kind, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        switch (kind)
        {
            case Document:
            {
                // CNPJ alfanumérico mantém as letras (maiúsculas); CPF e CNPJ numérico só com dígitos.
                var cnpj = CatalogInputValidation.NormalizeCnpj(value);
                if (cnpj is { Length: 14 }) return cnpj;
                var digits = CatalogInputValidation.DigitsOnly(value);
                return digits.Length == 11 ? digits : null;
            }
            case Phone:
            {
                var phone = CatalogInputValidation.NormalizeWhatsapp(value);
                return phone.Length is >= 12 and <= 15 ? phone : null;
            }
            case Email:
                return CanonicalEmail(value);
            default:
                return null;
        }
    }

    /// <summary>E-mail canônico: minúsculo e sem "+sufixo"; no Gmail também sem pontos (são o mesmo endereço).</summary>
    public static string? CanonicalEmail(string? value)
    {
        var email = (value ?? "").Trim().ToLowerInvariant();
        var at = email.LastIndexOf('@');
        if (at <= 0 || at == email.Length - 1) return null;
        var local = email[..at];
        var domain = email[(at + 1)..];
        var plus = local.IndexOf('+');
        if (plus >= 0) local = local[..plus];
        if (domain is "gmail.com" or "googlemail.com")
        {
            local = local.Replace(".", "");
            domain = "gmail.com";
        }
        return local.Length == 0 ? null : $"{local}@{domain}";
    }

    /// <summary>Endereço da loja: CEP + número (sinal fraco: praça de alimentação/galeria é legítimo).</summary>
    public static string? CanonicalAddress(string? cep, string? number)
    {
        var digits = CatalogInputValidation.DigitsOnly(cep);
        var n = new string((number ?? "").Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return digits.Length == 8 && n.Length > 0 && n != "sn" ? $"{digits}|{n}" : null;
    }

    public static string Hash(string kind, string canonical, string salt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}|trial|{kind}|{canonical}"))).ToLowerInvariant();

    /// <summary>Sal: Security:TrialFingerprintSalt → Security:SignupIpSalt → Jwt:Key (trocar o sal "esquece" os testes já usados).</summary>
    public static string Salt(IConfiguration configuration)
    {
        foreach (var key in new[] { "Security:TrialFingerprintSalt", "Security:SignupIpSalt", "Jwt:Key" })
        {
            var value = configuration[key];
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return "";
    }

    /// <summary>Impressões de um cadastro (tipo, hash). Campos vazios/inválidos são ignorados.</summary>
    public static IReadOnlyList<(string Kind, string Hash)> Compute(
        string salt, string? document, string? phone, string? email, string? cep, string? number)
    {
        var list = new List<(string, string)>();
        void Add(string kind, string? canonical)
        {
            if (canonical is not null) list.Add((kind, Hash(kind, canonical, salt)));
        }
        Add(Document, Canonicalize(Document, document));
        Add(Phone, Canonicalize(Phone, phone));
        Add(Email, Canonicalize(Email, email));
        Add(Address, CanonicalAddress(cep, number));
        return list;
    }

    /// <summary>
    /// Decide o plano de nascimento. Coincidência forte → sem teste: o plano pago escolhido (ou o Essencial)
    /// com a mensalidade pendente vencendo hoje. Sem coincidência forte → Teste Grátis (sinal fraco só marca).
    /// </summary>
    public static TrialDecision Decide(
        IReadOnlyCollection<(string Kind, Guid PlatformStoreId)> matches, bool weakSignal, string? desiredPlan, DateTime nowUtc)
    {
        var strong = matches
            .Where(m => StrongKinds.Contains(m.Kind))
            .OrderBy(m => Array.IndexOf(StrongKinds, m.Kind))
            .ToList();
        var paidDesired = PlanCatalog.Find(desiredPlan) is { MonthlyFee: > 0 } p ? p : null;
        if (strong.Count == 0)
        {
            var trial = PlanCatalog.BillingFor(PlanCatalog.Find(PlanCatalog.Starter)!, null, null, nowUtc);
            return new TrialDecision(PlanCatalog.Starter, trial, paidDesired?.Id, null, null, weakSignal);
        }
        var plan = paidDesired ?? PlanCatalog.Find(PlanCatalog.AfterTrial)!;
        var billing = PlanCatalog.BillingFor(plan, null, null, nowUtc);
        return new TrialDecision(plan.Id, billing, null, strong[0].Kind, strong[0].PlatformStoreId, true);
    }
}

/// <param name="RequestedPlan">Plano pago escolhido na landing que vale ao fim do teste (só com teste).</param>
/// <param name="DeniedReason">Tipo da coincidência que tirou o teste (document/phone/email) ou null.</param>
public sealed record TrialDecision(
    string Plan, PlanBilling Billing, string? RequestedPlan, string? DeniedReason, Guid? DeniedFrom, bool RepeatSuspect)
{
    public bool TrialGranted => DeniedReason is null;
}

/// <summary>Leitura e gravação das impressões no PostgreSQL (sem banco: teste sempre disponível).</summary>
public sealed class TrialFingerprintService(IServiceProvider services, IConfiguration configuration, ILogger<TrialFingerprintService> logger)
{
    private static readonly TimeSpan WeakWindow = TimeSpan.FromDays(90);

    public IReadOnlyList<(string Kind, string Hash)> Compute(string? document, string? phone, string? email, string? cep, string? number) =>
        TrialFingerprint.Compute(TrialFingerprint.Salt(configuration), document, phone, email, cep, number);

    /// <summary>Lojas que já tiveram teste com alguma das impressões (fortes e fracas).</summary>
    public async Task<List<(string Kind, Guid PlatformStoreId)>> FindMatchesAsync(
        CatalogDbContext db, IReadOnlyList<(string Kind, string Hash)> prints, CancellationToken ct)
    {
        if (prints.Count == 0) return [];
        var hashes = prints.Select(p => p.Hash).ToList();
        var rows = await db.TrialFingerprints.AsNoTracking()
            .Where(f => hashes.Contains(f.Hash))
            .OrderBy(f => f.CreatedAt)
            .Select(f => new { f.Kind, f.Hash, f.PlatformStoreId })
            .ToListAsync(ct);
        return rows
            .Where(r => prints.Any(p => p.Hash == r.Hash && p.Kind == r.Kind))
            .Select(r => (r.Kind, r.PlatformStoreId))
            .ToList();
    }

    /// <summary>Sinal fraco: mesmo endereço já usado ou outro cadastro do mesmo IP nos últimos 90 dias.</summary>
    public async Task<bool> HasWeakSignalAsync(
        CatalogDbContext db, IReadOnlyCollection<(string Kind, Guid PlatformStoreId)> matches, string? signupIpHash, DateTime nowUtc, CancellationToken ct)
    {
        if (matches.Any(m => m.Kind == TrialFingerprint.Address)) return true;
        if (string.IsNullOrEmpty(signupIpHash)) return false;
        var since = nowUtc - WeakWindow;
        return await db.PlatformStores.AsNoTracking()
            .AnyAsync(p => p.SignupIpHash == signupIpHash && p.CreatedAt >= since, ct);
    }

    public static void Add(CatalogDbContext db, IReadOnlyList<(string Kind, string Hash)> prints, Guid platformStoreId, DateTime nowUtc)
    {
        foreach (var (kind, hash) in prints)
            db.TrialFingerprints.Add(new TrialFingerprintEntity { Kind = kind, Hash = hash, PlatformStoreId = platformStoreId, CreatedAt = nowUtc });
    }

    /// <summary>Consulta pública do cadastro: só diz se o teste está disponível (nunca qual campo nem qual loja).</summary>
    public async Task<bool> IsTrialAvailableAsync(string? document, string? phone, string? email, CancellationToken ct)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return true;
        var prints = Compute(document, phone, email, null, null);
        var matches = await FindMatchesAsync(db, prints, ct);
        return !matches.Any(m => TrialFingerprint.StrongKinds.Contains(m.Kind));
    }

    /// <summary>
    /// Boot: grava as impressões das lojas criadas pelo cadastro antes desta regra (idempotente;
    /// lojas protegidas, como a Fabin, ficam de fora).
    /// </summary>
    public async Task BackfillAsync(IReadOnlyCollection<int> protectedStoreIds, CancellationToken ct)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return;
        try
        {
            var known = (await db.TrialFingerprints.AsNoTracking().Select(f => f.PlatformStoreId).Distinct().ToListAsync(ct)).ToHashSet();
            var stores = await db.PlatformStores.AsNoTracking()
                .Where(p => p.SignupIpHash != null || p.Plan == "teste" || p.Plan == PlanCatalog.Starter)
                .Select(p => new { p.Id, p.StoreId, p.Cnpj, p.Phone, p.Email, p.Cep, p.AddressNumber, p.CreatedAt })
                .ToListAsync(ct);
            var added = 0;
            foreach (var s in stores)
            {
                if (known.Contains(s.Id) || (s.StoreId is int id && protectedStoreIds.Contains(id))) continue;
                var prints = Compute(s.Cnpj, s.Phone, s.Email, s.Cep, s.AddressNumber);
                Add(db, prints, s.Id, s.CreatedAt);
                added += prints.Count;
            }
            if (added > 0)
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Teste Grátis: {Count} impressões de lojas antigas registradas.", added);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Teste Grátis: não foi possível registrar as impressões das lojas antigas.");
        }
    }
}
