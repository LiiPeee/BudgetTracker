using BudgetTracker.Core.Infrastructure.OutPut;
using BudgetTracker.Core.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Test.Contract;

/// <summary>A API real, com configuração de teste e serviços de terceiros falsos.</summary>
internal sealed class ApiFactory(string connectionString, string signingKey = ApiFactory.SigningKey, Dictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    public const string SigningKey = "contract-test-signing-key-contract-test-signing-key-0123456789-abcdef";
    public const string Issuer = "contract-test";

    public FakeEmail Email { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // Todos os valores definidos aqui: nada de arquivo ou variável local é usado.
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["ConnectionStrings:BudgetTracker"] = connectionString,
            ["Jwt:Token"] = signingKey,
            ["Jwt:Issuer"] = Issuer,
            ["Jwt:Audience"] = Issuer,
            ["Jwt:TokenExpirationMinutes"] = "5",
            ["Jwt:RefreshTokenExpirationMinutes"] = "60",
            ["Base64EncryptionKey"] = Convert.ToBase64String(new byte[32]),
            ["Base64EncryptionIV"] = Convert.ToBase64String(new byte[16]),
            ["FrontEndUrl"] = "http://localhost:8081",
            ["BrApi:Url"] = "http://localhost:1/",
            ["Bacen:Url"] = "http://localhost:1",
            ["Brevo:ApiKey"] = "test",
        }.Concat(settings ?? []))
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailService>(Email);
            services.AddSingleton<IStockMarketService, FakeStockMarket>();
            services.AddSingleton<IBacenService, FakeBacen>();
        });
    }
}

internal sealed class FakeEmail : IEmailService
{
    public List<(string Email, string Id, string Code)> Codes { get; } = [];

    public Task SendCodeToEmailAsync(string email, string id, string token)
    {
        Codes.Add((email, id, token));
        return Task.CompletedTask;
    }

    public List<(string Email, string Code)> ResetCodes { get; } = [];

    public List<(string Email, string Code)> DeletionCodes { get; } = [];

    public Task SendAccountDeletionCodeAsync(string email, string code)
    {
        DeletionCodes.Add((email, code));
        return Task.CompletedTask;
    }

    public Task SendVerificationEmailAsync(string email, string token)
    {
        ResetCodes.Add((email, token));
        return Task.CompletedTask;
    }
}

internal sealed class FakeStockMarket : IStockMarketService
{
    public Task<List<StockMarketResponse>> GetStockByTickerAsync(List<string> ticker) =>
        Task.FromResult(ticker.Select(t => new StockMarketResponse { Ticker = t, PriceMarket = 30 }).ToList());

    public Task<List<StockMarketResponse>> GetFundsByTickerAsync(List<string> ticker) => GetStockByTickerAsync(ticker);
}

internal sealed class FakeBacen : IBacenService
{
    public Task<IEnumerable<BacenOutPut>> GetHistoryCdiAsync(string from, string to) =>
        Task.FromResult<IEnumerable<BacenOutPut>>([new BacenOutPut { Date = from, Value = 0.05m }]);
}
