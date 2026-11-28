using BudgetTracker.Migrations;

namespace Test.Migrations;

/// <summary>O executor lê a conexão como a API: appsettings do ambiente e variáveis de ambiente.</summary>
[TestFixture]
public class MigrationSettingsTest
{
    private string _directory = null!;

    [SetUp]
    public void SetUp() => Directory.CreateDirectory(_directory = Path.Combine(Path.GetTempPath(), $"mig-settings-{Guid.NewGuid():N}"));

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    private void Write(string file, string connection) =>
        File.WriteAllText(Path.Combine(_directory, file), $$"""{ "ConnectionStrings": { "BudgetTracker": "{{connection}}" } }""");

    [Test]
    public void EnvironmentVariable_WinsOverFiles()
    {
        Write("appsettings.json", "from-file");

        var connection = MigrationSettings.ConnectionString(_directory, new Dictionary<string, string?>
        {
            ["ConnectionStrings__BudgetTracker"] = "from-env",
        });

        Assert.That(connection, Is.EqualTo("from-env"));
    }

    [Test]
    public void EnvironmentFile_WinsOverTheBaseFile()
    {
        Write("appsettings.json", "base");
        Write("appsettings.Staging.json", "staging");

        var connection = MigrationSettings.ConnectionString(_directory, new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Staging",
        });

        Assert.That(connection, Is.EqualTo("staging"));
    }

    [Test]
    public void NothingConfigured_ReturnsNull() =>
        Assert.That(MigrationSettings.ConnectionString(_directory, new Dictionary<string, string?>()), Is.Null);
}
