using System.Security.Cryptography;
using System.Text;
using BudgetTracker.Core.Domain.Repository;
using BudgetTracker.Core.Domain.UnitOfWork;
using BudgetTracker.Core.Domain.Utils;
using BudgetTracker.Core.Infrastructure.Repository;
using BudgetTracker.Core.Infrastructure.Services;

namespace BudgetTracker.Application.Service;

/// <summary>
/// Exclusão de conta confirmada por um código enviado ao e-mail da conta. Funciona também para
/// contas criadas pelo Google, que não têm senha.
/// </summary>
public sealed class AccountDeletionService(
    IAccountDeletionRepository deletions,
    IAccountRepository accounts,
    IEmailService email,
    IPasswordHelper codes,
    IUnitOfWork unitOfWork,
    AuthAttemptTracker attempts)
{
    public const string InvalidCodeMessage = "invalid or expired code";
    private const int MaxAttempts = 5;
    private const int MaxRequestsPerHour = 3;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    public async Task RequestAsync(long accountId)
    {
        var account = await accounts.GetByIdAsync(accountId)
            ?? throw new UnauthorizedAccessException("account not found");

        // Evita encher a caixa de e-mail de alguém com pedidos seguidos.
        if (!attempts.TryRegisterAttempt($"account-deletion:{accountId}", MaxRequestsPerHour, TimeSpan.FromHours(1)))
            throw new ArgumentException("too many requests, try again later");

        var code = codes.GenerateVerificationCode();
        await deletions.SaveRequestAsync(accountId, Hash(code), DateTimeOffset.UtcNow.Add(CodeLifetime));
        await email.SendAccountDeletionCodeAsync(account.Email, code);
    }

    public async Task ConfirmAsync(long accountId, string? code)
    {
        var request = await deletions.GetRequestAsync(accountId);

        var valid = request is not null
            && request.Attempts < MaxAttempts
            && request.ExpiresAt > DateTime.UtcNow
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(request.CodeHash), Encoding.UTF8.GetBytes(Hash(code ?? string.Empty)));

        if (!valid)
        {
            if (request is not null) await deletions.RegisterFailedAttemptAsync(accountId);
            throw new ArgumentException(InvalidCodeMessage);
        }

        try
        {
            unitOfWork.BeginTransaction();
            await deletions.DeleteAccountAsync(accountId);
            unitOfWork.Commit();
        }
        catch
        {
            unitOfWork.Rollback();
            throw;
        }
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}
