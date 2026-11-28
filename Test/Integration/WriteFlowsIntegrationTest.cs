using BudgetTracker.Application.Service;
using BudgetTracker.Core.Domain.Dtos.Request.Transaction;
using BudgetTracker.Core.Domain.Enum;
using BudgetTracker.Core.Domain.Models.Request.BudgetLimit;
using BudgetTracker.Core.Domain.Models.Request.Contact;
using BudgetTracker.Core.Domain.Models.Request.Stock;
using BudgetTracker.Core.Domain.Models.Request.Transaction;
using BudgetTracker.Core.Infrastructure.OutPut;
using BudgetTracker.Core.Infrastructure.Services;
using BudgetTracker.Infrastructure.Persistence.Repository;
using Moq;

namespace Test.Integration;

/// <summary>Gravações e listas contra um PostgreSQL montado pelas migrações.</summary>
[TestFixture]
public class WriteFlowsIntegrationTest : DatabaseTest
{
    // Cada operação usa uma sessão nova, como cada requisição da API.
    private async Task WithContactService(Func<ContactAppService, Task> action)
    {
        using var session = new DbSession(Configuration);
        await action(new ContactAppService(new ContactRepository(session), new AddressRepository(session), new UnitOfWork(session)));
    }

    private async Task WithTransactionService(Func<TransactionsAppService, Task> action)
    {
        using var session = new DbSession(Configuration);
        await action(new TransactionsAppService(
            new TransactionsRepository(session),
            new CategoryRepository(session),
            new ContactRepository(session),
            new SubCategoryRepository(session),
            new AccountRepository(session),
            new UnitOfWork(session)));
    }

    private static CreateContactRequest NewContact(string name) => new()
    {
        Name = name, Email = "c@example.com", Phone = "1", Document = "1", TypeContact = TypeContact.PERSONAL,
        Street = "Rua A", City = "c", State = "s", ZipCode = "z", Country = "BR", IsPrimary = true,
    };

    private static CreateTrasactionRequest NewTransaction(string category) => new()
    {
        Amount = 10, TransactionName = "Compra", Description = "", CategoryName = category,
        SubCategoryName = "Geral", ContactName = "Contato", Paid = true,
        TypeTransaction = TypeTransactions.EXPENSE, Recurrence = Recurrence.NONE,
    };

    [Test]
    public async Task EditContact_KeepsCreationDate_SavesAddress_AndNeverRevivesADeletedOne()
    {
        await WithContactService(service => service.CreateAsync(AccountId, NewContact("Contato")));
        var id = await ScalarAsync<long>("SELECT Id FROM Contact");
        var createdAt = await ScalarAsync<DateTime>("SELECT CreatedAt FROM Contact");

        var edit = new ContactRequest
        {
            ContactId = id.ToString(), Name = "Contato", Email = "n@example.com", Phone = "2", Document = "2",
            TypeContact = TypeContact.BUSINESS, Street = "Rua B", City = "c", State = "s", ZipCode = "z", Country = "BR",
        };
        await WithContactService(service => service.EditContactAsync(AccountId, edit));

        Assert.That(await ScalarAsync<DateTime>("SELECT CreatedAt FROM Contact"), Is.EqualTo(createdAt));
        await WithContactService(async service =>
        {
            var listed = (await service.GetAllsync(AccountId)).Single()!;
            Assert.That((listed.Street, listed.TypeContactId), Is.EqualTo(("Rua B", 2L)));
        });
        Assert.That(await CountAsync("Address"), Is.EqualTo(1));

        Assert.ThrowsAsync<ArgumentException>(() => WithContactService(s => s.CreateAsync(AccountId, NewContact("Contato"))));

        await WithContactService(service => service.DeleteContactAsync(AccountId, id.ToString()));
        Assert.ThrowsAsync<KeyNotFoundException>(() => WithContactService(s => s.EditContactAsync(AccountId, edit)));
        Assert.That(await CountAsync("Contact WHERE IsActive"), Is.Zero);
    }

