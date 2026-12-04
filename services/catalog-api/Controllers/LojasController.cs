using Catalog.Api.Services;
using Catalog.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SixLabors.ImageSharp;

namespace Catalog.Api.Controllers;

[ApiController]
[Route("api/lojas")]
public sealed class LojasController(
    IServiceProvider services,
    TenantResolverService tenantResolver,
    ICaptchaValidationService captcha,
    SignupGuardService signupGuard,
    EmailDomainValidator emailValidator,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet("slug/{slug}")]
    public async Task<IActionResult> ObterPorSlug(string slug, CancellationToken cancellationToken)
    {
        var tenant = await tenantResolver.ResolveAsync(slug, cancellationToken);
        return tenant is null
            ? NotFound(new { error = "Loja não encontrada para este slug." })
            : Ok(tenant);
    }

    /// <summary>
    /// Cadastro: o Teste Grátis ainda está disponível para este documento/telefone/e-mail? Responde só sim/não
    /// (nunca qual campo coincidiu nem de qual loja) para não virar consulta de dados de terceiros.
    /// </summary>
    [HttpPost("trial-check")]
    [EnableRateLimiting("trial-check")]
    public async Task<IActionResult> TrialCheck([FromBody] TrialCheckRequest? body, CancellationToken cancellationToken)
    {
        var prints = services.GetService<TrialFingerprintService>();
        if (prints is null || body is null)
            return Ok(new { trialAvailable = true });
        var available = await prints.IsTrialAvailableAsync(body.Documento, body.Telefone, body.Email, cancellationToken);
        return Ok(new { trialAvailable = available });
    }

    [HttpPost("criar-completa")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(17 * 1024 * 1024)]
    [EnableRateLimiting("store-signup")]
    public async Task<IActionResult> CriarCompleta(
        [FromForm] CriarLojaRequest request,
        CancellationToken cancellationToken)
    {
        var provisioning = services.GetService<StoreProvisioningService>();
        if (provisioning is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "A criação automática de lojas requer persistência PostgreSQL."
            });

        var validationError = StoreProvisioningService.Validate(request);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        if (!captcha.IsAvailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "Cadastro temporariamente indisponível. Tente novamente mais tarde."
            });

        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (!await captcha.ValidateAsync(request.CaptchaToken, remoteIp, cancellationToken))
            return BadRequest(new { error = "Não foi possível validar a verificação de segurança. Atualize a página e tente novamente." });

        var normalizedEmail = (request.Email ?? "").Trim().ToLowerInvariant();
        // E-mail com domínio real (reservados/descartáveis/sem MX são recusados).
        var emailError = await emailValidator.ValidateAsync(normalizedEmail, cancellationToken);
        if (emailError is not null)
            return BadRequest(new { error = emailError, field = "Email" });

        // IP real do visitante (o gateway envia X-Forwarded-For; ver ForwardedHeaders:KnownNetworks).
        var signupIpHash = SignupGuardService.HashIp(remoteIp, configuration);
        var guardError = await signupGuard.CheckAsync(normalizedEmail, signupIpHash, cancellationToken);
        if (guardError is not null)
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = guardError });

        try
        {
            var result = await provisioning.CreateAsync(request, cancellationToken, signupIpHash);
            // Link "Confirmar e criar senha" por e-mail (sem a senha). Falha no envio não desfaz o
            // cadastro: a tela de sucesso continua mostrando a senha temporária.
            var confirmation = services.GetService<EmailConfirmationService>();
            if (confirmation is not null)
            {
                var sent = await confirmation.SendForNewStoreAsync(result.AdminUsername, (request.Nome ?? "").Trim(), result.Slug, CancellationToken.None);
                result = result with { EmailSent = sent };
            }
            // Aviso ao dono da plataforma (Telegram/e-mail; desligado por padrão). Segundo plano e sem falhar.
            services.GetService<INewStoreNotifier>()?.NotifyInBackground(NewStoreNotifier.From(request, result));
            return Created(result.PublicUrl, result);
        }
        catch (StoreProvisioningConflictException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidDataException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (UnknownImageFormatException)
        {
            return BadRequest(new { error = "Uma das imagens está em formato inválido ou corrompido." });
        }
    }
}

public sealed record TrialCheckRequest(string? Documento, string? Telefone, string? Email);

