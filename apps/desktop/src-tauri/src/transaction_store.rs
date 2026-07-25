use crate::{system_probe::MemorySnapshot, PagefileTarget};
use serde::{Deserialize, Serialize};
use std::{env, fs, io, path::PathBuf, process::Command};
use time::{format_description::well_known::Rfc3339, Duration, OffsetDateTime};
use thiserror::Error;
use uuid::Uuid;

#[derive(Debug, Error)]
pub enum StoreError { #[error("无法保存本地事务: {0}")] Io(#[from] io::Error), #[error("计划无效: {0}")] Invalid(String) }

#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StoredPlan {
    pub transaction_id: String,
    pub owner_sid: String,
    pub nonce: String,
    pub expires_at_utc: String,
    pub target: StoredTarget,
    pub expected_vhdx_expansion_mib: Option<u64>,
    pub expected_commit_limit_mib: u64,
    pub snapshot_id: String,
    pub state: String,
    pub operation: Option<String>,
    pub restore_snapshot: Option<StoredPagefileSnapshot>,
}
#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StoredTarget { pub drive_letter: String, pub pagefile_path: String, pub initial_size_mib: u64, pub maximum_size_mib: u64 }
#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StoredPagefileSnapshot {
    pub automatic_management_enabled: bool,
    pub settings: Vec<StoredConfiguredPagefile>,
}
#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StoredConfiguredPagefile {
    pub name: String,
    pub initial_size_mib: u64,
    pub maximum_size_mib: u64,
}
#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TransactionSummary { pub id: String, pub occurred_at: String, pub title: String, pub detail: String, pub state: String }
#[derive(Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StoredResult {
    pub transaction_id: String,
    pub state: String,
    pub outcome: String,
    pub message: String,
    pub completed_at_utc: String,
    pub succeeded: bool,
    pub execution_mode: String,
    pub windows_configuration_applied: bool,
    pub error_code: Option<String>,
}

#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct VerificationRecord {
    state: String,
    outcome: String,
    message: String,
    verified_at_utc: String,
}

pub struct TransactionStore { root: PathBuf }
impl Default for TransactionStore { fn default() -> Self { Self { root: env::var_os("LOCALAPPDATA").map(PathBuf::from).unwrap_or_else(env::temp_dir).join("MemoryExpand").join("transactions") } } }
impl TransactionStore {
    pub fn create_plan(&self, target: &PagefileTarget, snapshot: &MemorySnapshot) -> Result<StoredPlan, StoreError> {
        if !snapshot.target_supported { return Err(StoreError::Invalid(snapshot.target_reason.clone().unwrap_or_else(|| "目标盘不可用".to_string()))); }
        let drive = target.drive_letter.trim_end_matches(':').to_ascii_uppercase();
        if drive.len() != 1 || !drive.as_bytes()[0].is_ascii_uppercase() || target.pagefile_path != format!("{}:\\pagefile.sys", drive) { return Err(StoreError::Invalid("页面文件路径不在允许范围内".to_string())); }
        if target.initial_size_mib == 0 || target.maximum_size_mib < target.initial_size_mib || target.maximum_size_mib > snapshot.target_free_mib { return Err(StoreError::Invalid("页面文件大小超出可用范围".to_string())); }
        let expected_vhdx_expansion_mib = snapshot.target_vhdx_size_mib.map(|current_size| {
            let headroom = std::cmp::max(8 * 1024, (target.maximum_size_mib + 3) / 4);
            let required_size = target.maximum_size_mib + headroom;
            required_size.saturating_sub(current_size)
        }).filter(|expansion| *expansion > 0);
        if let Some(expansion) = expected_vhdx_expansion_mib {
            let host_free = snapshot.target_vhdx_host_free_mib.ok_or_else(|| StoreError::Invalid("无法确认 VHDX 宿主盘可用空间".to_string()))?;
            if expansion > host_free {
                return Err(StoreError::Invalid("VHDX 宿主盘可用空间不足".to_string()));
            }
        }
        let now = OffsetDateTime::now_utc();
        let transaction_id = Uuid::new_v4().to_string();
        let snapshot_id = Uuid::new_v4().to_string();
        let plan = StoredPlan {
            transaction_id: transaction_id.clone(), owner_sid: current_user_sid()?, nonce: Uuid::new_v4().to_string(),
            expires_at_utc: (now + Duration::minutes(30)).format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?,
            target: StoredTarget { drive_letter: drive, pagefile_path: target.pagefile_path.clone(), initial_size_mib: target.initial_size_mib, maximum_size_mib: target.maximum_size_mib },
            expected_vhdx_expansion_mib, expected_commit_limit_mib: snapshot.commit_limit_mib, snapshot_id: snapshot_id.clone(), state: "AwaitingUac".to_string(),
            operation: Some("Configure".to_string()), restore_snapshot: None,
        };
        let directory = self.root.join(&plan.transaction_id); fs::create_dir_all(&directory)?;
        let snapshot = serde_json::json!({ "snapshotId": snapshot_id, "capturedAtUtc": now.format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?, "activePagefilePath": snapshot.active_pagefile_path, "pagefileAllocatedMiB": snapshot.pagefile_allocated_mib });
        fs::write(directory.join("snapshot.json"), serde_json::to_vec_pretty(&snapshot).map_err(|error| StoreError::Invalid(error.to_string()))?)?;
        fs::write(directory.join("plan.json"), serde_json::to_vec_pretty(&plan).map_err(|error| StoreError::Invalid(error.to_string()))?)?;
        Ok(plan)
    }

