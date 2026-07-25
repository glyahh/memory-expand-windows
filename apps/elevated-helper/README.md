# MemoryExpand elevated helper

This is the one-shot Windows helper boundary for MemoryExpand. Its command line is intentionally limited to:

```text
MemoryExpand.ElevatedHelper --transaction-id <canonical-guid>
```

It reads only `%LOCALAPPDATA%\\MemoryExpand\\transactions\\<transaction-id>\\plan.json`. After the transaction directory passes ownership/ACL/reparse-point checks, it atomically creates `execution.lock` with `FileMode.CreateNew` before reading or validating the plan. It then writes a single non-reusable `result.json` with `FileMode.CreateNew` whenever the guarded storage remains writable. It validates the transaction id, plan owner SID, expiry (maximum 30 minutes), nonce shape, snapshot id, target path and pagefile/VHDX size bounds before producing a result.

## Execution boundary

The helper is launched only through Windows UAC with one canonical transaction id. It revalidates the transaction storage, owner SID, plan expiry, target volume and free space before every system change. It saves `pagefile-runtime-snapshot.json` with `FileMode.CreateNew`, then:

- optionally expands an already-mounted VHDX by the exact plan-authorized increment and extends its partition;
- writes the target Windows pagefile setting through WMI;
- removes only previous pagefile settings after the target setting has been created or updated;
- writes `result.json` as `AppliedAndRestartRequired` or `RestoreAppliedAndRestartRequired`.

The desktop process does not treat UAC launch as success. It reads the result file and, on the next start, verifies the active pagefile path and allocated size before showing completion. Failed preflight, cancellation and runtime errors never produce a completed state.

## V1 UAC limitation

V1 supports only UAC consent by the same Windows user who created the transaction. Entering different administrator credentials fails safely until a future, separately reviewed secure initiator-path binding exists. Parent ACL and TOCTOU hardening are also explicit preconditions for any real privileged executor; they are intentionally out of scope for this non-destructive scaffold.

The helper has no free-form command mode: pagefile paths are plan-validated, VHDX discovery is read-only and fixed, and DiskPart receives only the mounted VHDX path and size obtained from that discovery. It must retain the existing transaction and replay validation before accessing any system-changing API.

## Test command

```powershell
dotnet test .\tests\MemoryExpand.ElevatedHelper.Tests.csproj
```
