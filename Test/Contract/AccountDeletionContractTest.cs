using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetTracker.Application.Service;
using Test.Integration;

namespace Test.Contract;

/// <summary>
/// Exclusão de conta (exigida pela Play Store e pela App Store): um código enviado por e-mail
/// confirma o pedido, e então tudo da conta é apagado, e só dela.
/// </summary>
[TestFixture]
public class AccountDeletionContractTest : DatabaseTest
{
    private const string Email = "b@example.test";
    private const string Password = "Senha-de-teste-1";

    private ApiFactory _factory = null!;

    [SetUp]
    public async Task StartApi()
    {
        var hash = new PasswordHasherService().Hash(Password);
        await ExecuteAsync($"UPDATE account SET password = '{hash}', emailverified = true");
        _factory = new ApiFactory(Configuration["ConnectionStrings:BudgetTracker"]!);
    }

    [TearDown]
    public void StopApi() => _factory?.Dispose();

    [Test]
    public async Task RequestAndConfirm_DeletesEverythingOfTheAccount_AndNothingElse()
    {
        var other = await SignedInAsync("Pessoa@Example.com");
        await CreateContactAsync(other, "Contato da outra conta");
        var client = await SignedInAsync(Email);
        await CreateContactAsync(client, "Mercado");
        await PostOkAsync(client, "/api/Transaction/Create", new
        {
            transactionName = "Feira", description = "", category = "ALIMENTACAO", subCategory = "Mercado", amount = 50,
            type = "Expense", paid = true, recurrence = "NONE", contactName = "Mercado",
        });
        var now = BudgetTracker.Core.Domain.Utils.AppClock.Now;
        await PostOkAsync(client, "/api/BudgetLimit/Create", new { month = now.Month, year = now.Year, categoryName = "ALIMENTACAO", limitAmount = 100 });
        await PostOkAsync(client, "/api/Stock/Create", new { ticker = "PETR4", title = "Petrobras", price = 20, quantity = 1, isStock = true });
        var accountId = await ScalarAsync<long>($"SELECT id FROM account WHERE email = '{Email}'");

        await PostOkAsync(client, "/api/Account/RequestDeletion", new { });
        var code = _factory.Email.DeletionCodes.Single(c => c.Email == Email).Code;
        await PostOkAsync(client, "/api/Account/ConfirmDeletion", new { code });

        foreach (var table in new[] { "account WHERE id", "contact WHERE accountid", "address WHERE accountid", "transactions WHERE accountid",
                     "subcategory WHERE accountid", "budgetlimit WHERE accountid", "stock WHERE accountid", "session WHERE accountid" })
            Assert.That(await CountAsync($"{table} = {accountId}"), Is.Zero, table);
        Assert.That(await CountAsync("contact WHERE name = 'Contato da outra conta'"), Is.EqualTo(1));

        var signIn = await _factory.CreateClient().PostAsJsonAsync("/api/Auth/SignIn", new { email = Email, password = Password });
        Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task WrongCode_KeepsTheAccount_AndTooManyTriesBlockEvenTheRightOne()
    {
        var client = await SignedInAsync(Email);
        await PostOkAsync(client, "/api/Account/RequestDeletion", new { });
        var code = _factory.Email.DeletionCodes.Single().Code;
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
            Assert.That((await client.PostAsJsonAsync("/api/Account/ConfirmDeletion", new { code = wrong })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        Assert.That((await client.PostAsJsonAsync("/api/Account/ConfirmDeletion", new { code })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await CountAsync($"account WHERE email = '{Email}'"), Is.EqualTo(1));
    }

    [Test]
    public async Task ExpiredCode_OrNoRequest_IsRefused()
    {
        var client = await SignedInAsync(Email);
        Assert.That((await client.PostAsJsonAsync("/api/Account/ConfirmDeletion", new { code = "123456" })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        await PostOkAsync(client, "/api/Account/RequestDeletion", new { });
        await ExecuteAsync("UPDATE accountdeletion SET expiresat = now() - interval '1 minute'");
        var code = _factory.Email.DeletionCodes.Single().Code;

        Assert.That((await client.PostAsJsonAsync("/api/Account/ConfirmDeletion", new { code })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await CountAsync($"account WHERE email = '{Email}'"), Is.EqualTo(1));
    }

    [Test]
    public async Task DeletionRoutes_RequireSignIn()
    {
        var anonymous = _factory.CreateClient();

        Assert.That((await anonymous.PostAsJsonAsync("/api/Account/RequestDeletion", new { })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await anonymous.PostAsJsonAsync("/api/Account/ConfirmDeletion", new { code = "123456" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    private async Task<HttpClient> SignedInAsync(string email)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/Auth/SignIn", new { email, password = Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var tokens = (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!;
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["accessToken"]);
        return client;
    }

    private static Task CreateContactAsync(HttpClient client, string name) => PostOkAsync(client, "/api/Contact/Create", new
    {
        name, email = "c@example.test", phone = "1", document = "1", typeContact = "PERSONAL",
        street = "s", city = "c", state = "s", zipCode = "z", country = "BR",
    });

    private static async Task PostOkAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{path}: {await response.Content.ReadAsStringAsync()}");
    }
}
