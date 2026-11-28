using DbUp.Engine.Output;

namespace BudgetTracker.Migrations;

internal sealed class WriterLog(TextWriter writer) : IUpgradeLog
{
    public void LogTrace(string format, params object[] args) { }

    public void LogDebug(string format, params object[] args) { }

    public void LogInformation(string format, params object[] args) => writer.WriteLine(format, args);

    public void LogWarning(string format, params object[] args) => writer.WriteLine("WARNING: " + format, args);

    public void LogError(string format, params object[] args) => writer.WriteLine("ERROR: " + format, args);

    public void LogError(Exception ex, string format, params object[] args) => writer.WriteLine("ERROR: " + format, args);
}