    pub fn create_recovery_plan(&self, original_transaction_id: &str) -> Result<StoredPlan, StoreError> {
        let original_id = Uuid::parse_str(original_transaction_id).map_err(|_| StoreError::Invalid("原始事务编号无效".to_string()))?;
        let original_directory = self.root.join(original_id.to_string());
        let original_plan: StoredPlan = serde_json::from_slice(&fs::read(original_directory.join("plan.json"))?)
            .map_err(|error| StoreError::Invalid(format!("原始事务计划无效: {error}")))?;
        let restore_snapshot: StoredPagefileSnapshot = serde_json::from_slice(&fs::read(original_directory.join("pagefile-runtime-snapshot.json"))?)
            .map_err(|error| StoreError::Invalid(format!("原始页面文件快照无效: {error}")))?;
        let fallback = restore_snapshot.settings.first()
            .ok_or_else(|| StoreError::Invalid("自动管理页面文件无法生成恢复计划。".to_string()))?;
        let drive_letter = fallback.name.chars().next()
            .filter(|value| value.is_ascii_alphabetic())
            .ok_or_else(|| StoreError::Invalid("原始页面文件路径无效。".to_string()))?
            .to_ascii_uppercase().to_string();
        if fallback.initial_size_mib == 0 || fallback.maximum_size_mib < fallback.initial_size_mib {
            return Err(StoreError::Invalid("原始页面文件大小无效。".to_string()));
        }
        let now = OffsetDateTime::now_utc();
        let transaction_id = Uuid::new_v4().to_string();
        let snapshot_id = Uuid::new_v4().to_string();
        let plan = StoredPlan {
            transaction_id: transaction_id.clone(), owner_sid: current_user_sid()?, nonce: Uuid::new_v4().to_string(),
            expires_at_utc: (now + Duration::minutes(30)).format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?,
            target: StoredTarget { drive_letter, pagefile_path: fallback.name.clone(), initial_size_mib: fallback.initial_size_mib, maximum_size_mib: fallback.maximum_size_mib },
            expected_vhdx_expansion_mib: None, expected_commit_limit_mib: original_plan.expected_commit_limit_mib,
            snapshot_id, state: "AwaitingUac".to_string(), operation: Some("Restore".to_string()), restore_snapshot: Some(restore_snapshot),
        };
        let directory = self.root.join(&plan.transaction_id); fs::create_dir_all(&directory)?;
        fs::write(directory.join("plan.json"), serde_json::to_vec_pretty(&plan).map_err(|error| StoreError::Invalid(error.to_string()))?)?;
        Ok(plan)
    }
    pub fn list(&self) -> Result<Vec<TransactionSummary>, StoreError> {
        if !self.root.exists() { return Ok(Vec::new()); }
        let mut summaries = Vec::new();
        for entry in fs::read_dir(&self.root)? { let entry = entry?; let directory = entry.path(); let path = directory.join("plan.json"); if !path.exists() { continue; }
            if let Ok(plan) = serde_json::from_slice::<StoredPlan>(&fs::read(path)?) {
                let verification_path = directory.join("verification.json");
                let verification = if verification_path.exists() {
                    serde_json::from_slice::<VerificationRecord>(&fs::read(verification_path)?) .ok()
                } else { None };
                let result_path = directory.join("result.json");
                let result = if result_path.exists() { serde_json::from_slice::<StoredResult>(&fs::read(result_path)?).ok() } else { None };
                let state = verification.as_ref().map(|record| record.state.clone()).or_else(|| result.as_ref().map(|record| record.state.clone())).unwrap_or(plan.state.clone());
                let title = verification.as_ref().map(|record| record.outcome.clone()).or_else(|| result.as_ref().map(|record| record.outcome.clone())).unwrap_or_else(|| "扩容方案已生成".to_string());
                let detail = verification.as_ref().map(|record| record.message.clone()).or_else(|| result.as_ref().map(|record| record.message.clone())).unwrap_or_else(|| format!("目标：{} 盘 {} MiB", plan.target.drive_letter, plan.target.maximum_size_mib));
                summaries.push(TransactionSummary { id: plan.transaction_id, occurred_at: "本机记录".to_string(), title, detail, state });
            }
        }
        Ok(summaries)
    }

