using Catalog.Api.Data;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Platform.Billing;

/// <summary>Padrões de cobrança aplicados às lojas novas (teste grátis e mensalidade).</summary>
/// <param name="TrialDays">Dias de teste grátis (cortesia) da loja nova.</param>
/// <param name="MonthlyFee">Mensalidade inicial da loja nova.</param>
/// <param name="Editable">false sem PostgreSQL (modo JSON): valem só os da configuração.</param>
/// <param name="ConfigTrialDays">Valor da configuração (Billing:TrialDays), usado quando nada foi salvo.</param>
/// <param name="ConfigMonthlyFee">Valor da configuração (Billing:DefaultMonthlyFee).</param>
public sealed record BillingDefaultsDto(int TrialDays, decimal MonthlyFee, bool Editable, int ConfigTrialDays, decimal ConfigMonthlyFee);

public sealed record UpdateBillingDefaultsRequest(int? TrialDays, decimal? MonthlyFee);

public interface IBillingDefaultsService
{
    Task<BillingDefaultsDto> GetAsync(CancellationToken ct = default);
    Task<ServiceResult<BillingDefaultsDto>> UpdateAsync(UpdateBillingDefaultsRequest body, CancellationToken ct = default);
}

/// <summary>
/// Lê/grava os padrões em platform_settings (tabela aditiva, sem RLS). Sem valor salvo vale a
/// configuração (Billing:TrialDays, padrão 30; Billing:DefaultMonthlyFee, padrão 150).
/// Alterar os padrões não muda lojas já cadastradas: cada loja tem a própria cobrança.
/// </summary>
public sealed class BillingDefaultsService(IServiceProvider services, BillingOptions options) : IBillingDefaultsService
{
    public const string TrialDaysKey = "billing.trialDays";
    public const string MonthlyFeeKey = "billing.defaultMonthlyFee";
    public const int MaxTrialDays = 365;
    public const decimal MaxMonthlyFee = 100_000m;

    public async Task<BillingDefaultsDto> GetAsync(CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        var trial = options.TrialDays;
        var fee = options.DefaultMonthlyFee;
        if (db is not null)
        {
            try
            {
                var saved = await db.PlatformSettings.AsNoTracking()
                    .Where(s => s.Key == TrialDaysKey || s.Key == MonthlyFeeKey)
                    .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
                if (saved.TryGetValue(TrialDaysKey, out var t) && int.TryParse(t, out var tv) && tv is >= 0 and <= MaxTrialDays)
                    trial = tv;
                if (saved.TryGetValue(MonthlyFeeKey, out var f)
                    && decimal.TryParse(f, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var fv)
                    && fv is >= 0m and <= MaxMonthlyFee)
                    fee = fv;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Tabela ainda não criada (boot parcial): seguem os valores da configuração.
            }
        }

        return new BillingDefaultsDto(trial, fee, db is not null, options.TrialDays, options.DefaultMonthlyFee);
    }

    public async Task<ServiceResult<BillingDefaultsDto>> UpdateAsync(UpdateBillingDefaultsRequest body, CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null)
            return ServiceResult<BillingDefaultsDto>.Conflict("Os padrões de cobrança só podem ser alterados com PostgreSQL.");
        if (body.TrialDays is null && body.MonthlyFee is null)
            return ServiceResult<BillingDefaultsDto>.Invalid("Informe o prazo de teste ou a mensalidade.");
        if (body.TrialDays is < 0 or > MaxTrialDays)
            return ServiceResult<BillingDefaultsDto>.Invalid($"Teste grátis: informe de 0 a {MaxTrialDays} dias.");
        if (body.MonthlyFee is < 0m or > MaxMonthlyFee)
            return ServiceResult<BillingDefaultsDto>.Invalid("Mensalidade padrão inválida.");
        if (!MoneyRules.IsAllowed(body.MonthlyFee))
            return ServiceResult<BillingDefaultsDto>.Invalid(MoneyRules.Message("Mensalidade padrão"));

        var now = DateTime.UtcNow;
        if (body.TrialDays is { } trial)
            await UpsertAsync(db, TrialDaysKey, trial.ToString(System.Globalization.CultureInfo.InvariantCulture), now, ct);
        if (body.MonthlyFee is { } fee)
            await UpsertAsync(db, MonthlyFeeKey, fee.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), now, ct);
        await db.SaveChangesAsync(ct);
        return ServiceResult<BillingDefaultsDto>.Ok(await GetAsync(ct));
    }

    private static async Task UpsertAsync(CatalogDbContext db, string key, string value, DateTime now, CancellationToken ct)
    {
        var row = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row is null)
            db.PlatformSettings.Add(new PlatformSettingEntity { Key = key, Value = value, UpdatedAt = now });
        else
        {
            row.Value = value;
            row.UpdatedAt = now;
        }
    }
}
