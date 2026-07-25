namespace MemoryExpand.ElevatedHelper;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!CommandLine.TryParse(args, out var transactionId))
        {
            Console.Error.WriteLine("Usage: MemoryExpand.ElevatedHelper --transaction-id <canonical-guid>");
            return 2;
        }

        try
        {
            var executor = new HelperExecutor(
                TransactionPathResolver.CreateDefault(),
                new WindowsCurrentIdentity(),
                SystemClock.Instance,
                new WindowsTransactionDirectoryGuard(),
                new PlanValidator(),
                new WindowsRuntimeSafetyValidator(),
                new WindowsPagefileConfigurationManager(),
                new WindowsVhdxExpander());
            var result = await executor.ExecuteAsync(transactionId).ConfigureAwait(false);
            Console.WriteLine($"{result.Outcome}: {result.Message}");
            return ExitCodes.ForOutcome(result.Outcome);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Elevated helper stopped before Windows configuration was applied.");
            return 5;
        }
    }
}

public static class ExitCodes
{
    public static int ForOutcome(string outcome) => outcome switch
    {
        // Reserved for a future separately-reviewed real executor. The current helper never returns it.
        "AppliedAndRestartRequired" => 0,
        "ValidationFailed" => 3,
        "ReplayRejected" => 4,
        "DryRunOnly" => 6,
        _ => 5
    };
}
