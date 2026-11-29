using BudgetTracker.Migrations;
using Dapper;
using Npgsql;

namespace Test.Integration;

/// <summary>
/// O executor de migrações leva um banco novo e o de produção (que recebeu os scripts à mão)
/// à mesma estrutura, e se recusa a rodar a base sobre um banco que já tem tabelas.
/// </summary>
[TestFixture]
public class MigrationRunnerTest
{
    private readonly List<string> _schemas = [];
    private string _baseConnection = null!;

    [SetUp]
    public void SetUp()
    {
        var baseConnection = Environment.GetEnvironmentVariable("BUDGETTRACKER_TEST_DB");
        if (string.IsNullOrWhiteSpace(baseConnection))
            Assert.Ignore("Defina BUDGETTRACKER_TEST_DB para rodar os testes de integração.");

        _baseConnection = baseConnection;
    }

    [TearDown]
    public async Task TearDown()
    {
        foreach (var schema in _schemas)
            await ExecuteAsync(schema, $"DROP SCHEMA IF EXISTS {schema} CASCADE;");
        _schemas.Clear();
    }

    [Test]
    public async Task NewDatabase_ReceivesEveryScript_AndASecondRunDoesNothing()
    {
        var schema = await CreateSchemaAsync();
        var runner = Runner(schema);

        var executed = runner.Upgrade();

        Assert.That(executed, Is.EqualTo(runner.Scripts));
        Assert.That(runner.Scripts, Is.EquivalentTo(MigrationFileNames()), "todo arquivo de db/migrations vai junto");
        Assert.That(await ScalarAsync<long>(schema, "SELECT COUNT(1) FROM category"), Is.EqualTo(13));
        Assert.That(runner.Upgrade(), Is.Empty);
        Assert.That(runner.Pending(), Is.Empty);
    }

    [Test]
    public async Task ExistingDatabaseWithoutHistory_IsRefused_AndLeftUntouched()
    {
        var schema = await CreateSchemaAsync();
        await ApplyFilesByHandAsync(schema);
        var before = await StructureAsync(schema);

        var error = Assert.Throws<InvalidOperationException>(() => Runner(schema).Upgrade());

        Assert.That(error!.Message, Does.Contain("--mark-applied"));
        Assert.That(await StructureAsync(schema), Is.EqualTo(before));
    }

    // Produção recebeu 0001 a 0003 à mão; depois de registrá-los, só os scripts novos rodam.
    [Test]
    public async Task ProductionMarkedAsApplied_RunsOnlyNewScripts_AndMatchesANewDatabase()
    {
        var production = await CreateSchemaAsync();
        await ApplyFilesByHandAsync(production, MigrationFiles().Take(3));
        var fresh = await CreateSchemaAsync();

        var marked = Runner(production).MarkAsApplied("0003");
        var newer = Runner(production).Scripts.Skip(3).ToList();

        Assert.That(marked, Is.EqualTo(Runner(production).Scripts.Take(3)));
        Assert.That(Runner(production).Pending(), Is.EqualTo(newer));
        Assert.That(Runner(production).Upgrade(), Is.EqualTo(newer));
        Runner(fresh).Upgrade();
        Assert.That(await StructureAsync(production), Is.EqualTo(await StructureAsync(fresh)));
    }

    // No deploy não há terminal: a variável MIGRATIONS_BASELINE faz o registro, uma única vez.
    [Test]
    public async Task ExistingDatabaseWithoutHistory_WithABaseline_RecordsItAndRunsOnlyTheRest()
    {
        var production = await CreateSchemaAsync();
        await ApplyFilesByHandAsync(production, MigrationFiles().Take(3));
        await ExecuteAsync(production, "INSERT INTO account(firstname, lastname, email, password) VALUES ('a', 'a', 'a@x.test', 'x')");
        var fresh = await CreateSchemaAsync();
        var runner = Runner(production);

        var executed = runner.Upgrade(baseline: "0003");

        Assert.That(executed, Is.EqualTo(runner.Scripts.Skip(3)));
        Assert.That(runner.Pending(), Is.Empty);
        Assert.That(await ScalarAsync<long>(production, "SELECT COUNT(1) FROM account"), Is.EqualTo(1), "os dados ficam");
        Runner(fresh).Upgrade();
        Assert.That(await StructureAsync(production), Is.EqualTo(await StructureAsync(fresh)));
        // A variável pode continuar no ambiente: com histórico, ela não faz nada.
        Assert.That(runner.Upgrade(baseline: "0003"), Is.Empty);
    }

