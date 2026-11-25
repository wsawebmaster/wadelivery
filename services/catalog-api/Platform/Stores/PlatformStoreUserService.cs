using Catalog.Api.Models;
using Catalog.Api.Repositories;

namespace Catalog.Api.Platform.Stores;

/// <summary>Usuários de uma loja administrados pela plataforma (listar, criar, redefinir senha, remover).</summary>
public interface IPlatformStoreUserService
{
    Task<ServiceResult<IReadOnlyList<StoreUserDto>>> ListAsync(Guid storeId, CancellationToken ct = default);
    Task<ServiceResult<StoreUserDto>> CreateAsync(Guid storeId, CreateStoreUserRequest request, CancellationToken ct = default);
    Task<ServiceResult<object>> ResetPasswordAsync(Guid storeId, int userId, string? password, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(Guid storeId, int userId, CancellationToken ct = default);
}

public sealed class PlatformStoreUserService(IPlatformStoreReader stores, IAdminUserRepository users) : IPlatformStoreUserService
{
    public const int MinPasswordLength = 6;
    private const string UserNotFoundInStore = "Usuário não encontrado nesta loja.";
    private const string UserNotFound = "Usuário não encontrado.";

    public async Task<ServiceResult<IReadOnlyList<StoreUserDto>>> ListAsync(Guid storeId, CancellationToken ct = default)
    {
        var store = await stores.GetAsync(storeId, ct);
        if (store is null) return ServiceResult<IReadOnlyList<StoreUserDto>>.NotFound(ServiceResultHttp.StoreNotFound);
        return ServiceResult<IReadOnlyList<StoreUserDto>>.Ok(await users.ListStoreUsersAsync(store.StoreId, ct));
    }

    public async Task<ServiceResult<StoreUserDto>> CreateAsync(Guid storeId, CreateStoreUserRequest request, CancellationToken ct = default)
    {
        var store = await stores.GetAsync(storeId, ct);
        if (store is null) return ServiceResult<StoreUserDto>.NotFound(ServiceResultHttp.StoreNotFound);
        if (CatalogInputValidation.ValidateStoreUser(request) is { } err) return ServiceResult<StoreUserDto>.Invalid(err);
        if (await users.UsernameExistsAsync(request.Username.Trim(), ct)) return ServiceResult<StoreUserDto>.Conflict("Este usuário já existe.");

        var created = await users.CreateAsync(request with { StoreId = store.StoreId }, ct);
        return ServiceResult<StoreUserDto>.Created(created, $"/api/v1/admin/platform-stores/{storeId}/users/{created.Id}");
    }

    public async Task<ServiceResult<object>> ResetPasswordAsync(Guid storeId, int userId, string? password, CancellationToken ct = default)
    {
        var owned = await EnsureUserOfStoreAsync(storeId, userId, ct);
        if (!owned.Succeeded) return owned.As<object>();
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            return ServiceResult<object>.Invalid($"Senha muito curta (mín. {MinPasswordLength} caracteres).");
        return await users.ResetPasswordAsync(userId, password, ct)
            ? ServiceResult<object>.Ok(new { ok = true })
            : ServiceResult<object>.NotFound(UserNotFound);
    }

    public async Task<ServiceResult<bool>> DeleteAsync(Guid storeId, int userId, CancellationToken ct = default)
    {
        var owned = await EnsureUserOfStoreAsync(storeId, userId, ct);
        if (!owned.Succeeded) return owned;
        return await users.DeleteAsync(userId, ct) ? ServiceResult<bool>.NoContent() : ServiceResult<bool>.NotFound(UserNotFound);
    }

    /// <summary>O usuário precisa ser desta loja (não permite agir sobre usuário de outra loja pelo id).</summary>
    private async Task<ServiceResult<bool>> EnsureUserOfStoreAsync(Guid storeId, int userId, CancellationToken ct)
    {
        var store = await stores.GetAsync(storeId, ct);
        if (store is null) return ServiceResult<bool>.NotFound(ServiceResultHttp.StoreNotFound);
        return (await users.ListStoreUsersAsync(store.StoreId, ct)).Any(u => u.Id == userId)
            ? ServiceResult<bool>.Ok(true)
            : ServiceResult<bool>.NotFound(UserNotFoundInStore);
    }
}