    [Test]
    public async Task Transactions_MatchCategoryIgnoringAccents_AndStayEditableAfterContactIsDeleted()
    {
        await WithContactService(service => service.CreateAsync(AccountId, NewContact("Contato")));

        foreach (var category in new[] { "Alimentação", "Bens Pessoais", "Moradia" })
            await WithTransactionService(service => service.CreateAsync(AccountId, NewTransaction(category)));

        var now = BudgetTracker.Core.Domain.Utils.AppClock.Now;
        foreach (var category in new[] { "ALIMENTACAO", "BENS_PESSOAIS", "MORADIA" })
            await WithTransactionService(async service =>
            {
                var page = await service.FilterTransactionsByCategoryAsync(AccountId, category, BudgetTracker.Core.Domain.Entities.TypeTransaction.EXPENSE, now.Month, now.Year);
                Assert.That(page.TotalRecords, Is.EqualTo(1), category);
            });

        var contactId = await ScalarAsync<long>("SELECT Id FROM Contact");
        await WithContactService(service => service.DeleteContactAsync(AccountId, contactId.ToString()));

        var transactionId = await ScalarAsync<long>("SELECT min(Id) FROM Transactions");
        await WithTransactionService(service => service.EditTransactionAsync(AccountId, transactionId, new EditTransactionRequest
        {
            Amount = 20, TransactionName = "Compra", CategoryName = "Moradia", SubCategoryName = "Geral",
            ContactName = "Contato", TypeTransaction = TypeTransactions.EXPENSE, Paid = true,
        }));
        Assert.That(await CountAsync("Transactions WHERE Amount = 20"), Is.EqualTo(1));

        Assert.ThrowsAsync<KeyNotFoundException>(() => WithTransactionService(s => s.DeleteAsync(AccountId, 999999)));
    }

