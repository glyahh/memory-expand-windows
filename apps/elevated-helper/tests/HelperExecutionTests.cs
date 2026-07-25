using System.Text.Json;
using MemoryExpand.ElevatedHelper;
using Xunit;

namespace MemoryExpand.ElevatedHelper.Tests;

public sealed class HelperExecutionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MemoryExpandTests", Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _now = new(2026, 7, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_valid_plan_writes_dry_run_result_without_system_change()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));
        var executor = CreateExecutor();

        var result = await executor.ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("DryRunOnly", result.Outcome);
        Assert.Equal("PreflightBlocked", result.State);
        Assert.Equal("DryRunOnly", result.ExecutionMode);
        Assert.False(result.WindowsConfigurationApplied);
        Assert.True(File.Exists(ResultPath(transactionId)));
        Assert.True(File.Exists(LockPath(transactionId)));
        Assert.False(File.Exists(Path.Combine(_root, "system-change.marker")));
    }

    [Fact]
    public async Task ExecuteAsync_rejects_plan_owned_by_another_user()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId) with { OwnerSid = "S-1-5-21-other" });

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("ValidationFailed", result.Outcome);
        Assert.Equal("PLAN_VALIDATION_FAILED", result.ErrorCode);
        Assert.Equal("配置计划未通过安全校验。", result.Message);
    }

    [Fact]
    public async Task ExecuteAsync_rejects_expired_plan()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId) with { ExpiresAtUtc = _now.AddMinutes(-1) });

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("ValidationFailed", result.Outcome);
        Assert.Equal("PLAN_VALIDATION_FAILED", result.ErrorCode);
        Assert.Equal("配置计划未通过安全校验。", result.Message);
    }

    [Fact]
    public async Task ExecuteAsync_rejects_a_target_that_fails_the_elevated_runtime_preflight()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));

        var result = await CreateExecutor(runtimeSafetyValidator: new BlockingRuntimeSafetyValidator()).ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("PreflightBlocked", result.State);
        Assert.Equal("ValidationFailed", result.Outcome);
        Assert.Equal("TARGET_VOLUME_UNAVAILABLE", result.ErrorCode);
        Assert.True(File.Exists(LockPath(transactionId)));
        Assert.True(File.Exists(ResultPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_applies_a_prevalidated_configuration_and_requires_restart()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));
        var manager = new RecordingPagefileConfigurationManager();

        var result = await CreateExecutor(pagefileConfigurationManager: manager).ExecuteAsync(transactionId);

        Assert.True(result.Succeeded);
        Assert.Equal("RestartRequired", result.State);
        Assert.Equal("AppliedAndRestartRequired", result.Outcome);
        Assert.Equal("Applied", result.ExecutionMode);
        Assert.True(result.WindowsConfigurationApplied);
        Assert.True(manager.CaptureCalled);
        Assert.Equal("G:\\pagefile.sys", manager.AppliedTarget?.PagefilePath);
        Assert.True(File.Exists(ResultPath(transactionId)));
        Assert.True(File.Exists(RuntimeSnapshotPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_expands_only_the_vhdx_increment_authorized_by_the_plan()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId) with { ExpectedVhdxExpansionMiB = 4096 });
        var manager = new RecordingPagefileConfigurationManager();
        var expander = new RecordingVhdxExpander();

        var result = await CreateExecutor(pagefileConfigurationManager: manager, vhdxExpander: expander).ExecuteAsync(transactionId);

        Assert.True(result.Succeeded);
        Assert.Equal(4096, expander.ExpansionMiB);
        Assert.Equal("G", expander.Target?.DriveLetter);
    }

    [Fact]
    public async Task ExecuteAsync_restores_the_embedded_pagefile_snapshot_and_requires_restart_verification()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        var restoreSnapshot = new PagefileConfigurationSnapshot(
            AutomaticManagementEnabled: false,
            Settings: [new ConfiguredPagefile("C:\\pagefile.sys", 2048, 4096)]);
        await WritePlanAsync(transactionId, BuildPlan(transactionId) with { Operation = "Restore", RestoreSnapshot = restoreSnapshot });
        var manager = new RecordingPagefileConfigurationManager();

        var result = await CreateExecutor(pagefileConfigurationManager: manager).ExecuteAsync(transactionId);

        Assert.True(result.Succeeded);
        Assert.Equal("RestoreAppliedAndRestartRequired", result.Outcome);
        Assert.NotNull(manager.RestoredSnapshot);
        Assert.Null(manager.AppliedTarget);
    }

    [Fact]
    public async Task ExecuteAsync_rejects_tampered_pagefile_path()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        var plan = BuildPlan(transactionId) with
        {
            Target = new PagefileTarget("G", "C:\\Windows\\System32\\drivers\\etc\\hosts", 16384, 24576)
        };
        await WritePlanAsync(transactionId, plan);

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("ValidationFailed", result.Outcome);
        Assert.Equal("PLAN_VALIDATION_FAILED", result.ErrorCode);
        Assert.Equal("配置计划未通过安全校验。", result.Message);
        Assert.True(File.Exists(LockPath(transactionId)));
        Assert.True(File.Exists(ResultPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_rejects_a_replayed_transaction_without_overwriting_its_result()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));
        var original = "{\"outcome\":\"DryRunCompleted\",\"marker\":\"keep\"}";
        await File.WriteAllTextAsync(ResultPath(transactionId), original);

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("ReplayRejected", result.Outcome);
        Assert.Equal(original, await File.ReadAllTextAsync(ResultPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_rejects_a_transaction_that_is_already_reserved_as_applying()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));
        await File.WriteAllTextAsync(LockPath(transactionId), "reserved");

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("RecoveryRequired", result.Outcome);
        Assert.Equal("INCOMPLETE_TRANSACTION", result.ErrorCode);
        Assert.False(File.Exists(ResultPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_missing_plan_writes_a_non_reusable_failure_result_after_reserving()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath(transactionId))!);

        var result = await CreateExecutor().ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("ValidationFailed", result.Outcome);
        Assert.True(File.Exists(LockPath(transactionId)));
        Assert.True(File.Exists(ResultPath(transactionId)));
        var replay = await CreateExecutor().ExecuteAsync(transactionId);
        Assert.Equal("ReplayRejected", replay.Outcome);
    }

    [Fact]
    public async Task ExecuteAsync_returns_recovery_required_when_result_finalization_fails()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));

        var result = await CreateExecutor(new RefusingResultWriter()).ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("RecoveryRequired", result.Outcome);
        Assert.Equal("RESULT_FINALIZATION_FAILED", result.ErrorCode);
        Assert.True(File.Exists(LockPath(transactionId)));
        Assert.False(File.Exists(ResultPath(transactionId)));
    }

    [Fact]
    public async Task ExecuteAsync_returns_recovery_required_when_result_finalization_throws_io_error()
    {
        var transactionId = Guid.NewGuid().ToString("D");
        await WritePlanAsync(transactionId, BuildPlan(transactionId));

        var result = await CreateExecutor(new ThrowingResultWriter()).ExecuteAsync(transactionId);

        Assert.False(result.Succeeded);
        Assert.Equal("RecoveryRequired", result.Outcome);
        Assert.Equal("RESULT_FINALIZATION_FAILED", result.ErrorCode);
        Assert.True(File.Exists(LockPath(transactionId)));
    }

    [Fact]
    public void ExitCodes_report_dry_run_as_non_zero_to_prevent_success_interpretation()
    {
        Assert.NotEqual(0, ExitCodes.ForOutcome("DryRunOnly"));
        Assert.Equal(0, ExitCodes.ForOutcome("AppliedAndRestartRequired"));
    }

    [Theory]
    [InlineData("--transaction-id", "not-a-guid", null)]
    [InlineData("--transaction-id", "00000000-0000-0000-0000-000000000000", "--dry-run")]
    [InlineData("--file", "C:\\plan.json", null)]
    public void CommandLine_rejects_everything_except_one_canonical_transaction_id(string first, string second, string? third)
    {
        var args = third is null ? new[] { first, second } : new[] { first, second, third };

        Assert.False(CommandLine.TryParse(args, out _));
    }

    [Fact]
    public void CommandLine_accepts_only_transaction_id_argument()
    {
        var transactionId = Guid.NewGuid().ToString("D");

        var parsed = CommandLine.TryParse(new[] { "--transaction-id", transactionId }, out var actual);

        Assert.True(parsed);
        Assert.Equal(transactionId, actual);
    }

    private HelperExecutor CreateExecutor(
        ITransactionResultWriter? resultWriter = null,
        IRuntimeSafetyValidator? runtimeSafetyValidator = null,
        IPagefileConfigurationManager? pagefileConfigurationManager = null,
        IVhdxExpander? vhdxExpander = null) => new(
        new TransactionPathResolver(_root),
        new FixedIdentity("S-1-5-21-current"),
        new FixedClock(_now),
        new TestDirectoryGuard(),
        new PlanValidator(),
        runtimeSafetyValidator ?? new PermissiveRuntimeSafetyValidator(),
        pagefileConfigurationManager,
        vhdxExpander,
        resultWriter);

    private async Task WritePlanAsync(string transactionId, ExpansionPlan plan)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath(transactionId))!);
        await File.WriteAllTextAsync(
            Path.Combine(_root, "transactions", transactionId, "plan.json"),
            JsonSerializer.Serialize(plan, JsonDefaults.Options));
    }

    private string ResultPath(string transactionId) => Path.Combine(_root, "transactions", transactionId, "result.json");

    private string LockPath(string transactionId) => Path.Combine(_root, "transactions", transactionId, "execution.lock");

    private string RuntimeSnapshotPath(string transactionId) => Path.Combine(_root, "transactions", transactionId, "pagefile-runtime-snapshot.json");

    private ExpansionPlan BuildPlan(string transactionId) => new(
        transactionId,
        "S-1-5-21-current",
        "1A2B3C4D5E6F7G8H9I0J1K2L3M4N5O6P",
        _now.AddMinutes(10),
        new PagefileTarget("G", "G:\\pagefile.sys", 16384, 24576),
        null,
        57344,
        Guid.NewGuid().ToString("D"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FixedIdentity(string sid) : ICurrentIdentity
    {
        public string UserSid => sid;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class TestDirectoryGuard : ITransactionDirectoryGuard
    {
        public void EnsureSafe(string root, string transactionDirectory) { }
    }

    private sealed class RefusingResultWriter : ITransactionResultWriter
    {
        public Task<bool> TryWriteAsync(string resultPath, TransactionResult result, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class ThrowingResultWriter : ITransactionResultWriter
    {
        public Task<bool> TryWriteAsync(string resultPath, TransactionResult result, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new IOException("simulated private path"));
    }

    private sealed class PermissiveRuntimeSafetyValidator : IRuntimeSafetyValidator
    {
        public void Validate(PagefileTarget target) { }
    }

    private sealed class BlockingRuntimeSafetyValidator : IRuntimeSafetyValidator
    {
        public void Validate(PagefileTarget target) => throw new RuntimeSafetyException("simulated unsafe target");
    }

    private sealed class RecordingPagefileConfigurationManager : IPagefileConfigurationManager
    {
        public bool CaptureCalled { get; private set; }
        public PagefileTarget? AppliedTarget { get; private set; }
        public PagefileConfigurationSnapshot? RestoredSnapshot { get; private set; }

        public PagefileConfigurationSnapshot Capture()
        {
            CaptureCalled = true;
            return new PagefileConfigurationSnapshot(
                AutomaticManagementEnabled: true,
                Settings: Array.Empty<ConfiguredPagefile>());
        }

        public void Apply(PagefileTarget target, PagefileConfigurationSnapshot snapshot)
        {
            AppliedTarget = target;
        }

        public void Restore(PagefileConfigurationSnapshot snapshot)
        {
            RestoredSnapshot = snapshot;
        }
    }

    private sealed class RecordingVhdxExpander : IVhdxExpander
    {
        public PagefileTarget? Target { get; private set; }
        public int? ExpansionMiB { get; private set; }

        public void Expand(PagefileTarget target, int expansionMiB)
        {
            Target = target;
            ExpansionMiB = expansionMiB;
        }
    }
}