    [Test]
    public async Task NewDatabase_IgnoresTheBaseline_AndReceivesEveryScript()
    {
        var schema = await CreateSchemaAsync();
        var runner = Runner(schema);

        Assert.That(runner.Upgrade(baseline: "0003"), Is.EqualTo(runner.Scripts));
    }

    [Test]
    public async Task Baseline_IsRefused_WhenATableOfTheBaseIsMissing()
    {
        var schema = await CreateSchemaAsync();
        await ApplyFilesByHandAsync(schema, MigrationFiles().Take(3));
        await ExecuteAsync(schema, "DROP TABLE stock");
        var before = await StructureAsync(schema);

        var error = Assert.Throws<InvalidOperationException>(() => Runner(schema).Upgrade(baseline: "0003"));

        Assert.That(error!.Message, Does.Contain("stock"));
        Assert.That(await StructureAsync(schema), Is.EqualTo(before));
        Assert.That(await ScalarAsync<long>(schema,
            $"SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = '{schema}' AND table_name = 'schemaversions'"), Is.Zero);
    }

    [Test]
    public async Task Refusal_TellsHowToFixItInADeploy()
    {
        var schema = await CreateSchemaAsync();
        await ApplyFilesByHandAsync(schema, MigrationFiles().Take(3));

        var error = Assert.Throws<InvalidOperationException>(() => Runner(schema).Upgrade(baseline: "  "));

        Assert.That(error!.Message, Does.Contain("MIGRATIONS_BASELINE"));
    }

    [Test]
    public async Task MarkAsApplied_RejectsAnUnknownScript()
    {
        var schema = await CreateSchemaAsync();

        Assert.Throws<ArgumentException>(() => Runner(schema).MarkAsApplied("9999"));
        Assert.That(await ScalarAsync<long>(schema,
            $"SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = '{schema}'"), Is.Zero);
    }

    private MigrationRunner Runner(string schema) => new(ConnectionTo(schema), schema, TextWriter.Null);

    private string ConnectionTo(string schema) =>
        new NpgsqlConnectionStringBuilder(_baseConnection) { SearchPath = schema }.ConnectionString;

    private async Task<string> CreateSchemaAsync()
    {
        var schema = $"mig_{Guid.NewGuid():N}";
        _schemas.Add(schema);
        await ExecuteAsync(schema, $"CREATE SCHEMA {schema};");
        return schema;
    }

    // Como produção recebeu os scripts: rodados à mão, sem histórico.
    private async Task ApplyFilesByHandAsync(string schema, IEnumerable<string>? files = null)
    {
        foreach (var file in files ?? MigrationFiles())
            await ExecuteAsync(schema, await File.ReadAllTextAsync(file));
    }

    // Colunas, restrições e índices, sem a tabela de histórico das migrações.
    private async Task<string> StructureAsync(string schema)
    {
        await using var connection = new NpgsqlConnection(ConnectionTo(schema));
        var rows = await connection.QueryAsync<string>("""
            SELECT table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable || ' ' || COALESCE(column_default, '')
            FROM information_schema.columns WHERE table_schema = @schema AND table_name <> 'schemaversions'
            UNION ALL
            SELECT conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE connamespace = @schema::regnamespace AND conrelid::regclass::text <> 'schemaversions'
            UNION ALL
            SELECT indexname || ' ' || replace(indexdef, @schema || '.', '')
            FROM pg_indexes WHERE schemaname = @schema AND tablename <> 'schemaversions'
            ORDER BY 1
            """, new { schema });
        return string.Join('\n', rows).Replace(schema, "<schema>");
    }

    private async Task ExecuteAsync(string schema, string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionTo(schema));
        await connection.ExecuteAsync(sql);
    }

    private async Task<T> ScalarAsync<T>(string schema, string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionTo(schema));
        return (await connection.ExecuteScalarAsync<T>(sql))!;
    }

    private static IEnumerable<string> MigrationFileNames() => MigrationFiles().Select(Path.GetFileName)!;

    private static IEnumerable<string> MigrationFiles()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BudgetTracker.sln")))
            directory = directory.Parent;

        return Directory.GetFiles(Path.Combine(directory!.FullName, "db", "migrations"), "*.sql").Order();
    }
}
