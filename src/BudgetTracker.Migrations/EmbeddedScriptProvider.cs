using System.Reflection;
using System.Text;
using DbUp.Engine;
using DbUp.Engine.Transactions;

namespace BudgetTracker.Migrations;

/// <summary>Scripts embutidos, identificados só pelo nome do arquivo.</summary>
internal sealed class EmbeddedScriptProvider(Assembly assembly, Func<string, bool> include) : IScriptProvider
{
    public IEnumerable<SqlScript> GetScripts(IConnectionManager connectionManager) =>
        assembly.GetManifestResourceNames()
            .Where(include)
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return new SqlScript(name, reader.ReadToEnd());
            })
            .ToList();
}
