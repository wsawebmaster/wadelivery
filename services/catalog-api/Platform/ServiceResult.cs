namespace Catalog.Api.Platform;

public enum ServiceStatus
{
    Ok,
    Created,
    NoContent,
    NotFound,
    Invalid,
    Conflict,
}

/// <summary>
/// Resultado de um caso de uso da plataforma, independente de HTTP: os serviços dizem o que
/// aconteceu e só os endpoints traduzem para status/JSON (ver <see cref="ServiceResultHttp"/>).
/// </summary>
public sealed record ServiceResult<T>(ServiceStatus Status, T? Value = default, string? Error = null, string? Location = null)
{
    public bool Succeeded => Status is ServiceStatus.Ok or ServiceStatus.Created or ServiceStatus.NoContent;

    public static ServiceResult<T> Ok(T value) => new(ServiceStatus.Ok, value);
    public static ServiceResult<T> Created(T value, string location) => new(ServiceStatus.Created, value, Location: location);
    public static ServiceResult<T> NoContent() => new(ServiceStatus.NoContent);
    public static ServiceResult<T> NotFound(string error) => new(ServiceStatus.NotFound, Error: error);
    public static ServiceResult<T> Invalid(string error) => new(ServiceStatus.Invalid, Error: error);
    public static ServiceResult<T> Conflict(string error) => new(ServiceStatus.Conflict, Error: error);

    /// <summary>Repassa uma falha para outro tipo de resultado.</summary>
    public ServiceResult<TOther> As<TOther>() => new(Status, default, Error, Location);
}

public static class ServiceResultHttp
{
    public const string StoreNotFound = "Loja não encontrada.";

    /// <summary>Tradução única de resultado → resposta HTTP (mesmo formato { error } de sempre).</summary>
    public static IResult ToHttp<T>(this ServiceResult<T> result) => result.Status switch
    {
        ServiceStatus.Ok => Results.Ok(result.Value),
        ServiceStatus.Created => Results.Created(result.Location, result.Value),
        ServiceStatus.NoContent => Results.NoContent(),
        ServiceStatus.NotFound => Results.NotFound(new { error = result.Error }),
        ServiceStatus.Conflict => Results.Conflict(new { error = result.Error }),
        _ => Results.BadRequest(new { error = result.Error }),
    };
}
