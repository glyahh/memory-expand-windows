using System.Text.Json;

namespace MemoryExpand.ElevatedHelper;

public sealed class HelperExecutor
{
    private readonly TransactionPathResolver _paths;
    private readonly ICurrentIdentity _identity;
    private readonly IClock _clock;
    private readonly ITransactionDirectoryGuard _directoryGuard;
    private readonly PlanValidator _planValidator;
    private readonly IRuntimeSafetyValidator _runtimeSafetyValidator;
    private readonly IPagefileConfigurationManager? _pagefileConfigurationManager;
    private readonly IVhdxExpander? _vhdxExpander;
    private readonly ITransactionResultWriter _resultWriter;

    public HelperExecutor(
        TransactionPathResolver paths,
        ICurrentIdentity identity,
        IClock clock,
        ITransactionDirectoryGuard directoryGuard,
        PlanValidator planValidator,
        IRuntimeSafetyValidator? runtimeSafetyValidator = null,
        IPagefileConfigurationManager? pagefileConfigurationManager = null,
        IVhdxExpander? vhdxExpander = null,
        ITransactionResultWriter? resultWriter = null)
    {
        _paths = paths;
        _identity = identity;
        _clock = clock;
        _directoryGuard = directoryGuard;
        _planValidator = planValidator;
        _runtimeSafetyValidator = runtimeSafetyValidator ?? new WindowsRuntimeSafetyValidator();
        _pagefileConfigurationManager = pagefileConfigurationManager;
        _vhdxExpander = vhdxExpander;
        _resultWriter = resultWriter ?? new FileTransactionResultWriter();
    }

