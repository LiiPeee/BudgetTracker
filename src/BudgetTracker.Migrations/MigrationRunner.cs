using System.Reflection;
using DbUp;
using DbUp.Engine;
using Npgsql;

namespace BudgetTracker.Migrations;

/// <summary>
/// Aplica os scripts de db/migrations em ordem e registra cada um na tabela schemaversions,
/// para nunca rodar o mesmo script duas vezes.
/// </summary>
public sealed class MigrationRunner(string connectionString, string schema = "public", TextWriter? log = null)
{
    private const string JournalTable = "schemaversions";

    private readonly TextWriter _log = log ?? Console.Out;

    public IReadOnlyList<string> Scripts { get; } = typeof(MigrationRunner).Assembly
        .GetManifestResourceNames()
        .Where(name => name.EndsWith(".sql", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .ToList();

    public IReadOnlyList<string> Pending() => Engine().GetScriptsToExecute().Select(script => script.Name).ToList();

    /// <summary>Roda os scripts pendentes e devolve os nomes, na ordem.</summary>
    public IReadOnlyList<string> Upgrade()
    {
        RefuseExistingDatabaseWithoutHistory();

        var result = Engine().PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException($"Migration {result.ErrorScript?.Name} failed.", result.Error);

        return result.Scripts.Select(script => script.Name).ToList();
    }

    /// <summary>
    /// Registra os scripts até <paramref name="upTo"/> (inclusive) como aplicados, sem rodá-los.
    /// Serve para um banco que recebeu esses scripts à mão, como o de produção.
    /// </summary>
    public IReadOnlyList<string> MarkAsApplied(string upTo)
    {
        var last = Scripts.SingleOrDefault(name => name.StartsWith(upTo, StringComparison.Ordinal))
            ?? throw new ArgumentException($"No migration starts with '{upTo}'.", nameof(upTo));

        var result = Engine().MarkAsExecuted(last);
        if (!result.Successful)
            throw new InvalidOperationException("Could not record the migrations.", result.Error);

        return result.Scripts.Select(script => script.Name).ToList();
    }

    private UpgradeEngine Engine() => DeployChanges.To
        .PostgresqlDatabase(connectionString, schema)
        .WithScripts(new EmbeddedScriptProvider(typeof(MigrationRunner).Assembly, Scripts.Contains))
        .JournalToPostgresqlTable(schema, JournalTable)
        .LogTo(new WriterLog(_log))
        .Build();

    // 0001 recria tabelas que já existem: rodar a base sobre produção falharia no meio.
    private void RefuseExistingDatabaseWithoutHistory()
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();

        using var command = new NpgsqlCommand("""
            SELECT
              EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @schema AND table_name = @journal),
              EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @schema AND table_name = 'account')
            """, connection);
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("journal", JournalTable);

        using var reader = command.ExecuteReader();
        reader.Read();
        var hasHistory = reader.GetBoolean(0);
        var hasTables = reader.GetBoolean(1);

        if (hasTables && !hasHistory)
            throw new InvalidOperationException(
                "The database already has tables but no migration history. If it already has every script " +
                "that was run by hand, record them first with --mark-applied <number of the last one>.");
    }
}
