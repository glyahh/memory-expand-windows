using System.Text.RegularExpressions;

namespace MemoryExpand.ElevatedHelper;

public sealed partial class PlanValidator
{
    private const int MaximumPagefileMiB = 1_048_576;
    private const int MaxPlanLifetimeMinutes = 30;

    public void Validate(ExpansionPlan plan, string expectedTransactionId, string currentUserSid, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (!Guid.TryParseExact(plan.TransactionId, "D", out var planId) ||
            !string.Equals(plan.TransactionId, planId.ToString("D"), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(plan.TransactionId, expectedTransactionId, StringComparison.OrdinalIgnoreCase))
        {
            throw new PlanValidationException("The plan transaction id is invalid.");
        }

        if (!string.Equals(plan.OwnerSid, currentUserSid, StringComparison.Ordinal))
        {
            throw new PlanValidationException("The plan owner SID does not match the requesting user.");
        }

        if (plan.ExpiresAtUtc <= now || plan.ExpiresAtUtc > now.AddMinutes(MaxPlanLifetimeMinutes))
        {
            throw new PlanValidationException("The plan is expired or has an invalid lifetime.");
        }

        if (string.IsNullOrWhiteSpace(plan.Nonce) || !NoncePattern().IsMatch(plan.Nonce))
        {
            throw new PlanValidationException("The plan nonce is invalid.");
        }

        if (!Guid.TryParseExact(plan.SnapshotId, "D", out var snapshotId) ||
            !string.Equals(plan.SnapshotId, snapshotId.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            throw new PlanValidationException("The plan snapshot id is invalid.");
        }

        ValidateTarget(plan.Target);
        if (plan.ExpectedCommitLimitMiB < plan.Target.MaximumSizeMiB || plan.ExpectedCommitLimitMiB > int.MaxValue / 2)
        {
            throw new PlanValidationException("The expected commit limit is invalid.");
        }

        if (plan.ExpectedVhdxExpansionMiB is < 0 or > MaximumPagefileMiB)
        {
            throw new PlanValidationException("The requested VHDX expansion is invalid.");
        }

        if (!string.Equals(plan.Operation, "Configure", StringComparison.Ordinal) &&
            !string.Equals(plan.Operation, "Restore", StringComparison.Ordinal))
        {
            throw new PlanValidationException("The transaction operation is invalid.");
        }

        if (string.Equals(plan.Operation, "Restore", StringComparison.Ordinal) && plan.RestoreSnapshot is null)
        {
            throw new PlanValidationException("The recovery snapshot is required.");
        }
    }

    private static void ValidateTarget(PagefileTarget? target)
    {
        if (target is null || string.IsNullOrEmpty(target.DriveLetter) ||
            target.DriveLetter.Length != 1 || target.DriveLetter[0] is < 'A' or > 'Z')
        {
            throw new PlanValidationException("The target drive letter is invalid.");
        }

        var expectedPath = $"{target.DriveLetter}:\\pagefile.sys";
        if (!string.Equals(target.PagefilePath, expectedPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new PlanValidationException("The pagefile path is not an allowed target.");
        }

        if (target.InitialSizeMiB <= 0 || target.MaximumSizeMiB < target.InitialSizeMiB || target.MaximumSizeMiB > MaximumPagefileMiB)
        {
            throw new PlanValidationException("The pagefile size is invalid.");
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{32,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex NoncePattern();
}

public sealed class PlanValidationException(string message) : Exception(message);
