using BudgetTracker.Migrations;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Test.Integration;

/// <summary>
/// Base dos testes que usam um PostgreSQL de verdade. Só executam quando BUDGETTRACKER_TEST_DB
/// aponta para um banco descartável. Cada teste ganha um schema próprio, montado pelo executor de
/// migrações (db/migrations), com duas contas.
/// </summary>
public abstract class DatabaseTest
{
    protected const long AccountId = 1;
    protected const long OtherAccountId = 2;

    private string _schemaName = null!;
    private string _connectionString = null!;

    protected IConfiguration Configuration { get; private set; } = null!;

    [SetUp]
    public async Task CreateDatabase()
    {
        var baseConnection = Environment.GetEnvironmentVariable("BUDGETTRACKER_TEST_DB");
        if (string.IsNullOrWhiteSpace(baseConnection))
            Assert.Ignore("Defina BUDGETTRACKER_TEST_DB para rodar os testes de integração.");

        // Schema próprio e descartável: nada que já exista no banco é tocado.
        _schemaName = $"it_{Guid.NewGuid():N}";
        _connectionString = new NpgsqlConnectionStringBuilder(baseConnection) { SearchPath = _schemaName }.ConnectionString;
        Configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:BudgetTracker"] = _connectionString,
                ["Jwt:Token"] = new string('k', 64),
                ["Jwt:Issuer"] = "test",
                ["Jwt:Audience"] = "test",
                ["Jwt:TokenExpirationMinutes"] = "5",
                ["Jwt:RefreshTokenExpirationMinutes"] = "5",
            })
            .Build();

        await ExecuteAsync($"CREATE SCHEMA {_schemaName};");

        // O mesmo executor que aplica as migrações em produção.
        new MigrationRunner(_connectionString, _schemaName, TextWriter.Null).Upgrade();

        await ExecuteAsync("""
            INSERT INTO account(firstname, lastname, email, password)
            VALUES ('a', 'a', 'Pessoa@Example.com', 'x'), ('b', 'b', 'b@example.test', 'x');
            """);
    }

    [TearDown]
    public async Task DropDatabase()
    {
        if (_connectionString is not null)
            await ExecuteAsync($"DROP SCHEMA IF EXISTS {_schemaName} CASCADE;");
    }

    protected static IEnumerable<string> MigrationScripts()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BudgetTracker.sln")))
            directory = directory.Parent;

        return Directory.GetFiles(Path.Combine(directory!.FullName, "db", "migrations"), "*.sql").Order();
    }

    protected async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.ExecuteAsync(sql);
    }

    protected async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        return (await connection.ExecuteScalarAsync<T>(sql))!;
    }

    protected async Task<IReadOnlyList<(long Id, string Name)>> ReferenceRowsAsync(string table)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        return (await connection.QueryAsync<(long, string)>($"SELECT id, name FROM {table} ORDER BY id")).ToList();
    }

    protected Task<long> CountAsync(string from) => ScalarAsync<long>($"SELECT COUNT(1) FROM {from}");
}
