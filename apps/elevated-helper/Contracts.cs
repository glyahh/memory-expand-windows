using System.Text.Json;
using System.Text.Json.Serialization;

namespace MemoryExpand.ElevatedHelper;

public sealed record PagefileTarget(
    string DriveLetter,
    string PagefilePath,
    int InitialSizeMiB,
    int MaximumSizeMiB);

public sealed record ExpansionPlan(
    string TransactionId,
    string OwnerSid,
    string Nonce,
    DateTimeOffset ExpiresAtUtc,
    PagefileTarget Target,
    int? ExpectedVhdxExpansionMiB,
    int ExpectedCommitLimitMiB,
    string SnapshotId,
    string Operation = "Configure",
    PagefileConfigurationSnapshot? RestoreSnapshot = null);

public sealed record TransactionResult(
    string TransactionId,
    string State,
    string Outcome,
    string Message,
    DateTimeOffset CompletedAtUtc,
    bool Succeeded,
    string ExecutionMode,
    bool WindowsConfigurationApplied,
    string? ErrorCode = null);

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
