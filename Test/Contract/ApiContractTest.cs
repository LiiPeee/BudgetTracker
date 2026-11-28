using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetTracker.Application.Service;
using BudgetTracker.Core.Infrastructure.OutPut;
using BudgetTracker.Core.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Test.Integration;

namespace Test.Contract;

/// <summary>
/// A API pelo HTTP, como o front e o app a usam: rotas, autenticação, formato das respostas e dos
/// erros. Banco real (migrações); e-mail, cotações e CDI são falsos.
/// </summary>
[TestFixture]
public class ApiContractTest : DatabaseTest
{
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
    public async Task ProtectedRoute_WithoutToken_Returns401_WithoutRedirect()
    {
        var response = await _factory.CreateClient().GetAsync("/api/Contact/GetAll");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task WrongPassword_Returns401_WithStableErrorShape()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/Auth/SignIn", new { email = "b@example.test", password = "errada" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var error = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.That((error.GetProperty("code").GetString(), error.GetProperty("message").GetString()),
            Is.EqualTo(("unauthorized", "invalid credentials")));
    }

    [Test]
    public async Task InvalidBody_Returns400_WithMessageAndDetails()
    {
        var client = await SignedInClientAsync("b@example.test");

        var response = await client.PostAsJsonAsync("/api/Transaction/Create", new { amount = 0 });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var error = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.That(error.GetProperty("message").GetString(), Is.Not.Empty);
        Assert.That(error.GetProperty("details").GetArrayLength(), Is.GreaterThan(0));
    }

    [Test]
    public async Task SignUp_VerifyCode_SignIn_Refresh_AndLogOut()
    {
        var client = _factory.CreateClient();
        var signUp = await client.PostAsJsonAsync("/api/Auth/SignUp",
            new { firstName = "Nova", lastName = "Conta", email = "nova@example.test", password = Password });
        Assert.That(signUp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var (_, id, code) = _factory.Email.Codes.Single();
        Assert.That((await client.PostAsJsonAsync("/api/Auth/VerifyToken", new { id, token = code })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var tokens = await SignInAsync(client, "nova@example.test");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        Assert.That((await client.GetAsync("/api/Contact/GetAll")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // A renovação devolve um novo par e invalida o anterior.
        var refreshed = await client.PostAsJsonAsync("/api/Auth/RefreshToken", new { refreshToken = tokens.RefreshToken });
        Assert.That(refreshed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var renewed = (await refreshed.Content.ReadFromJsonAsync<Tokens>())!;
        Assert.That(renewed.RefreshToken, Is.Not.EqualTo(tokens.RefreshToken));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", renewed.AccessToken);
        Assert.That((await client.PostAsync("/api/Auth/LogOut", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var afterLogOut = await client.PostAsJsonAsync("/api/Auth/RefreshToken", new { refreshToken = renewed.RefreshToken });
        Assert.That(afterLogOut.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task EveryController_AnswersInTheFormatTheFrontEndReads()
    {
        var client = await SignedInClientAsync("b@example.test");
        var now = BudgetTracker.Core.Domain.Utils.AppClock.Now;

        await PostOkAsync(client, "/api/Contact/Create", new
        {
            name = "Mercado", email = "m@example.test", phone = "1", document = "1", typeContact = "BUSINESS",
            street = "Rua A", city = "SP", state = "SP", zipCode = "01000000", country = "BR", isPrimary = true,
        });
        var contact = (await GetJsonAsync(client, "/api/Contact/GetAll"))[0];
        Assert.That((contact.GetProperty("typeContactId").GetInt64(), contact.GetProperty("street").GetString()), Is.EqualTo((2L, "Rua A")));

        await PostOkAsync(client, "/api/Transaction/Create", new
        {
            transactionName = "Feira", description = "", category = "Alimentação", subCategory = "Mercado", amount = 50,
            type = "Expense", paid = true, recurrence = "NONE", contactName = "Mercado",
        });
        var page = await GetJsonAsync(client, $"/api/Transaction/GetByMonthAndYear?month={now.Month}&year={now.Year}&pageNumber=1");
        var transaction = page.GetProperty("items")[0];
        Assert.That(page.GetProperty("totalRecords").GetInt32(), Is.EqualTo(1));
        Assert.That((transaction.GetProperty("amount").GetDecimal(), transaction.GetProperty("category").GetProperty("name").GetString(),
            transaction.GetProperty("contact").GetProperty("name").GetString()), Is.EqualTo((50m, "ALIMENTACAO", "Mercado")));
        Assert.That((await GetJsonAsync(client, $"/api/Transaction/GetExpenseByMonthAndYear?month={now.Month}&year={now.Year}")).GetDecimal(), Is.EqualTo(50m));

        await PostOkAsync(client, "/api/BudgetLimit/Create", new { month = now.Month, year = now.Year, categoryName = "ALIMENTACAO", limitAmount = 100 });
        var budget = (await GetJsonAsync(client, $"/api/BudgetLimit/GetByAccountId?month={now.Month}&year={now.Year}&pageNumber=1")).GetProperty("items")[0];
        Assert.That((budget.GetProperty("spentAmount").GetDecimal(), budget.GetProperty("percentage").GetDecimal()), Is.EqualTo((50m, 50m)));

        Assert.That((await GetJsonAsync(client, "/api/Category/GetAll")).GetArrayLength(), Is.EqualTo(13));
        Assert.That((await GetJsonAsync(client, "/api/SubCategory/GetAll")).GetArrayLength(), Is.EqualTo(1));

        await PostOkAsync(client, "/api/Stock/Create", new { ticker = "PETR4", title = "Petrobras", price = 20, quantity = 2, isStock = true });
        var stock = (await GetJsonAsync(client, "/api/Stock/GetAllStock?page=1")).GetProperty("items")[0];
        Assert.That((stock.GetProperty("priceMarket").GetDecimal(), stock.GetProperty("percentage").GetString()), Is.EqualTo((30m, "50.0%")));

        var cdi = await GetJsonAsync(client, "/api/Cdi/History?from=2026-01-01&to=2026-01-31");
        Assert.That(cdi[0].GetProperty("value").GetDecimal(), Is.EqualTo(0.05m));
    }

    [Test]
    public async Task OneAccount_CannotReachAnotherAccountsData()
    {
        var owner = await SignedInClientAsync("Pessoa@Example.com");
        await PostOkAsync(owner, "/api/Contact/Create", new
        {
            name = "Privado", email = "p@example.test", phone = "1", document = "1", typeContact = "PERSONAL",
            street = "s", city = "c", state = "s", zipCode = "z", country = "BR",
        });
        await PostOkAsync(owner, "/api/Transaction/Create", new
        {
            transactionName = "Segredo", description = "", category = "LAZER", subCategory = "Geral", amount = 10,
            type = "Expense", paid = false, recurrence = "NONE", contactName = "Privado",
        });
        var transactionId = await ScalarAsync<long>("SELECT id FROM transactions");

        var other = await SignedInClientAsync("b@example.test");

        Assert.That((await GetJsonAsync(other, "/api/Contact/GetAll")).GetArrayLength(), Is.Zero);
        Assert.That((await other.DeleteAsync($"/api/Transaction/DeleteTransaction?id={transactionId}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await CountAsync("transactions"), Is.EqualTo(1));
    }

    // O app Android abre a partir de https://localhost e o iOS de capacitor://localhost.
    [TestCase("https://localhost")]
    [TestCase("capacitor://localhost")]
    [TestCase("http://localhost:8081")]
    public async Task AppAndWebOrigins_PassCors(string origin)
    {
        var response = await PreflightAsync(origin);

        Assert.That(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowed) ? allowed.Single() : null, Is.EqualTo(origin));
    }

    [Test]
    public async Task UnknownOrigin_IsNotAllowed()
    {
        var response = await PreflightAsync("https://outro-site.example");

        Assert.That(response.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
    }

    // O app pergunta a versão mínima antes de entrar, sem estar logado.
    [Test]
    public async Task AppConfig_TellsTheMinimumAppVersion_WithoutSignIn()
    {
        var response = await _factory.CreateClient().GetAsync("/api/AppConfig");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var config = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(config.GetProperty("minimumAppVersion").GetString(), Is.EqualTo("1.0.0"));
    }

    private async Task<HttpResponseMessage> PreflightAsync(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/Auth/SignIn");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,authorization");
        return await _factory.CreateClient().SendAsync(request);
    }

    [Test]
    public async Task AuthRoutes_AreRateLimited()
    {
        var client = _factory.CreateClient();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 6; i++)
            statuses.Add((await client.PostAsJsonAsync("/api/Auth/SignIn", new { email = "ninguem@example.test", password = "x" })).StatusCode);

        Assert.That(statuses.Last(), Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    private sealed record Tokens(string AccessToken, string RefreshToken);

    private static async Task<Tokens> SignInAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/Auth/SignIn", new { email, password = Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Tokens>())!;
    }

    private async Task<HttpClient> SignedInClientAsync(string email)
    {
        var client = _factory.CreateClient();
        var tokens = await SignInAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private static async Task PostOkAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{path}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{path}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>A API real, com configuração de teste e serviços de terceiros falsos.</summary>
    private sealed class ApiFactory(string connectionString) : WebApplicationFactory<Program>
    {
        public FakeEmail Email { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");

            // Todos os valores definidos aqui: nada de arquivo ou variável local é usado.
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["ConnectionStrings:BudgetTracker"] = connectionString,
                ["Jwt:Token"] = new string('t', 64),
                ["Jwt:Issuer"] = "contract-test",
                ["Jwt:Audience"] = "contract-test",
                ["Jwt:TokenExpirationMinutes"] = "5",
                ["Jwt:RefreshTokenExpirationMinutes"] = "60",
                ["Base64EncryptionKey"] = Convert.ToBase64String(new byte[32]),
                ["Base64EncryptionIV"] = Convert.ToBase64String(new byte[16]),
                ["FrontEndUrl"] = "http://localhost:8081",
                ["BrApi:Url"] = "http://localhost:1/",
                ["Bacen:Url"] = "http://localhost:1",
                ["Brevo:ApiKey"] = "test",
            })
                builder.UseSetting(key, value);

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IEmailService>(Email);
                services.AddSingleton<IStockMarketService, FakeStockMarket>();
                services.AddSingleton<IBacenService, FakeBacen>();
            });
        }
    }

    private sealed class FakeEmail : IEmailService
    {
        public List<(string Email, string Id, string Code)> Codes { get; } = [];

        public Task SendCodeToEmailAsync(string email, string id, string token)
        {
            Codes.Add((email, id, token));
            return Task.CompletedTask;
        }

        public Task SendVerificationEmailAsync(string email, string token) => Task.CompletedTask;
    }

    private sealed class FakeStockMarket : IStockMarketService
    {
        public Task<List<StockMarketResponse>> GetStockByTickerAsync(List<string> ticker) =>
            Task.FromResult(ticker.Select(t => new StockMarketResponse { Ticker = t, PriceMarket = 30 }).ToList());

        public Task<List<StockMarketResponse>> GetFundsByTickerAsync(List<string> ticker) => GetStockByTickerAsync(ticker);
    }

    private sealed class FakeBacen : IBacenService
    {
        public Task<IEnumerable<BacenOutPut>> GetHistoryCdiAsync(string from, string to) =>
            Task.FromResult<IEnumerable<BacenOutPut>>([new BacenOutPut { Date = from, Value = 0.05m }]);
    }
}