    pub fn verify_pending(&self, snapshot: &MemorySnapshot) -> Result<(), StoreError> {
        if !self.root.exists() {
            return Ok(());
        }
        for entry in fs::read_dir(&self.root)? {
            let directory = entry?.path();
            let plan_path = directory.join("plan.json");
            let result_path = directory.join("result.json");
            let verification_path = directory.join("verification.json");
            if !plan_path.exists() || !result_path.exists() || verification_path.exists() {
                continue;
            }
            let plan: StoredPlan = serde_json::from_slice(&fs::read(plan_path)?)
                .map_err(|error| StoreError::Invalid(format!("事务计划无效: {error}")))?;
            let result: StoredResult = serde_json::from_slice(&fs::read(result_path)?)
                .map_err(|error| StoreError::Invalid(format!("事务结果无效: {error}")))?;
            let is_restore = result.outcome == "RestoreAppliedAndRestartRequired";
            if (result.outcome != "AppliedAndRestartRequired" && !is_restore) || !result.windows_configuration_applied {
                continue;
            }
            let expected_path = plan.target.pagefile_path.to_ascii_lowercase();
            let active_path = snapshot.active_pagefile_path.to_ascii_lowercase();
            let completed = active_path == expected_path && snapshot.pagefile_allocated_mib >= plan.target.initial_size_mib;
            let record = if completed {
                VerificationRecord {
                    state: if is_restore { "Restored".to_string() } else { "Completed".to_string() },
                    outcome: if is_restore { "恢复已生效".to_string() } else { "配置已生效".to_string() },
                    message: if is_restore { "已在重启后确认原始页面文件设置。".to_string() } else { "已在重启后确认实际页面文件位置与大小。".to_string() },
                    verified_at_utc: OffsetDateTime::now_utc().format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?,
                }
            } else {
                VerificationRecord {
                    state: "RecoveryRequired".to_string(),
                    outcome: "重启后未生效".to_string(),
                    message: "实际页面文件与本次目标不一致，请查看恢复设置。".to_string(),
                    verified_at_utc: OffsetDateTime::now_utc().format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?,
                }
            };
            let mut file = fs::OpenOptions::new().write(true).create_new(true).open(verification_path)?;
            serde_json::to_writer_pretty(&mut file, &record).map_err(|error| StoreError::Invalid(error.to_string()))?;
        }
        Ok(())
    }

