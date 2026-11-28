namespace BudgetTracker.Core.Infrastructure.Repository;

/// <summary>Sessões de login, uma por aparelho. Guarda só o hash do token de renovação.</summary>
public interface ISessionRepository
{
    Task<long> CreateAsync(long accountId, string tokenHash, DateTimeOffset expiresAt);

    /// <summary>
    /// Troca o hash numa única operação, só se a sessão estiver ativa, não vencida e com o hash
    /// informado. Devolve false em qualquer outro caso.
    /// </summary>
    Task<bool> RotateAsync(long sessionId, long accountId, string currentHash, string newHash, DateTimeOffset expiresAt);

    Task EndAsync(long sessionId, long accountId);

    Task EndAllAsync(long accountId);
}
