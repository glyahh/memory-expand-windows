namespace MemoryExpand.ElevatedHelper;

public sealed class TransactionPathResolver
{
    private readonly string _root;

    public TransactionPathResolver(string localDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        _root = Path.GetFullPath(localDataRoot);
    }

    public string Root => _root;

    public static TransactionPathResolver CreateDefault()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            throw new InvalidOperationException("%LOCALAPPDATA% is unavailable.");
        }

        return new TransactionPathResolver(Path.Combine(localAppData, "MemoryExpand"));
    }

    public string GetTransactionDirectory(string transactionId)
    {
        if (!Guid.TryParseExact(transactionId, "D", out var parsed) ||
            !string.Equals(transactionId, parsed.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Transaction id must be a canonical GUID.", nameof(transactionId));
        }

        var transactionsRoot = Path.GetFullPath(Path.Combine(_root, "transactions"));
        var directory = Path.GetFullPath(Path.Combine(transactionsRoot, transactionId));
        var relative = Path.GetRelativePath(transactionsRoot, directory);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new InvalidOperationException("Transaction directory escaped the transaction root.");
        }

        return directory;
    }

    public string GetPlanPath(string transactionId) => Path.Combine(GetTransactionDirectory(transactionId), "plan.json");

    public string GetResultPath(string transactionId) => Path.Combine(GetTransactionDirectory(transactionId), "result.json");

    public string GetLockPath(string transactionId) => Path.Combine(GetTransactionDirectory(transactionId), "execution.lock");

    public string GetRuntimeSnapshotPath(string transactionId) => Path.Combine(GetTransactionDirectory(transactionId), "pagefile-runtime-snapshot.json");
}
