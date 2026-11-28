using BudgetTracker.Migrations;

// Uso:
//   dotnet run --project src/BudgetTracker.Migrations                    aplica os pendentes
//   dotnet run --project src/BudgetTracker.Migrations -- --list          só mostra os pendentes
//   dotnet run --project src/BudgetTracker.Migrations -- --mark-applied 0003
//
// A conexão vem de ConnectionStrings__BudgetTracker, a mesma variável da API.
var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__BudgetTracker");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Set ConnectionStrings__BudgetTracker to the database connection string.");
    return 2;
}

var runner = new MigrationRunner(connectionString);

try
{
    switch (args)
    {
        case ["--list"]:
            var pending = runner.Pending();
            Console.WriteLine(pending.Count == 0 ? "No pending migrations." : string.Join(Environment.NewLine, pending));
            return 0;

        case ["--mark-applied", var upTo]:
            foreach (var script in runner.MarkAsApplied(upTo))
                Console.WriteLine($"Recorded without running: {script}");
            return 0;

        case []:
            var executed = runner.Upgrade();
            Console.WriteLine(executed.Count == 0 ? "Database is up to date." : $"Applied {executed.Count} migration(s).");
            return 0;

        default:
            Console.Error.WriteLine("Usage: [--list | --mark-applied <number>]");
            return 2;
    }
}
catch (Exception error)
{
    // Só a mensagem, sem o rastro da pilha: banco fora do ar, senha errada ou migração recusada.
    Console.Error.WriteLine(error.InnerException is null ? error.Message : $"{error.Message} {error.InnerException.Message}");
    return 1;
}
