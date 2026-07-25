use serde::Serialize;
use std::process::Command;
use thiserror::Error;

#[derive(Debug, Error)]
pub enum ProbeError {
    #[error("MemoryExpand 仅支持 Windows")]
    #[allow(dead_code)]
    UnsupportedPlatform,
    #[error("无法读取 Windows 系统状态: {0}")]
    Windows(String),
    #[error("Windows 返回的系统状态无效: {0}")]
    Invalid(String),
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct MemorySnapshot {
    pub installed_mib: u64,
    pub available_mib: u64,
    pub committed_mib: u64,
    pub commit_limit_mib: u64,
    pub pagefile_used_mib: u64,
    pub pagefile_allocated_mib: u64,
    pub active_pagefile_path: String,
    pub current_configured_path: String,
    pub target_drive: String,
    pub target_maximum_mib: u64,
    pub target_free_mib: u64,
    pub target_supported: bool,
    pub target_reason: Option<String>,
    pub target_shares_system_disk: bool,
    pub target_vhdx_path: Option<String>,
    pub target_vhdx_size_mib: Option<u64>,
    pub target_vhdx_host_free_mib: Option<u64>,
}

#[derive(Debug, serde::Deserialize)]
#[serde(rename_all = "PascalCase")]
#[allow(non_snake_case)]
struct RawSnapshot {
    TotalVisibleMemorySize: u64,
    FreePhysicalMemory: u64,
    TotalVirtualMemorySize: u64,
    FreeVirtualMemory: u64,
    PageFileUsage: Option<RawPageFile>,
    PageFileSetting: Option<RawPageFileSetting>,
    TargetVolume: Option<RawVolume>,
    TargetSharesSystemDisk: Option<bool>,
}

#[derive(Debug, serde::Deserialize)]
#[serde(rename_all = "PascalCase")]
#[allow(non_snake_case)]
struct RawPageFile { Name: String, AllocatedBaseSize: u64, CurrentUsage: u64 }
#[derive(Debug, serde::Deserialize)]
#[serde(rename_all = "PascalCase")]
#[allow(non_snake_case, dead_code)]
struct RawPageFileSetting { Name: String, MaximumSize: u64 }
#[derive(Debug, serde::Deserialize)]
#[serde(rename_all = "PascalCase")]
#[allow(non_snake_case, dead_code)]
struct RawVolume {
    DeviceID: String,
    FileSystem: Option<String>,
    FreeSpace: Option<u64>,
    DriveType: u64,
    IsOnline: Option<bool>,
    IsReadOnly: Option<bool>,
    IsLocked: Option<bool>,
    VhdxPath: Option<String>,
    VhdxSize: Option<u64>,
    VhdxHostFreeSpace: Option<u64>,
}

fn assess_target_volume(target: Option<&RawVolume>) -> (bool, Option<String>) {
    let Some(volume) = target else {
        return (false, Some("未找到目标盘。".to_string()));
    };
    if volume.FileSystem.as_deref() != Some("NTFS") {
        return (false, Some("目标盘必须为本地 NTFS 卷。".to_string()));
    }
    if volume.DriveType != 3 {
        return (false, Some("目标盘必须是固定本地磁盘。".to_string()));
    }
    if volume.IsOnline != Some(true) {
        return (false, Some("无法确认目标盘当前处于联机状态。".to_string()));
    }
    if volume.IsReadOnly != Some(false) {
        return (false, Some("无法确认目标盘可写。".to_string()));
    }
    if volume.IsLocked != Some(false) {
        return (false, Some("无法确认目标盘已解锁。".to_string()));
    }
    (true, None)
}

pub fn probe() -> Result<MemorySnapshot, ProbeError> {
    #[cfg(not(target_os = "windows"))]
    return Err(ProbeError::UnsupportedPlatform);

    #[cfg(target_os = "windows")]
    {
        let script = r#"
$os = Get-CimInstance Win32_OperatingSystem
$usage = Get-CimInstance Win32_PageFileUsage | Select-Object -First 1
$setting = Get-CimInstance Win32_PageFileSetting | Select-Object -First 1
$target = Get-CimInstance Win32_LogicalDisk -Filter \"DeviceID='G:'\" | Select-Object -First 1
$targetVolume = Get-Volume -DriveLetter 'G' -ErrorAction SilentlyContinue
$targetPartition = Get-Partition -DriveLetter 'G' -ErrorAction SilentlyContinue
$targetDisk = if ($targetPartition) { Get-Disk -Number $targetPartition.DiskNumber -ErrorAction SilentlyContinue } else { $null }
$systemPartition = Get-Partition -DriveLetter 'C' -ErrorAction SilentlyContinue
$systemDisk = if ($systemPartition) { Get-Disk -Number $systemPartition.DiskNumber -ErrorAction SilentlyContinue } else { $null }
$diskImage = if ($targetDisk) { Get-DiskImage -DevicePath ("\\.\PHYSICALDRIVE" + $targetDisk.Number) -ErrorAction SilentlyContinue } else { $null }
$vhdxPath = if ($diskImage -and $diskImage.ImagePath -and $diskImage.ImagePath.EndsWith('.vhdx', [StringComparison]::OrdinalIgnoreCase)) { [string]$diskImage.ImagePath } else { $null }
$vhdxHostFreeSpace = if ($vhdxPath) { $hostDrive = (Split-Path -Qualifier $vhdxPath).TrimEnd(':'); (Get-PSDrive -Name $hostDrive -ErrorAction SilentlyContinue).Free } else { $null }
$bitLockerCommand = Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue
$bitLockerVolume = if ($bitLockerCommand) { Get-BitLockerVolume -MountPoint 'G:' -ErrorAction SilentlyContinue } else { $null }
$targetState = if ($target) {
  [PSCustomObject]@{
    DeviceID=$target.DeviceID; FileSystem=$target.FileSystem; FreeSpace=$target.FreeSpace; DriveType=$target.DriveType;
    IsOnline=if ($targetVolume -and $targetDisk) { [bool](($targetVolume.HealthStatus -eq 'Healthy') -and (-not $targetDisk.IsOffline)) } else { $null };
    IsReadOnly=if ($targetDisk) { [bool]$targetDisk.IsReadOnly } else { $null };
    IsLocked=if ($bitLockerVolume) { [bool]($bitLockerVolume.LockStatus -eq 'Locked') } elseif ($bitLockerCommand) { $false } else { $null };
    VhdxPath=$vhdxPath; VhdxSize=if ($vhdxPath) { [UInt64]$diskImage.Size } else { $null }; VhdxHostFreeSpace=if ($vhdxHostFreeSpace -ne $null) { [UInt64]$vhdxHostFreeSpace } else { $null }
  }
} else { $null }
$sharesSystemDisk = if ($targetDisk -and $systemDisk) { [bool]($targetDisk.Number -eq $systemDisk.Number) } else { $null }
[PSCustomObject]@{
  TotalVisibleMemorySize=[UInt64]$os.TotalVisibleMemorySize; FreePhysicalMemory=[UInt64]$os.FreePhysicalMemory;
  TotalVirtualMemorySize=[UInt64]$os.TotalVirtualMemorySize; FreeVirtualMemory=[UInt64]$os.FreeVirtualMemory;
  PageFileUsage=$usage; PageFileSetting=$setting; TargetVolume=$targetState; TargetSharesSystemDisk=$sharesSystemDisk
} | ConvertTo-Json -Depth 4 -Compress
"#;
        let output = Command::new("powershell.exe")
            .args(["-NoProfile", "-NonInteractive", "-Command", script])
            .output()
            .map_err(|error| ProbeError::Windows(error.to_string()))?;
        if !output.status.success() { return Err(ProbeError::Windows(String::from_utf8_lossy(&output.stderr).trim().to_string())); }
        let raw: RawSnapshot = serde_json::from_slice(&output.stdout).map_err(|error| ProbeError::Invalid(error.to_string()))?;
        let usage = raw.PageFileUsage.ok_or_else(|| ProbeError::Invalid("未找到活动页面文件".to_string()))?;
        let setting = raw.PageFileSetting.unwrap_or(RawPageFileSetting { Name: usage.Name.clone(), MaximumSize: usage.AllocatedBaseSize });
        let target = raw.TargetVolume;
        let (target_supported, target_reason) = assess_target_volume(target.as_ref());
        let target_free_mib = target.as_ref().and_then(|volume| volume.FreeSpace).unwrap_or_default() / 1024 / 1024;
        Ok(MemorySnapshot {
            installed_mib: raw.TotalVisibleMemorySize / 1024, available_mib: raw.FreePhysicalMemory / 1024,
            committed_mib: (raw.TotalVirtualMemorySize.saturating_sub(raw.FreeVirtualMemory)) / 1024,
            commit_limit_mib: raw.TotalVirtualMemorySize / 1024, pagefile_used_mib: usage.CurrentUsage,
            pagefile_allocated_mib: usage.AllocatedBaseSize, active_pagefile_path: usage.Name,
            current_configured_path: setting.Name, target_drive: "G".to_string(), target_maximum_mib: 24 * 1024,
            target_free_mib, target_supported, target_reason,
            target_shares_system_disk: raw.TargetSharesSystemDisk.unwrap_or(true),
            target_vhdx_path: target.as_ref().and_then(|volume| volume.VhdxPath.clone()),
            target_vhdx_size_mib: target.as_ref().and_then(|volume| volume.VhdxSize).map(|size| size / 1024 / 1024),
            target_vhdx_host_free_mib: target.as_ref().and_then(|volume| volume.VhdxHostFreeSpace).map(|size| size / 1024 / 1024),
        })
    }
}

#[cfg(test)]
mod tests {
    use super::{assess_target_volume, RawVolume};

    fn healthy_volume() -> RawVolume {
        RawVolume {
            DeviceID: "G:".to_string(),
            FileSystem: Some("NTFS".to_string()),
            FreeSpace: Some(80 * 1024 * 1024 * 1024),
            DriveType: 3,
            IsOnline: Some(true),
            IsReadOnly: Some(false),
            IsLocked: Some(false),
            VhdxPath: None,
            VhdxSize: None,
            VhdxHostFreeSpace: None,
        }
    }

    #[test]
    fn target_assessment_rejects_an_unknown_lock_state() {
        let mut volume = healthy_volume();
        volume.IsLocked = None;

        assert_eq!(
            assess_target_volume(Some(&volume)),
            (false, Some("无法确认目标盘已解锁。".to_string()))
        );
    }

    #[test]
    fn target_assessment_accepts_a_confirmed_healthy_local_ntfs_volume() {
        assert_eq!(assess_target_volume(Some(&healthy_volume())), (true, None));
    }
}
