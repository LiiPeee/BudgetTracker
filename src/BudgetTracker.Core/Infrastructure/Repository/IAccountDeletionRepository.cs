namespace BudgetTracker.Core.Infrastructure.Repository;

/// <summary>ExpiresAt vem do banco em UTC.</summary>
public sealed record AccountDeletionRequest(string CodeHash, DateTime ExpiresAt, int Attempts);

/// <summary>Pedidos de exclusão de conta e a exclusão em si.</summary>
public interface IAccountDeletionRepository
{
    /// <summary>Cria ou substitui o pedido da conta, zerando as tentativas.</summary>
    Task SaveRequestAsync(long accountId, string codeHash, DateTimeOffset expiresAt);

    Task<AccountDeletionRequest?> GetRequestAsync(long accountId);

    Task RegisterFailedAttemptAsync(long accountId);

    /// <summary>Apaga a conta e todos os dados dela. Deve rodar dentro de uma transação.</summary>
    Task DeleteAccountAsync(long accountId);
}
