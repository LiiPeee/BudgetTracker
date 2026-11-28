using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetTracker.Application.Service;
using Test.Integration;

namespace Test.Contract;

/// <summary>
/// Um texto maior que a coluna é erro de quem digitou: 400 com mensagem clara, nunca 500, e nada
/// gravado pela metade.
/// </summary>
[TestFixture]
public class FieldLimitContractTest : DatabaseTest
{
    private const string Email = "b@example.test";
    private const string Password = "Senha-de-teste-1";
    private const string Message = "a field is longer than allowed";

    private ApiFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task SignIn()
    {
        var hash = new PasswordHasherService().Hash(Password);
        await ExecuteAsync($"UPDATE account SET password = '{hash}', emailverified = true");
        _factory = new ApiFactory(Configuration["ConnectionStrings:BudgetTracker"]!);

        _client = _factory.CreateClient();
        var signIn = await _client.PostAsJsonAsync("/api/Auth/SignIn", new { email = Email, password = Password });
        var token = (await signIn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    [TearDown]
    public void StopApi()
    {
        _client?.Dispose();
        _factory?.Dispose();
    }

    [TestCase("name", 101)]
    [TestCase("phone", 31)]
    [TestCase("zipCode", 21)] // o endereço é gravado depois do contato
    public async Task OversizedContactField_IsABadRequest_AndSavesNothing(string field, int length)
    {
        var contact = new Dictionary<string, object>
        {
            ["name"] = "Mercado", ["email"] = "c@example.test", ["phone"] = "1", ["document"] = "1",
            ["typeContact"] = "PERSONAL", ["street"] = "s", ["city"] = "c", ["state"] = "s",
            ["zipCode"] = "z", ["country"] = "BR",
        };
        contact[field] = new string('9', length);

        var response = await _client.PostAsJsonAsync("/api/Contact/Create", contact);

        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
        Assert.That(body, Does.Contain(Message));
        Assert.That(await CountAsync("contact"), Is.Zero);
    }

    [Test]
    public async Task AmountTooLargeForTheColumn_IsABadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/BudgetLimit/Create",
            new { month = 1, year = 2027, categoryName = "ALIMENTACAO", limitAmount = 1e30 });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await CountAsync("budgetlimit"), Is.Zero);
    }
}
