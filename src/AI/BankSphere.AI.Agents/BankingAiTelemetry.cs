using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace BankSphere.AI.Agents;

public static class BankingAiTelemetry
{
    public const string Name = "BankSphere.AI";
    public static ActivitySource Source { get; } = new(Name);
    private static readonly Meter Meter = new(Name);
    public static Histogram<double> AgentDuration { get; } = Meter.CreateHistogram<double>("banksphere.ai.agent.duration", "s");
    public static Histogram<double> ToolDuration { get; } = Meter.CreateHistogram<double>("banksphere.ai.tool.duration", "s");
    public static Counter<long> Tokens { get; } = Meter.CreateCounter<long>("banksphere.ai.tokens", "{token}");
}
