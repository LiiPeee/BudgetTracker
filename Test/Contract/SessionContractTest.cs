using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BudgetTracker.Application.Service;
using Microsoft.IdentityModel.Tokens;
using Test.Integration;

namespace Test.Contract;

/// <summary>
/// Uma sessão por aparelho: entrar no celular não derruba a web, sair de um não afeta o outro,
/// e o contrato de /Auth/RefreshToken continua o mesmo.
/// </summary>
[TestFixture]
public class SessionContractTest : DatabaseTest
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
    public async Task TwoDevices_KeepRenewingIndependently()
    {
        var web = await SignInAsync();
        var phone = await SignInAsync();

        var webRenewed = await RefreshAsync(web);
        var phoneRenewed = await RefreshAsync(phone);

        Assert.That(webRenewed.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(phoneRenewed.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await RefreshAsync(webRenewed.Tokens!)).Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await RefreshAsync(phoneRenewed.Tokens!)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task LoggingOutOneDevice_KeepsTheOther()
    {
        var web = await SignInAsync();
        var phone = await SignInAsync();

        var logOut = await Client(phone.AccessToken).PostAsync("/api/Auth/LogOut", null);

        Assert.That(logOut.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await RefreshAsync(phone)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(web)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ReusingAnOldRefreshToken_EndsOnlyThatSession()
    {
        var web = await SignInAsync();
        var phone = await SignInAsync();
        var phoneRenewed = (await RefreshAsync(phone)).Tokens!;

        // Alguém repete o token antigo do celular: a sessão do celular inteira deixa de valer.
        Assert.That((await RefreshAsync(phone)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(phoneRenewed)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(web)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task PasswordReset_EndsEverySession()
    {
        var web = await SignInAsync();
        var phone = await SignInAsync();

        var client = _factory.CreateClient();
        Assert.That((await client.PostAsJsonAsync("/api/Auth/EmailVerifycation", Email)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var code = _factory.Email.ResetCodes.Single().Code;
        var reset = await client.PostAsJsonAsync("/api/Auth/ResetPassword", new { email = Email, newPassword = "Outra-senha-2", token = code });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());

        Assert.That((await RefreshAsync(web)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(phone)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task SessionsAreStoredHashed_AndEndedSessionsStayRecorded()
    {
        var phone = await SignInAsync();
        await Client(phone.AccessToken).PostAsync("/api/Auth/LogOut", null);

        Assert.That(await CountAsync($"session WHERE tokenhash = '{Sha256Hex(phone.RefreshToken)}'"), Is.EqualTo(1));
        Assert.That(await CountAsync("session WHERE revokedat IS NOT NULL"), Is.EqualTo(1));
        Assert.That(await CountAsync($"session WHERE tokenhash = '{phone.RefreshToken}'"), Is.Zero, "o token em claro nunca é gravado");
    }

    // Quem entrou antes desta versão tem o token na conta e um token de acesso sem sessão.
    [Test]
    public async Task TokenIssuedBeforeSessions_RenewsOnce_IntoASession()
    {
        const string legacyRefresh = "token-de-antes-das-sessoes";
        await ExecuteAsync($"""
            UPDATE account SET refreshtoken = '{Sha256Hex(legacyRefresh)}', refreshtokenexpirytime = now() + interval '1 day'
            WHERE email = '{Email}'
            """);
        var accountId = await ScalarAsync<long>($"SELECT id FROM account WHERE email = '{Email}'");

        var renewed = await RefreshAsync(new Tokens(LegacyAccessToken(accountId), legacyRefresh));

        Assert.That(renewed.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(new JwtSecurityTokenHandler().ReadJwtToken(renewed.Tokens!.AccessToken).Claims.Any(c => c.Type == "session_id"));
        Assert.That(await CountAsync("session WHERE revokedat IS NULL"), Is.EqualTo(1));
        Assert.That(await CountAsync("account WHERE refreshtoken IS NOT NULL"), Is.Zero, "o token antigo vale uma vez só");
        Assert.That((await RefreshAsync(new Tokens(LegacyAccessToken(accountId), legacyRefresh))).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(renewed.Tokens)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    private sealed record Tokens(string AccessToken, string RefreshToken);

    private HttpClient Client(string accessToken)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<Tokens> SignInAsync()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/Auth/SignIn", new { email = Email, password = Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Tokens>())!;
    }

    private async Task<(HttpStatusCode Status, Tokens? Tokens)> RefreshAsync(Tokens tokens)
    {
        var response = await Client(tokens.AccessToken).PostAsJsonAsync("/api/Auth/RefreshToken", new { refreshToken = tokens.RefreshToken });
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Tokens>() : null);
    }

    private static string LegacyAccessToken(long accountId)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.SigningKey));
        var token = new JwtSecurityToken(ApiFactory.Issuer, ApiFactory.Issuer,
            [new Claim(ClaimTypes.Name, Email), new Claim(ClaimTypes.NameIdentifier, accountId.ToString()), new Claim(ClaimTypes.Role, "User")],
            expires: DateTime.UtcNow.AddMinutes(-1), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha512));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string Sha256Hex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
