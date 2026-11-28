using System.Security.Claims;

namespace BudgetTracker.WebApi.Services;

public interface IExpiredTokenValidator
{
    long? GetAccountIdFromExpiredToken(string? authorizationHeader);

    /// <summary>Conta e sessão do token, mesmo vencido. A sessão é nula em tokens anteriores às sessões.</summary>
    (long AccountId, long? SessionId)? ReadExpiredToken(string? authorizationHeader);
}
