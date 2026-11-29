using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetTracker.Application.Service;
using Test.Integration;

namespace Test.Contract;

/// <summary>
/// Operadoras de celular põem muita gente atrás do mesmo IP: quem está conectado tem a própria
/// cota. O IP continua com um teto, e quem não está conectado divide a cota dele.
/// </summary>
[TestFixture]
public class RateLimitContractTest : DatabaseTest
{
    private const string Password = "Senha-de-teste-1";
    private const string Route = "/api/Category/GetAll";

    private ApiFactory _factory = null!;

    [SetUp]
    public async Task PrepareAccounts()
    {
        var hash = new PasswordHasherService().Hash(Password);
        await ExecuteAsync($"UPDATE account SET password = '{hash}', emailverified = true");
    }

    [TearDown]
    public void StopApi() => _factory?.Dispose();

    private void Start(int perClient, int perIp) =>
        _factory = new ApiFactory(Configuration["ConnectionStrings:BudgetTracker"]!, settings: new()
        {
            ["RateLimit:AuthPer10Seconds"] = "100",
            ["RateLimit:GeneralPerMinute"] = perClient.ToString(),
            ["RateLimit:IpPerMinute"] = perIp.ToString(),
        });

    [Test]
    public async Task TwoAccountsBehindOneIp_DoNotBlockEachOther()
    {
        Start(perClient: 3, perIp: 100);
        var first = await SignedInAsync("b@example.test");
        var second = await SignedInAsync("Pessoa@Example.com");

        Assert.That(await StatusesAsync(first, 4), Is.EqualTo(new[] { 200, 200, 200, 429 }));
        Assert.That(await StatusesAsync(second, 3), Is.EqualTo(new[] { 200, 200, 200 }));
    }

    [Test]
    public async Task WithoutAValidToken_RequestsShareTheLimitOfTheIp()
    {
        Start(perClient: 3, perIp: 100);
        var anonymous = _factory.CreateClient();
        Assert.That(await StatusesAsync(anonymous, 3), Is.EqualTo(new[] { 401, 401, 401 }));

        // Um token inventado não ganha cota nova.
        var forged = _factory.CreateClient();
        forged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "inventado");
        Assert.That(await StatusesAsync(forged, 1), Is.EqualTo(new[] { 429 }));
    }

    [Test]
    public async Task TheIpStillHasACeiling()
    {
        Start(perClient: 3, perIp: 4);
        var first = await SignedInAsync("b@example.test");
        var second = await SignedInAsync("Pessoa@Example.com");

        await StatusesAsync(first, 3);

        Assert.That(await StatusesAsync(second, 2), Is.EqualTo(new[] { 200, 429 }));
    }

    private static async Task<int[]> StatusesAsync(HttpClient client, int count)
    {
        var statuses = new int[count];
        for (var i = 0; i < count; i++) statuses[i] = (int)(await client.GetAsync(Route)).StatusCode;
        return statuses;
    }

    private async Task<HttpClient> SignedInAsync(string email)
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/Auth/SignIn", new { email, password = Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
