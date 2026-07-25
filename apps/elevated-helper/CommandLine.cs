namespace MemoryExpand.ElevatedHelper;

public static class CommandLine
{
    public static bool TryParse(IReadOnlyList<string> args, out string transactionId)
    {
        transactionId = string.Empty;
        if (args.Count != 2 || !string.Equals(args[0], "--transaction-id", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Guid.TryParseExact(args[1], "D", out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        var canonical = parsed.ToString("D");
        if (!string.Equals(args[1], canonical, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        transactionId = canonical;
        return true;
    }
}
