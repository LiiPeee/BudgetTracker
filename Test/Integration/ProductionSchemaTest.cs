using BudgetTracker.Core.Domain.Models.Request.Contact;
using BudgetTracker.Application.Service;
using BudgetTracker.Core.Domain.Dtos.Request.Transaction;
using BudgetTracker.Core.Domain.Enum;
using BudgetTracker.Core.Domain.Models.Request.Account;
using BudgetTracker.Core.Domain.Models.Request.Stock;
using BudgetTracker.Core.Domain.Utils;
using BudgetTracker.Core.Infrastructure.Services;
using BudgetTracker.Infrastructure.Persistence.Repository;
using Google.Apis.Auth;
using Microsoft.Extensions.Configuration;
using Moq;
using Npgsql;

namespace Test.Integration;

/// <summary>Regras do banco que já contradisseram o app (ver 0002_fix_constraints.sql).</summary>
[TestFixture]
public class ProductionSchemaTest : DatabaseTest
{
    [Test]
    public async Task GoogleSignIn_CreatesAnAccountWithoutPassword()
    {
        using var session = new DbSession(Configuration);
        var service = new GoogleStubAuthService(session, Configuration);

        var tokens = await service.SignInGoogleAsync(new GoogleLoginRequestDto("token"));

        Assert.That(tokens?.AccessToken, Is.Not.Empty);
    }

    [Test]
    public async Task Subcategory_NameCanRepeat_AcrossAccountsAndCategories()
    {
        foreach (var account in new[] { AccountId, OtherAccountId })
            await CreateContactAsync(account);

        await CreateTransactionAsync(1, "MORADIA");
        await CreateTransactionAsync(2, "MORADIA");
        await CreateTransactionAsync(1, "ALIMENTACAO");
        await CreateTransactionAsync(1, "MORADIA");

        Assert.That(await CountAsync("subcategory WHERE name = 'Geral'"), Is.EqualTo(3), "uma por conta e categoria");
    }

    [Test]
    public async Task FixedIncome_AcceptsASecondDeposit_ButAStockKeepsOnePosition()
    {
        await BuyAsync("CDB-X", isStock: false);
        await BuyAsync("CDB-X", isStock: false);
        await BuyAsync("PETR4", isStock: true);
        await BuyAsync("PETR4", isStock: true);

        Assert.That(await CountAsync("stock WHERE ticker = 'CDB-X'"), Is.EqualTo(2));
        Assert.That(await CountAsync("stock WHERE ticker = 'PETR4' AND quantity = 2"), Is.EqualTo(1));

        // O banco continua impedindo duas posições da mesma ação.
        Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            "INSERT INTO stock(accountid, ticker, title, pricebuyed, isstock) VALUES (1, 'PETR4', 't', 1, true)"));
    }

    private async Task CreateContactAsync(long accountId)
    {
        using var session = new DbSession(Configuration);
        await new ContactAppService(new ContactRepository(session), new AddressRepository(session), new UnitOfWork(session))
            .CreateAsync(accountId, new CreateContactRequest
            {
                Name = "Contato", Email = "c@example.test", Phone = "1", Document = "1", TypeContact = TypeContact.PERSONAL,
                Street = "s", City = "c", State = "s", ZipCode = "z", Country = "BR",
            });
    }

    private async Task CreateTransactionAsync(long accountId, string category)
    {
        using var session = new DbSession(Configuration);
        var service = new TransactionsAppService(new TransactionsRepository(session), new CategoryRepository(session),
            new ContactRepository(session), new SubCategoryRepository(session), new AccountRepository(session), new UnitOfWork(session));

        await service.CreateAsync(accountId, new CreateTrasactionRequest
        {
            Amount = 10, TransactionName = "Compra", Description = "", CategoryName = category, SubCategoryName = "Geral",
            ContactName = "Contato", TypeTransaction = TypeTransactions.EXPENSE, Recurrence = Recurrence.NONE,
        });
    }

    private async Task BuyAsync(string ticker, bool isStock)
    {
        using var session = new DbSession(Configuration);
        var market = new Mock<IStockMarketService>();
        market.Setup(m => m.GetStockByTickerAsync(It.IsAny<List<string>>())).ReturnsAsync([]);

        await new StockAppService(new StockRepository(session), market.Object, new UnitOfWork(session))
            .CreateAsync(1, new CreateStockRequest { Ticker = ticker, Title = "Titulo", Price = 10, Quantity = 1, IsStock = isStock });
    }

    // Só a validação do token com o Google é substituída; o resto é o caminho real.
    private sealed class GoogleStubAuthService(DbSession session, IConfiguration configuration) : AuthenticationAppService(
        new AccountRepository(session), new ResetPasswordRepository(session), RefreshTokens(), new PasswordHasherService(),
        Mock.Of<IEmailService>(), new UnitOfWork(session), configuration, new AuthAttemptTracker(),
        new SessionService(new SessionRepository(session), RefreshTokens(), configuration))
    {
        private static IPasswordHelper RefreshTokens()
        {
            var helper = new Mock<IPasswordHelper>();
            helper.Setup(h => h.GenerateRefreshToken()).Returns("refresh");
            return helper.Object;
        }

        protected override Task<GoogleJsonWebSignature.Payload> ValidateGoogleTokenAsync(string idToken) =>
            Task.FromResult(new GoogleJsonWebSignature.Payload
            {
                Email = "novo@example.test", EmailVerified = true, GivenName = "Nome", FamilyName = "Sobrenome",
            });
    }
}
