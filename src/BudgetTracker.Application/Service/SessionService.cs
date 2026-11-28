using System.Security.Cryptography;
using System.Text;
using BudgetTracker.Core.Domain.Utils;
using BudgetTracker.Core.Infrastructure.Repository;
using Microsoft.Extensions.Configuration;

namespace BudgetTracker.Application.Service;

/// <summary>
/// Cria, renova e encerra sessões de login. O token de renovação só existe em claro para o cliente;
/// no banco fica o hash.
/// </summary>
public sealed class SessionService(ISessionRepository sessions, IPasswordHelper tokens, IConfiguration configuration)
{
    /// <summary>Claim do token de acesso que identifica a sessão.</summary>
    public const string SessionClaim = "session_id";

    public sealed record Issued(long SessionId, string RefreshToken);

    public async Task<Issued> StartAsync(long accountId)
    {
        var refreshToken = tokens.GenerateRefreshToken();
        var sessionId = await sessions.CreateAsync(accountId, Hash(refreshToken), ExpiresAt());
        return new Issued(sessionId, refreshToken);
    }

    /// <summary>
    /// Troca o token. Um token inválido, vencido ou já usado encerra a sessão inteira: quem tem um
    /// token antigo pode tê-lo roubado.
    /// </summary>
    public async Task<Issued?> RotateAsync(long accountId, long sessionId, string refreshToken)
    {
        var renewed = tokens.GenerateRefreshToken();

        if (await sessions.RotateAsync(sessionId, accountId, Hash(refreshToken), Hash(renewed), ExpiresAt()))
            return new Issued(sessionId, renewed);

        await sessions.EndAsync(sessionId, accountId);
        return null;
    }

    public Task EndAsync(long accountId, long sessionId) => sessions.EndAsync(sessionId, accountId);

    public Task EndAllAsync(long accountId) => sessions.EndAllAsync(accountId);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private DateTimeOffset ExpiresAt() =>
        DateTimeOffset.UtcNow.AddMinutes(configuration.GetValue<int>("Jwt:RefreshTokenExpirationMinutes"));
}
