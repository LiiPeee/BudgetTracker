using System.Reflection;
using System.Xml.Linq;

namespace Test.Architecture;

/// <summary>
/// Regra de dependência: Core não conhece ninguém; Application só conhece Core; Infrastructure só
/// conhece Core. WebApi junta tudo. Uma referência no sentido errado faz estes testes falharem.
/// </summary>
[TestFixture]
public class LayerDependencyTest
{
    private static readonly string[] Layers = ["Core", "Application", "Infrastructure", "WebApi"];

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["Core"] = [],
        ["Application"] = ["Core"],
        ["Infrastructure"] = ["Core"],
        ["WebApi"] = ["Core", "Application", "Infrastructure"],
    };

    private static IEnumerable<string> LayerNames() => Layers;

    // Tipos que o compilador e a medição de cobertura (coverlet) acrescentam aos assemblies.
    private static readonly string[] GeneratedNamespaces = ["Microsoft.", "System.", "Coverlet."];

    [TestCaseSource(nameof(LayerNames))]
    public void ProjectReferencesPointInward(string layer)
    {
        var project = XDocument.Load(Path.Combine(RepositoryRoot(), "src", $"BudgetTracker.{layer}", $"BudgetTracker.{layer}.csproj"));

        var references = project.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')))
            .Select(name => name.Replace("BudgetTracker.", ""));

        Assert.That(references, Is.SubsetOf(Allowed[layer]));
    }

    [TestCaseSource(nameof(LayerNames))]
    public void CompiledCodeReferencesOnlyAllowedLayers(string layer)
    {
        var used = Load(layer).GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => Layers.Any(other => name == $"BudgetTracker.{other}"))
            .Select(name => name.Replace("BudgetTracker.", ""));

        Assert.That(used, Is.SubsetOf(Allowed[layer]));
    }

    // Um namespace de outra camada engana quem lê: parece que Core depende de Application.
    [TestCaseSource(nameof(LayerNames))]
    public void TypesLiveInTheirLayersNamespace(string layer)
    {
        var misplaced = Load(layer).GetTypes()
            .Where(type => type.Namespace is not null && !GeneratedNamespaces.Any(type.Namespace.StartsWith))
            .Where(type => type.Namespace != $"BudgetTracker.{layer}" && !type.Namespace!.StartsWith($"BudgetTracker.{layer}."))
            .Select(type => type.FullName);

        Assert.That(misplaced, Is.Empty);
    }

    private static Assembly Load(string layer) => Assembly.Load($"BudgetTracker.{layer}");

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BudgetTracker.sln")))
            directory = directory.Parent;

        return directory!.FullName;
    }
}
