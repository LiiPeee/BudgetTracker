using BudgetTracker.Migrations;

// Uso:
//   dotnet run --project src/BudgetTracker.Migrations                    aplica os pendentes
//   dotnet run --project src/BudgetTracker.Migrations -- --list          só mostra os pendentes
//   dotnet run --project src/BudgetTracker.Migrations -- --mark-applied 0003
//
// A conexão é lida como a API lê (appsettings e ConnectionStrings__BudgetTracker). No container,
// roda antes da API: se uma migração falhar, a API nova não sobe.
var connectionString = MigrationSettings.ConnectionString(Directory.GetCurrentDirectory(), MigrationSettings.ProcessEnvironment());
if (connectionString is null)
{
    Console.Error.WriteLine("No connection string: set ConnectionStrings__BudgetTracker (or ConnectionStrings:BudgetTracker in appsettings).");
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
