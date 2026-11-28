using BudgetTracker.Application.Service;
using BudgetTracker.Core.Domain.Entities;
using BudgetTracker.Core.Domain.Enum;
using BudgetTracker.Core.Domain.Dtos.Request.Transaction;
using BudgetTracker.Core.Domain.Repository;
using BudgetTracker.Core.Domain.UnitOfWork;
using BudgetTracker.Core.Domain.Utils;
using BudgetTracker.Core.Infrastructure.Repository;
using Moq;

namespace Test.Application;

/// <summary>
/// Locks the competence-month semantics: a transaction's financial month lives in
/// <see cref="Transactions.CompetenceDate"/>, never in the audit timestamp <c>CreatedAt</c>.
/// </summary>
[TestFixture]
public class TransactionsAppServiceCompetenceTests
{
    private const long AccountId = 1;
    private const int ContactId = 10;
    private const int SubCategoryId = 5;

    private Mock<ITransactionsRepository> _transactionRepository = null!;
    private Mock<ICategoryRepository> _categoryRepository = null!;
    private Mock<IContactRepository> _contactRepository = null!;
    private Mock<ISubCategoryRepository> _subCategoryRepository = null!;
    private Mock<IAccountRepository> _accountRepository = null!;
    private Mock<IUnitOfWork> _unitOfWork = null!;
    private List<Transactions> _saved = null!;
    private TransactionsAppService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _transactionRepository = new Mock<ITransactionsRepository>();
        _categoryRepository = new Mock<ICategoryRepository>();
        _contactRepository = new Mock<IContactRepository>();
        _subCategoryRepository = new Mock<ISubCategoryRepository>();
        _accountRepository = new Mock<IAccountRepository>();
        _unitOfWork = new Mock<IUnitOfWork>();

        _contactRepository
            .Setup(r => r.GetByNameAsync(AccountId, It.IsAny<string>()))
            .ReturnsAsync(new Contact { Id = ContactId, Name = "Mercado", AccountId = AccountId });

        _categoryRepository
            .Setup(r => r.GetByNameAsync(It.IsAny<string>()))
            .ReturnsAsync(new Category { Id = 2, Name = "Alimentação" });

        _subCategoryRepository
            .Setup(r => r.GetByNameAsync(AccountId, It.IsAny<string>(), It.IsAny<long?>()))
            .ReturnsAsync(new SubCategory { Id = SubCategoryId, Name = "Sub", AccountId = AccountId, IsActive = true });

        _saved = new List<Transactions>();
        _transactionRepository
            .Setup(r => r.AddAsync(It.IsAny<Transactions>()))
            .ReturnsAsync((Transactions t) =>
            {
                _saved.Add(t);
                return t;
            });