    pub fn read_result(&self, transaction_id: &str) -> Result<Option<StoredResult>, StoreError> {
        let id = Uuid::parse_str(transaction_id).map_err(|_| StoreError::Invalid("事务编号无效".to_string()))?;
        let canonical_id = id.to_string();
        if canonical_id != transaction_id.to_ascii_lowercase() {
            return Err(StoreError::Invalid("事务编号无效".to_string()));
        }
        let path = self.root.join(canonical_id).join("result.json");
        if !path.exists() {
            return Ok(None);
        }
        let contents = fs::read(path)?;
        let result = serde_json::from_slice(&contents)
            .map_err(|error| StoreError::Invalid(format!("事务结果无效: {error}")))?;
        Ok(Some(result))
    }

    pub fn record_launch_failure(&self, transaction_id: &str, message: &str) -> Result<(), StoreError> {
        let id = Uuid::parse_str(transaction_id).map_err(|_| StoreError::Invalid("事务编号无效".to_string()))?;
        let directory = self.root.join(id.to_string());
        let result_path = directory.join("result.json");
        let result = StoredResult {
            transaction_id: id.to_string(), state: "PreflightBlocked".to_string(), outcome: "UacNotStarted".to_string(),
            message: message.to_string(), completed_at_utc: OffsetDateTime::now_utc().format(&Rfc3339).map_err(|error| StoreError::Invalid(error.to_string()))?,
            succeeded: false, execution_mode: "DryRunOnly".to_string(), windows_configuration_applied: false, error_code: Some("UAC_NOT_STARTED".to_string()),
        };
        let mut file = fs::OpenOptions::new().write(true).create_new(true).open(result_path)?;
        serde_json::to_writer_pretty(&mut file, &result).map_err(|error| StoreError::Invalid(error.to_string()))?;
        Ok(())
    }
}

#[cfg(target_os = "windows")]
fn current_user_sid() -> Result<String, StoreError> {
    let output = Command::new("whoami.exe").args(["/user", "/fo", "csv", "/nh"]).output().map_err(StoreError::Io)?;
    if !output.status.success() { return Err(StoreError::Invalid("无法读取当前 Windows 用户 SID".to_string())); }
    let text = String::from_utf8_lossy(&output.stdout);
    let sid = text.trim().trim_matches('"').split("\",\"").nth(1).map(str::to_string).filter(|value| value.starts_with("S-"));
    sid.ok_or_else(|| StoreError::Invalid("无法解析当前 Windows 用户 SID".to_string()))
}

#[cfg(not(target_os = "windows"))]
fn current_user_sid() -> Result<String, StoreError> { Err(StoreError::Invalid("MemoryExpand 仅支持 Windows".to_string())) }

#[cfg(test)]
mod tests {
    use super::*;

    fn snapshot(active_pagefile_path: &str, pagefile_allocated_mib: u64) -> MemorySnapshot {
        MemorySnapshot {
            installed_mib: 32 * 1024,
            available_mib: 8 * 1024,
            committed_mib: 16 * 1024,
            commit_limit_mib: 48 * 1024,
            pagefile_used_mib: 1024,
            pagefile_allocated_mib,
            active_pagefile_path: active_pagefile_path.to_string(),
            current_configured_path: active_pagefile_path.to_string(),
            target_drive: "G".to_string(),
            target_maximum_mib: 24 * 1024,
            target_free_mib: 80 * 1024,
            target_supported: true,
            target_reason: None,
            target_shares_system_disk: false,
            target_vhdx_path: None,
            target_vhdx_size_mib: None,
            target_vhdx_host_free_mib: None,
        }
    }

