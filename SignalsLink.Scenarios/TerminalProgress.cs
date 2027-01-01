using System.Diagnostics;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.DataCollection;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.DataCollector.InProcDataCollector;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.InProcDataCollector;

namespace SignalsLink.Scenarios;

// Enabled only by the terminal runner. Atlas cases run sequentially in this assembly.
public sealed class TerminalProgress : InProcDataCollection
{
    private readonly Stopwatch timer = new();

    private static void Send(string line)
    {
        if (Environment.GetEnvironmentVariable("SIGNALSLINK_PROGRESS") is string file)
            File.AppendAllText(file, line.ReplaceLineEndings(" ") + "\n");
    }

    public void Initialize(IDataCollectionSink sink) { }
    public void TestSessionStart(TestSessionStartArgs args) { }
    public void TestSessionEnd(TestSessionEndArgs args) { }

    public void TestCaseStart(TestCaseStartArgs args)
    {
        timer.Restart();
        Send($"@@AtlasStart {args.TestCase?.DisplayName}");
    }

    public void TestCaseEnd(TestCaseEndArgs args)
    {
        if (!timer.IsRunning) return;
        timer.Stop();
        Send($"@@AtlasEnd {args.TestOutcome} {timer.ElapsedMilliseconds}");
    }
}