    public async Task<TransactionResult> ExecuteAsync(string transactionId, CancellationToken cancellationToken = default)
    {
        var directory = _paths.GetTransactionDirectory(transactionId);
        var resultPath = _paths.GetResultPath(transactionId);
        var lockPath = _paths.GetLockPath(transactionId);
        var runtimeSnapshotPath = _paths.GetRuntimeSnapshotPath(transactionId);
        if (File.Exists(resultPath))
        {
            return CreateResult(transactionId, "PreflightBlocked", "ReplayRejected", "该事务已处理，无法再次执行。", false, "TRANSACTION_ALREADY_CONSUMED");
        }

        if (File.Exists(lockPath))
        {
            return CreateRecoveryRequired(transactionId, "INCOMPLETE_TRANSACTION", "检测到未完成的事务，请在操作记录中检查后恢复。");
        }

        try
        {
            _directoryGuard.EnsureSafe(_paths.Root, directory);
        }
        catch (Exception)
        {
            // Do not write to storage that did not pass the ownership/ACL/reparse-point guard.
            return CreateResult(
                transactionId,
                "PreflightBlocked",
                "ExecutionBlocked",
                "事务存储未通过安全检查，未写入结果。",
                false,
                "STORAGE_NOT_TRUSTED");
        }

        try
        {
            if (!await TryReserveAsync(lockPath, transactionId, cancellationToken).ConfigureAwait(false))
            {
                return File.Exists(resultPath)
                    ? CreateResult(transactionId, "PreflightBlocked", "ReplayRejected", "该事务已处理，无法再次执行。", false, "TRANSACTION_ALREADY_CONSUMED")
                    : CreateRecoveryRequired(transactionId, "INCOMPLETE_TRANSACTION", "检测到未完成的事务，请在操作记录中检查后恢复。");
            }

            var plan = await ReadPlanAsync(transactionId, cancellationToken).ConfigureAwait(false);
            _planValidator.Validate(plan, transactionId, _identity.UserSid, _clock.UtcNow);
            _runtimeSafetyValidator.Validate(plan.Target);

            if (_pagefileConfigurationManager is not null)
            {
                var snapshot = _pagefileConfigurationManager.Capture();
                await WriteRuntimeSnapshotAsync(runtimeSnapshotPath, snapshot, cancellationToken).ConfigureAwait(false);
                if (plan.ExpectedVhdxExpansionMiB is > 0)
                {
                    (_vhdxExpander ?? throw new PagefileConfigurationException("The VHDX expansion executor is unavailable."))
                        .Expand(plan.Target, plan.ExpectedVhdxExpansionMiB.Value);
                }
                var isRestore = string.Equals(plan.Operation, "Restore", StringComparison.Ordinal);
                if (isRestore)
                {
                    _pagefileConfigurationManager.Restore(plan.RestoreSnapshot!);
                }
                else
                {
                    _pagefileConfigurationManager.Apply(plan.Target, snapshot);
                }
                var applied = CreateResult(
                    transactionId,
                    "RestartRequired",
                    isRestore ? "RestoreAppliedAndRestartRequired" : "AppliedAndRestartRequired",
                    isRestore ? "原始页面文件配置已写入，需在重启后验证。" : "页面文件配置已写入，需在重启后验证。",
                    true,
                    executionMode: "Applied",
                    windowsConfigurationApplied: true);
                return await FinalizeResultAsync(resultPath, applied, cancellationToken).ConfigureAwait(false);
            }

            // Deliberate safety boundary for the current milestone: no Windows pagefile,
            // VHDX, registry, WMI, service, or scheduled-task operation is reachable here.
            var dryRun = CreateResult(
                transactionId,
                "PreflightBlocked",
                "DryRunOnly",
                "演练已完成，未应用任何 Windows 配置。",
                false,
                "DRY_RUN_ONLY");
            return await FinalizeResultAsync(resultPath, dryRun, cancellationToken).ConfigureAwait(false);
        }
        catch (PlanValidationException)
        {
            var rejected = CreateResult(
                transactionId,
                "PreflightBlocked",
                "ValidationFailed",
                "配置计划未通过安全校验。",
                false,
                "PLAN_VALIDATION_FAILED");
            return await FinalizeResultAsync(resultPath, rejected, cancellationToken).ConfigureAwait(false);
        }
        catch (RuntimeSafetyException)
        {
            var rejected = CreateResult(
                transactionId,
                "PreflightBlocked",
                "ValidationFailed",
                "目标盘未通过提权后的实时安全校验。",
                false,
                "TARGET_VOLUME_UNAVAILABLE");
            return await FinalizeResultAsync(resultPath, rejected, cancellationToken).ConfigureAwait(false);
        }
        catch (PagefileConfigurationException)
        {
            var recoveryRequired = CreateRecoveryRequired(
                transactionId,
                "PAGEFILE_CONFIGURATION_FAILED",
                "页面文件配置未完成，当前事务需要恢复处理。");
            return await FinalizeResultAsync(resultPath, recoveryRequired, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            var rejected = CreateResult(
                transactionId,
                "PreflightBlocked",
                "ValidationFailed",
                "配置计划格式无效。",
                false,
                "PLAN_JSON_INVALID");
            return await FinalizeResultAsync(resultPath, rejected, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            var blocked = CreateResult(
                transactionId,
                "PreflightBlocked",
                "ExecutionBlocked",
                "帮助程序在应用 Windows 配置前停止。",
                false,
                "TRANSACTION_IO_FAILED");
            return await FinalizeResultAsync(resultPath, blocked, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ExpansionPlan> ReadPlanAsync(string transactionId, CancellationToken cancellationToken)
    {
        var planPath = _paths.GetPlanPath(transactionId);
        var planFile = new FileInfo(planPath);
        if (!planFile.Exists)
        {
            throw new PlanValidationException("The transaction plan does not exist.");
        }

        if ((planFile.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new PlanValidationException("The transaction plan cannot be a reparse point.");
        }

        await using var stream = new FileStream(
            planPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<ExpansionPlan>(stream, JsonDefaults.Options, cancellationToken).ConfigureAwait(false)
            ?? throw new PlanValidationException("The plan JSON is empty.");
    }

    private async Task<bool> TryReserveAsync(string lockPath, string transactionId, CancellationToken cancellationToken)
    {
        try
        {
            var reservation = new ExecutionReservation(transactionId, _clock.UtcNow, "Applying");
            await using var stream = new FileStream(
                lockPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await JsonSerializer.SerializeAsync(stream, reservation, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (IOException) when (File.Exists(lockPath))
        {
            return false;
        }
    }

    private static async Task WriteRuntimeSnapshotAsync(
        string runtimeSnapshotPath,
        PagefileConfigurationSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            runtimeSnapshotPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await JsonSerializer.SerializeAsync(stream, snapshot, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<TransactionResult> FinalizeResultAsync(
        string resultPath,
        TransactionResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _resultWriter.TryWriteAsync(resultPath, result, cancellationToken).ConfigureAwait(false)
                ? result
                : CreateRecoveryRequired(
                    result.TransactionId,
                    "RESULT_FINALIZATION_FAILED",
                    "事务结果未能安全保存，请在操作记录中检查后恢复。");
        }
        catch (Exception)
        {
            return CreateRecoveryRequired(
                result.TransactionId,
                "RESULT_FINALIZATION_FAILED",
                "事务结果未能安全保存，请在操作记录中检查后恢复。");
        }
    }

    private TransactionResult CreateRecoveryRequired(string transactionId, string errorCode, string message) =>
        CreateResult(transactionId, "RecoveryRequired", "RecoveryRequired", message, false, errorCode);

    private TransactionResult CreateResult(
        string transactionId,
        string state,
        string outcome,
        string message,
        bool succeeded,
        string? errorCode = null,
        string executionMode = "DryRunOnly",
        bool windowsConfigurationApplied = false) => new(
        transactionId,
        state,
        outcome,
        message,
        _clock.UtcNow,
        succeeded,
        executionMode,
        windowsConfigurationApplied,
        errorCode);
}

public sealed record ExecutionReservation(string TransactionId, DateTimeOffset CreatedAtUtc, string State);

public interface ITransactionResultWriter
{
    Task<bool> TryWriteAsync(string resultPath, TransactionResult result, CancellationToken cancellationToken);
}

public sealed class FileTransactionResultWriter : ITransactionResultWriter
{
    public async Task<bool> TryWriteAsync(string resultPath, TransactionResult result, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(
                resultPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await JsonSerializer.SerializeAsync(stream, result, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (IOException) when (File.Exists(resultPath))
        {
            return false;
        }
    }
}
