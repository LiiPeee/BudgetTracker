using BudgetTracker.Core.Infrastructure.Repository;
using Dapper;

namespace BudgetTracker.Infrastructure.Persistence.Repository;

public class SessionRepository(DbSession db) : ISessionRepository
{
    public async Task<long> CreateAsync(long accountId, string tokenHash, DateTimeOffset expiresAt)
    {
        await db.OpenAsync();
        return await db._connection.ExecuteScalarAsync<long>(
            "INSERT INTO session (accountid, tokenhash, expiresat) VALUES (@accountId, @tokenHash, @expiresAt) RETURNING id",
            new { accountId, tokenHash, expiresAt }, db._transaction);
    }

    public async Task<bool> RotateAsync(long sessionId, long accountId, string currentHash, string newHash, DateTimeOffset expiresAt)
    {
        await db.OpenAsync();
        var rows = await db._connection.ExecuteAsync("""
            UPDATE session SET tokenhash = @newHash, expiresat = @expiresAt, updatedat = now()
            WHERE id = @sessionId AND accountid = @accountId AND tokenhash = @currentHash
              AND revokedat IS NULL AND expiresat > now()
            """, new { sessionId, accountId, currentHash, newHash, expiresAt }, db._transaction);
        return rows == 1;
    }

    public async Task EndAsync(long sessionId, long accountId)
    {
        await db.OpenAsync();
        await db._connection.ExecuteAsync(
            "UPDATE session SET revokedat = now() WHERE id = @sessionId AND accountid = @accountId AND revokedat IS NULL",
            new { sessionId, accountId }, db._transaction);
    }

    public async Task EndAllAsync(long accountId)
    {
        await db.OpenAsync();
        await db._connection.ExecuteAsync(
            "UPDATE session SET revokedat = now() WHERE accountid = @accountId AND revokedat IS NULL",
            new { accountId }, db._transaction);
    }
}