        _service = new TransactionsAppService(
            _transactionRepository.Object,
            _categoryRepository.Object,
            _contactRepository.Object,
            _subCategoryRepository.Object,
            _accountRepository.Object,
            _unitOfWork.Object);
    }

    private static CreateTrasactionRequest Request(Recurrence recurrence, int? installments = null, int? dayOfInstallment = null) => new()
    {
        Amount = 100m,
        TransactionName = "Compra",
        Description = "Teste",
        CategoryName = "Lazer",
        SubCategoryName = "Sub",
        ContactName = "Mercado",
        TypeTransaction = TypeTransactions.EXPENSE,
        Paid = false,
        Recurrence = recurrence,
        NumberOfInstallment = installments,
        DateOfInstallment = dayOfInstallment,
    };

    [Test]
    public async Task Dado_RecorrenciaNONE_Quando_Criar_Entao_CompetenceDate_EhMesAtual()
    {
        var expected = AppClock.Now;

        await _service.CreateAsync(AccountId, Request(Recurrence.NONE));

        var transaction = _saved.Single();
        Assert.Multiple(() =>
        {
            Assert.That(transaction.CompetenceDate.Month, Is.EqualTo(expected.Month));
            Assert.That(transaction.CompetenceDate.Year, Is.EqualTo(expected.Year));
        });
    }

    [Test]
    public async Task Dado_RecorrenciaOCCASIONALLY_Quando_Criar_Entao_CompetenceDate_EhProximoMes()
    {
        var expected = AppClock.Now.AddMonths(1);

        await _service.CreateAsync(AccountId, Request(Recurrence.OCCASIONALLY));

        var transaction = _saved.Single();
        Assert.Multiple(() =>
        {
            Assert.That(transaction.CompetenceDate.Month, Is.EqualTo(expected.Month));
            Assert.That(transaction.CompetenceDate.Year, Is.EqualTo(expected.Year));
        });
    }

    [Test]
    public async Task Dado_QualquerRecorrencia_Quando_Criar_Entao_CreatedAt_NaoEhTocadoPeloServico()
    {
        await _service.CreateAsync(AccountId, Request(Recurrence.OCCASIONALLY));

        // CreatedAt é audit-only e agora é definido pelo banco (NOW() no INSERT),
        // nunca pelo serviço — nem mesmo para OCCASIONALLY.
        Assert.That(_saved.Single().CreatedAt, Is.EqualTo(default(DateTime)));
    }

    [Test]
    public async Task Dado_Parcelas_Quando_Criar_Entao_CompetenceDate_AcompanhaDataDaParcela()
    {
        await _service.CreateAsync(AccountId, Request(Recurrence.MONTHLY, installments: 3, dayOfInstallment: 5));

        Assert.That(_saved, Has.Count.EqualTo(3));
        foreach (var transaction in _saved)
        {
            // Installments anchor on DateOfInstallment; competence must match it.
            Assert.That(transaction.CompetenceDate, Is.EqualTo(transaction.DateOfInstallment));
        }
    }

    [TestCase(31)]
    [TestCase(null)]
    public async Task Dado_DiaInexistenteNoMesOuNaoInformado_Quando_Parcelar_Entao_UsaDataValida(int? day)
    {
        var today = AppClock.Now;

        await _service.CreateAsync(AccountId, Request(Recurrence.NONE, installments: 12, dayOfInstallment: day));

        Assert.That(_saved, Has.Count.EqualTo(12));
        for (var i = 0; i < _saved.Count; i++)
        {
            var month = new DateTime(today.Year, today.Month, 1).AddMonths(i + 1);
            var expected = Math.Min(day ?? today.Day, DateTime.DaysInMonth(month.Year, month.Month));
            Assert.That(_saved[i].CompetenceDate, Is.EqualTo(new DateTime(month.Year, month.Month, expected)));
        }
    }

    [Test]
    public void Dado_NoiteDoUltimoDiaDoMes_Quando_Converter_Entao_ContinuaNoMesmoMes()
    {
        // 01:30 UTC de 1º de novembro ainda é 31 de outubro às 22:30 no Brasil.
        var local = AppClock.ToLocal(new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Utc));

        Assert.That(local, Is.EqualTo(new DateTime(2026, 10, 31, 22, 30, 0)));
    }

    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task Dado_EscolhaDaPrimeiraParcela_Quando_Parcelar_Entao_ComecaNoMesEscolhido(bool currentMonth, int offset)
    {
        var today = AppClock.Now;
        var request = Request(Recurrence.NONE, installments: 3, dayOfInstallment: 31);
        request.FirstInstallmentInCurrentMonth = currentMonth;

        await _service.CreateAsync(AccountId, request);

        for (var i = 0; i < 3; i++)
        {
            var month = new DateTime(today.Year, today.Month, 1).AddMonths(offset + i);
            Assert.That(_saved[i].CompetenceDate, Is.EqualTo(new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month))));
            Assert.That(_saved[i].QuantityInstallment, Is.EqualTo($"{i + 1}/3"));
        }
    }

    // App ou front antigo não manda o campo: continua começando no mês seguinte.
    [TestCase("{}", false)]
    [TestCase("{\"firstInstallmentInCurrentMonth\":true}", true)]
    public void Dado_CorpoDaRequisicao_Quando_Ler_Entao_RespeitaACompatibilidade(string json, bool expected)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<CreateTrasactionRequest>(json)!;

        Assert.That(request.FirstInstallmentInCurrentMonth, Is.EqualTo(expected));
    }

    [Test]
    public async Task Dado_ParcelasComOCCASIONALLY_Quando_Criar_Entao_PushNaoSeAplica()
    {
        // Installments ignore the OCCASIONALLY push: first installment is next month
        // (AddMonths(1) from the installment loop), NOT two months out.
        var firstInstallment = new DateTime(AppClock.Now.Year, AppClock.Now.Month, 5).AddMonths(1);

        await _service.CreateAsync(AccountId, Request(Recurrence.OCCASIONALLY, installments: 2, dayOfInstallment: 5));

        var first = _saved.First();
        Assert.Multiple(() =>
        {
            Assert.That(first.CompetenceDate.Month, Is.EqualTo(firstInstallment.Month));
            Assert.That(first.CompetenceDate.Year, Is.EqualTo(firstInstallment.Year));
        });
    }
}
