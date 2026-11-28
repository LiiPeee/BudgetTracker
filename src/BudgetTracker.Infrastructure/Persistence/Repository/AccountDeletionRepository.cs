using BudgetTracker.Core.Infrastructure.Repository;
using Dapper;

namespace BudgetTracker.Infrastructure.Persistence.Repository;

public class AccountDeletionRepository(DbSession db) : IAccountDeletionRepository
{
    public async Task SaveRequestAsync(long accountId, string codeHash, DateTimeOffset expiresAt)
    {
        await db.OpenAsync();
        await db._connection.ExecuteAsync("""
            INSERT INTO accountdeletion (accountid, codehash, expiresat) VALUES (@accountId, @codeHash, @expiresAt)
            ON CONFLICT (accountid) DO UPDATE
                SET codehash = EXCLUDED.codehash, expiresat = EXCLUDED.expiresat, attempts = 0, createdat = now()
            """, new { accountId, codeHash, expiresAt }, db._transaction);
    }

    public async Task<AccountDeletionRequest?> GetRequestAsync(long accountId)
    {
        await db.OpenAsync();
        return await db._connection.QuerySingleOrDefaultAsync<AccountDeletionRequest>(
            "SELECT codehash AS CodeHash, expiresat AS ExpiresAt, attempts AS Attempts FROM accountdeletion WHERE accountid = @accountId",
            new { accountId }, db._transaction);
    }

    public async Task RegisterFailedAttemptAsync(long accountId)
    {
        await db.OpenAsync();
        await db._connection.ExecuteAsync(
            "UPDATE accountdeletion SET attempts = attempts + 1 WHERE accountid = @accountId",
            new { accountId }, db._transaction);
    }

    public async Task DeleteAccountAsync(long accountId)
    {
        await db.OpenAsync();
        // Apaga tabela por tabela em vez de contar com ON DELETE CASCADE: o banco de produção nasceu
        // antes das migrações e pode não ter as mesmas chaves estrangeiras do baseline.
        await db._connection.ExecuteAsync("""
            DELETE FROM transactions WHERE accountid = @accountId;
            DELETE FROM budgetlimit WHERE accountid = @accountId;
            DELETE FROM stock WHERE accountid = @accountId;
            DELETE FROM subcategory WHERE accountid = @accountId;
            DELETE FROM address WHERE contactid IN (SELECT id FROM contact WHERE accountid = @accountId);
            DELETE FROM contact WHERE accountid = @accountId;
            DELETE FROM resetpassword WHERE accountid = @accountId;
            DELETE FROM session WHERE accountid = @accountId;
            DELETE FROM accountdeletion WHERE accountid = @accountId;
            DELETE FROM account WHERE id = @accountId;
            """, new { accountId }, db._transaction);
    }
}
