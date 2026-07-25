# MemoryExpand

MemoryExpand is an experimental Windows desktop utility for pagefile configuration, memory telemetry, transaction tracking, restart verification, and recovery workflows.

> **Experimental Preview**
> This project is in an early validation phase. System-level behavior and compatibility coverage are still evolving; it is intended for controlled evaluation rather than production deployment.

## Overview

MemoryExpand targets Windows 10/11 x64. The main application stays unprivileged. After the user confirms a configuration, Windows starts a fixed .NET elevated helper through UAC. The helper accepts only a transaction ID and reads the associated plan from the protected `%LOCALAPPDATA%\MemoryExpand\transactions` directory.

## Current Capabilities

- Inspect physical memory, committed memory, pagefiles, target volumes, physical-disk relationships, and VHDX host capacity.
- Block unsupported target volumes, including non-NTFS, non-fixed, offline, read-only, locked, and space-constrained volumes.
- Preserve a non-overwritable runtime snapshot before pagefile configuration changes.
- Support pagefile migration, planned expansion of existing mounted VHDX volumes, post-restart verification, and recovery transactions.
- Keep hardware, process, disk, and log data local to the device.

A configuration is reported as complete only after the post-restart runtime pagefile path and size match the transaction plan. Preflight failures, UAC cancellation, and execution failures are never presented as success.

## Architecture

- **Vue 3 + Naive UI + ECharts:** desktop interface, monitoring, history, and help views.
- **Tauri 2 + Rust:** native host, read-only system probing, IPC, transaction storage, UAC launch, and restart verification.
- **.NET 8 Elevated Helper:** narrowly scoped one-shot Windows configuration executor.

## Build From Source

Prerequisites: Node.js with pnpm, Rust stable, .NET 8 SDK, Visual Studio C++ Build Tools, NSIS, and WebView2 Runtime for execution.

```powershell
pnpm install
pnpm test
cargo test --manifest-path apps/desktop/src-tauri/Cargo.toml
dotnet test apps/elevated-helper/tests/MemoryExpand.ElevatedHelper.Tests.csproj
.\scripts\build-windows.ps1
```

`build-windows.ps1` publishes the .NET Helper from source before Tauri packages the desktop application. Generated binaries are intentionally excluded from source control.

## Release Status

The v0.1.0 release is an experimental preview. It has automated test coverage and packaging checks, but it has not yet completed end-to-end validation of real pagefile migration, VHDX expansion, restart verification, and recovery in a restorable Windows virtual machine. Release binaries are not Authenticode-signed.
