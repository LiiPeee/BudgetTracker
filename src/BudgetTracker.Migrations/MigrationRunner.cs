using System.Reflection;
using System.Text.RegularExpressions;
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

    /// <summary>
    /// Roda os scripts pendentes e devolve os nomes, na ordem. Um banco que já tem tabelas e nenhum
    /// histórico é recusado, a não ser que <paramref name="baseline"/> diga até qual script ele já
    /// recebeu: esses são registrados sem rodar, e só os seguintes executam.
    /// </summary>
    public IReadOnlyList<string> Upgrade(string? baseline = null)
    {
        if (HasTablesWithoutHistory())
            RecordBaseline(baseline);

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
    private bool HasTablesWithoutHistory()
    {
        var tables = ExistingTables();
        return tables.Contains("account") && !tables.Contains(JournalTable);
    }

    private void RecordBaseline(string? baseline)
    {
        if (string.IsNullOrWhiteSpace(baseline))
            throw new InvalidOperationException(
                "The database already has tables but no migration history. If it already has every script " +
                "that was run by hand, record them first with --mark-applied <number of the last one>, or set " +
                "MIGRATIONS_BASELINE=<number of the last one> in the deploy environment.");

        // Registrar a base sobre um banco incompleto esconderia o que falta nele.
        var missing = BaseTables().Except(ExistingTables()).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"The database cannot be recorded as already migrated: missing table(s) {string.Join(", ", missing)}.");

        foreach (var script in MarkAsApplied(baseline.Trim()))
            _log.WriteLine($"Recorded without running: {script}");
    }

    private HashSet<string> ExistingTables()
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();

        using var command = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = @schema", connection);
        command.Parameters.AddWithValue("schema", schema);

        using var reader = command.ExecuteReader();
        var tables = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read()) tables.Add(reader.GetString(0));
        return tables;
    }

    // As tabelas que o primeiro script cria: é o que um banco "já migrado" precisa ter.
    private IEnumerable<string> BaseTables()
    {
        using var stream = typeof(MigrationRunner).Assembly.GetManifestResourceStream(Scripts[0])!;
        using var reader = new StreamReader(stream);
        return Regex.Matches(reader.ReadToEnd(), @"CREATE TABLE (?:IF NOT EXISTS )?(\w+)", RegexOptions.IgnoreCase)
            .Select(match => match.Groups[1].Value.ToLowerInvariant())
            .ToList();
    }
}
