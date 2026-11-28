using Microsoft.Extensions.Configuration;

namespace BudgetTracker.Migrations;

/// <summary>
/// Lê a conexão na mesma ordem da API: appsettings.json, appsettings.{ambiente}.json e, por cima,
/// variáveis de ambiente (ConnectionStrings__BudgetTracker).
/// </summary>
public static class MigrationSettings
{
    public static string? ConnectionString(string directory, IReadOnlyDictionary<string, string?> environment)
    {
        var name = Value(environment, "ASPNETCORE_ENVIRONMENT") ?? Value(environment, "DOTNET_ENVIRONMENT") ?? "Production";

        var configuration = new ConfigurationBuilder()
            .SetBasePath(directory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{name}.json", optional: true)
            .AddInMemoryCollection(environment.Select(pair => new KeyValuePair<string, string?>(pair.Key.Replace("__", ":"), pair.Value)))
            .Build();

        var connection = configuration.GetConnectionString("BudgetTracker");
        return string.IsNullOrWhiteSpace(connection) ? null : connection;
    }

    public static IReadOnlyDictionary<string, string?> ProcessEnvironment() =>
        Environment.GetEnvironmentVariables().Keys.Cast<string>().ToDictionary(key => key, Environment.GetEnvironmentVariable);

    private static string? Value(IReadOnlyDictionary<string, string?> environment, string key) =>
        environment.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