    fn write_pending_transaction(root: &std::path::Path, transaction_id: &str, outcome: &str) {
        let directory = root.join(transaction_id);
        fs::create_dir_all(&directory).unwrap();
        let plan = StoredPlan {
            transaction_id: transaction_id.to_string(), owner_sid: "S-1-test".to_string(), nonce: "nonce".to_string(),
            expires_at_utc: "2026-07-25T00:00:00Z".to_string(),
            target: StoredTarget { drive_letter: "G".to_string(), pagefile_path: "G:\\pagefile.sys".to_string(), initial_size_mib: 16 * 1024, maximum_size_mib: 24 * 1024 },
            expected_vhdx_expansion_mib: None, expected_commit_limit_mib: 48 * 1024, snapshot_id: Uuid::new_v4().to_string(),
            state: "RestartRequired".to_string(), operation: Some("Configure".to_string()), restore_snapshot: None,
        };
        let result = StoredResult {
            transaction_id: transaction_id.to_string(), state: "RestartRequired".to_string(), outcome: outcome.to_string(),
            message: "applied".to_string(), completed_at_utc: "2026-07-25T00:00:00Z".to_string(), succeeded: true,
            execution_mode: "Applied".to_string(), windows_configuration_applied: true, error_code: None,
        };
        fs::write(directory.join("plan.json"), serde_json::to_vec(&plan).unwrap()).unwrap();
        fs::write(directory.join("result.json"), serde_json::to_vec(&result).unwrap()).unwrap();
    }

    #[test]
    fn restart_verifier_marks_only_the_actual_target_as_completed() {
        let root = std::env::temp_dir().join(format!("memory-expand-test-{}", Uuid::new_v4()));
        let transaction_id = Uuid::new_v4().to_string();
        write_pending_transaction(&root, &transaction_id, "AppliedAndRestartRequired");
        let store = TransactionStore { root: root.clone() };

        store.verify_pending(&snapshot("G:\\pagefile.sys", 16 * 1024)).unwrap();

        let verification: VerificationRecord = serde_json::from_slice(&fs::read(root.join(&transaction_id).join("verification.json")).unwrap()).unwrap();
        assert_eq!(verification.state, "Completed");
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn restart_verifier_marks_a_mismatched_runtime_path_as_recovery_required() {
        let root = std::env::temp_dir().join(format!("memory-expand-test-{}", Uuid::new_v4()));
        let transaction_id = Uuid::new_v4().to_string();
        write_pending_transaction(&root, &transaction_id, "AppliedAndRestartRequired");
        let store = TransactionStore { root: root.clone() };

        store.verify_pending(&snapshot("C:\\pagefile.sys", 16 * 1024)).unwrap();

        let verification: VerificationRecord = serde_json::from_slice(&fs::read(root.join(&transaction_id).join("verification.json")).unwrap()).unwrap();
        assert_eq!(verification.state, "RecoveryRequired");
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn restart_verifier_marks_a_verified_restore_as_restored() {
        let root = std::env::temp_dir().join(format!("memory-expand-test-{}", Uuid::new_v4()));
        let transaction_id = Uuid::new_v4().to_string();
        write_pending_transaction(&root, &transaction_id, "RestoreAppliedAndRestartRequired");
        let store = TransactionStore { root: root.clone() };

        store.verify_pending(&snapshot("G:\\pagefile.sys", 16 * 1024)).unwrap();

        let verification: VerificationRecord = serde_json::from_slice(&fs::read(root.join(&transaction_id).join("verification.json")).unwrap()).unwrap();
        assert_eq!(verification.state, "Restored");
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn launch_failure_is_persisted_as_a_non_successful_result() {
        let root = std::env::temp_dir().join(format!("memory-expand-test-{}", Uuid::new_v4()));
        let transaction_id = Uuid::new_v4().to_string();
        fs::create_dir_all(root.join(&transaction_id)).unwrap();
        let store = TransactionStore { root: root.clone() };

        store.record_launch_failure(&transaction_id, "UAC was cancelled").unwrap();

        let result = store.read_result(&transaction_id).unwrap().unwrap();
        assert_eq!(result.outcome, "UacNotStarted");
        assert!(!result.windows_configuration_applied);
        fs::remove_dir_all(root).unwrap();
    }
}
