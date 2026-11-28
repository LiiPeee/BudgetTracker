using BudgetTracker.Core.Domain.Enum;

namespace Test.Integration;

/// <summary>
/// O código grava ids fixos e compara nomes das tabelas de apoio: elas precisam bater com os enums.
/// </summary>
[TestFixture]
public class ReferenceDataTest : DatabaseTest
{
    private static IEnumerable<(long, string)> From<TEnum>() where TEnum : struct, Enum =>
        Enum.GetValues<TEnum>().Select(value => (Convert.ToInt64(value), value.ToString()));

    [Test]
    public async Task TablesMatchTheEnums()
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await ReferenceRowsAsync("typetransaction"), Is.EqualTo(From<TypeTransactions>()));
            Assert.That(await ReferenceRowsAsync("typecontact"), Is.EqualTo(From<TypeContact>()));
            Assert.That(await ReferenceRowsAsync("recurrence"), Is.EqualTo(From<Recurrence>()));
            // As categorias começam em 1 no banco, e o enum em 0.
            Assert.That((await ReferenceRowsAsync("category")).Select(row => row.Name),
                Is.EqualTo(Enum.GetNames<Categories>()));
        });
    }

    [Test]
    public async Task ScriptsAfterTheBaseline_CanRunAgain_WithoutDuplicating()
    {
        foreach (var script in MigrationScripts().Skip(1))
            await ExecuteAsync(await File.ReadAllTextAsync(script));

        Assert.That(await CountAsync("category"), Is.EqualTo(Enum.GetValues<Categories>().Length));

        // Uma categoria nova não colide com os ids inseridos à mão.
        await ExecuteAsync("INSERT INTO category(name) VALUES ('NOVA')");
        Assert.That(await CountAsync("category"), Is.EqualTo(Enum.GetValues<Categories>().Length + 1));
    }
}