    [Test]
    public async Task Lists_ShowEveryTransactionTheTotalsCount_EvenWithMissingData()
    {
        // Registros antigos podem não ter contato ou subcategoria.
        await ScalarAsync<int>(@"INSERT INTO Contact(AccountId, Name, IsActive, TypeContactId, CreatedAt) VALUES (1, 'Contato', true, 1, now());
            INSERT INTO SubCategory(Name, IsActive, CategoryId, AccountId, CreatedAt) VALUES ('Geral', true, 1, 1, now()); SELECT 1");
        await ScalarAsync<int>(@"INSERT INTO Transactions(AccountId, Amount, Name, Paid, CompetenceDate, RecurrenceId, ContactId, CategoryId, SubCategoryId, TypeTransactionId, CreatedAt, QuantityInstallment)
            VALUES (1, 1, 'completa',         false, '2026-11-05', 4, 1,    1,    1,    1, now(), '1/2'),
                   (1, 2, 'sem subcategoria', false, '2026-11-05', 4, 1,    1,    NULL, 1, now(), '1/2'),
                   (1, 4, 'sem contato',      false, '2026-11-05', 4, NULL, 1,    1,    1, now(), '1/2'),
                   (1, 8, 'outra categoria',  false, '2026-11-05', 4, 1,    2,    NULL, 1, now(), '1/2'); SELECT 1");

        await WithTransactionService(async service =>
        {
            var type = BudgetTracker.Core.Domain.Entities.TypeTransaction.EXPENSE;
            var total = await service.FilterExpenseMonthAndYearAsync(AccountId, 2026, 11);
            var lists = new[]
            {
                await service.FilterByMonthAndYearAsync(AccountId, 11, 2026),
                await service.FilterTransactionByTypeAsync(AccountId, type, 11, 2026),
                await service.FilterAllInstallmentsAsync(AccountId, 11, 2026, type),
                await service.FilterTransactionByPaidAsync(AccountId, 11, 2026, false),
            };

            Assert.That(total, Is.EqualTo(15m));
            foreach (var list in lists)
                Assert.That((list.Items.Sum(i => i.Amount), list.TotalRecords), Is.EqualTo((15m, 4)));

            // Os filtros por contato e categoria continuam trazendo só o que corresponde.
            var byContact = await service.FilterByContactAndMonth(AccountId, 2026, 11, type, 1);
            var byCategory = await service.FilterTransactionsByCategoryAsync(AccountId, "MORADIA", type, 11, 2026);
            Assert.That((byContact.TotalRecords, byContact.Items.Sum(i => i.Amount)), Is.EqualTo((3, 11m)));
            Assert.That((byCategory.TotalRecords, byCategory.Items.Sum(i => i.Amount)), Is.EqualTo((3, 7m)));
        });
    }

    // "Somente parceladas" lista o que tem parcelas, qualquer que seja a recorrência escolhida.
    [Test]
    public async Task InstallmentsFilter_ListsInstallmentPurchases_NotMonthlyRecurrences()
    {
        await WithContactService(service => service.CreateAsync(AccountId, NewContact("Contato")));
        var installments = NewTransaction("MORADIA");
        installments.TransactionName = "Parcelada";
        installments.NumberOfInstallment = 2;
        installments.DateOfInstallment = 10;
        installments.FirstInstallmentInCurrentMonth = true;
        await WithTransactionService(service => service.CreateAsync(AccountId, installments));
        var monthly = NewTransaction("MORADIA");
        monthly.TransactionName = "Mensal sem parcelas";
        monthly.Recurrence = Recurrence.MONTHLY;
        await WithTransactionService(service => service.CreateAsync(AccountId, monthly));

        var now = BudgetTracker.Core.Domain.Utils.AppClock.Now;
        await WithTransactionService(async service =>
        {
            var page = await service.FilterAllInstallmentsAsync(AccountId, now.Month, now.Year, BudgetTracker.Core.Domain.Entities.TypeTransaction.EXPENSE);
            Assert.That(page.Items.Select(i => (i.Name, i.QuantityOfInstallment)), Is.EqualTo(new[] { ("Parcelada", "1/2") }));
            Assert.That(page.TotalRecords, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Budgets_RejectDuplicates_AndCountOnlyTheRequestedMonth()
    {
        async Task With(Func<BudgetLimitService, Task> action)
        {
            using var session = new DbSession(Configuration);
            await action(new BudgetLimitService(new BudgetLimitRepository(session), new UnitOfWork(session),
                new CategoryRepository(session), new TransactionsRepository(session)));
        }

        CreateBudgetLimit Budget(int month) => new() { AccountId = AccountId, CategoryName = "ALIMENTACAO", Month = month, Year = 2026, LimitAmount = 100 };

        await With(service => service.CreateAsync(Budget(6)));
        await With(service => service.CreateAsync(Budget(7)));
        Assert.ThrowsAsync<ArgumentException>(() => With(s => s.CreateAsync(Budget(6))));

        await With(async service =>
        {
            var page = await service.GetByAccountIdAsync(6, 2026, AccountId);
            Assert.That((page.Items.Count(), page.TotalRecords), Is.EqualTo((1, 1)));
        });
    }

    [Test]
    public async Task Stocks_QuoteTheFirstBuy_AccumulateShares_AndKeepEachFixedIncomeDeposit()
    {
        var market = new Mock<IStockMarketService>();
        market.Setup(m => m.GetStockByTickerAsync(It.IsAny<List<string>>()))
            .ReturnsAsync([new StockMarketResponse { Ticker = "PETR4", PriceMarket = 30 }]);

        async Task Buy(string ticker, bool isStock, decimal price = 20)
        {
            using var session = new DbSession(Configuration);
            await new StockAppService(new StockRepository(session), market.Object, new UnitOfWork(session))
                .CreateAsync(AccountId, new CreateStockRequest { Ticker = ticker, Title = "Titulo", Price = price, Quantity = 1, IsStock = isStock });
        }

        await Buy("petr4", true);
        Assert.That(await ScalarAsync<decimal>("SELECT PriceMarket FROM Stock"), Is.EqualTo(30m));
        var createdAt = await ScalarAsync<DateTime>("SELECT CreatedAt FROM Stock");

        market.Setup(m => m.GetStockByTickerAsync(It.IsAny<List<string>>())).ReturnsAsync([]);
        await Buy("PETR4", true);
        Assert.That(await CountAsync("Stock WHERE Quantity = 2 AND PriceMarket = 30"), Is.EqualTo(1), "compra sem cotação não se perde");
        Assert.That(await ScalarAsync<DateTime>("SELECT CreatedAt FROM Stock"), Is.EqualTo(createdAt));

        await Buy("CDB-X", false);
        await Buy("CDB-X", false);
        Assert.That(await CountAsync("Stock WHERE NOT IsStock"), Is.EqualTo(2));

        Assert.ThrowsAsync<ArgumentException>(() => Buy("NEG", true, -1));
    }

    [Test]
    public async Task Login_FindsTheAccountIgnoringEmailCase()
    {
        using var session = new DbSession(Configuration);

        Assert.That(await new AccountRepository(session).GetByEmailAsync("pessoa@example.com"), Is.Not.Null);
    }

    [Test]
    public async Task CreateContact_CreateTransaction_AndDeleteIt()
    {
        await WithContactService(service => service.CreateAsync(AccountId, new CreateContactRequest
        {
            Name = "Contato", Email = "c@example.com", Phone = "1", Document = "1", TypeContact = TypeContact.PERSONAL,
            Street = "s", City = "c", State = "s", ZipCode = "z", Country = "BR", IsPrimary = true,
        }));
        Assert.That(await CountAsync("Contact"), Is.EqualTo(1));

        long id = 0;
        await WithTransactionService(async service =>
        {
            var created = await service.CreateAsync(AccountId, new CreateTrasactionRequest
            {
                Amount = 10, TransactionName = "Aluguel", Description = "casa", CategoryName = "MORADIA",
                SubCategoryName = "Aluguel", ContactName = "Contato", Paid = true,
                TypeTransaction = TypeTransactions.EXPENSE, Recurrence = Recurrence.NONE,
            });
            id = created.Single().Id;
        });
        Assert.That(await CountAsync("Transactions WHERE Paid"), Is.EqualTo(1));

        await WithTransactionService(service => service.DeleteAsync(AccountId, id));
        Assert.That(await CountAsync("Transactions"), Is.Zero);
    }
}
