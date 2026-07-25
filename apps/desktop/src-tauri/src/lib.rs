mod elevation;
mod system_probe;
mod transaction_store;

use serde::Deserialize;
use tauri::{AppHandle, Manager, State};
use transaction_store::TransactionStore;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct PagefileTarget {
    drive_letter: String,
    pagefile_path: String,
    initial_size_mib: u64,
    maximum_size_mib: u64,
}

#[derive(Debug, serde::Serialize)]
#[serde(rename_all = "camelCase")]
struct ConfigurationRequest {
    transaction_id: String,
    state: String,
}

fn elevated_helper_path(app: &AppHandle) -> Result<std::path::PathBuf, String> {
    let resource_dir = app.path().resource_dir().map_err(|error| error.to_string())?;
    [
        resource_dir.join("MemoryExpand.ElevatedHelper.exe"),
        resource_dir.join("resources").join("MemoryExpand.ElevatedHelper.exe"),
    ]
    .into_iter()
    .find(|path| path.is_file())
    .ok_or_else(|| "管理员帮助程序不存在。".to_string())
}

#[tauri::command]
fn probe_system() -> Result<system_probe::MemorySnapshot, String> {
    system_probe::probe().map_err(|error| error.to_string())
}

#[tauri::command]
fn sample_memory() -> Result<system_probe::MemorySnapshot, String> {
    system_probe::probe().map_err(|error| error.to_string())
}

#[tauri::command]
fn list_transactions(store: State<'_, TransactionStore>) -> Result<Vec<transaction_store::TransactionSummary>, String> {
    store.list().map_err(|error| error.to_string())
}

#[tauri::command]
fn request_configuration(
    target: PagefileTarget,
    store: State<'_, TransactionStore>,
    app: AppHandle,
) -> Result<ConfigurationRequest, String> {
    let snapshot = system_probe::probe().map_err(|error| error.to_string())?;
    let plan = store.create_plan(&target, &snapshot).map_err(|error| error.to_string())?;
    let helper_path = match elevated_helper_path(&app) {
        Ok(path) => path,
        Err(message) => {
            let _ = store.record_launch_failure(&plan.transaction_id, &message);
            return Err(message);
        }
    };
    if let Err(error) = elevation::launch(&helper_path, &plan.transaction_id) {
        let message = error.to_string();
        let _ = store.record_launch_failure(&plan.transaction_id, &message);
        return Err(message);
    }
    Ok(ConfigurationRequest {
        transaction_id: plan.transaction_id,
        state: "AwaitingUac".to_string(),
    })
}

#[tauri::command]
fn request_recovery(
    original_transaction_id: String,
    store: State<'_, TransactionStore>,
    app: AppHandle,
) -> Result<ConfigurationRequest, String> {
    let plan = store.create_recovery_plan(&original_transaction_id).map_err(|error| error.to_string())?;
    let helper_path = match elevated_helper_path(&app) {
        Ok(path) => path,
        Err(message) => {
            let _ = store.record_launch_failure(&plan.transaction_id, &message);
            return Err(message);
        }
    };
    if let Err(error) = elevation::launch(&helper_path, &plan.transaction_id) {
        let message = error.to_string();
        let _ = store.record_launch_failure(&plan.transaction_id, &message);
        return Err(message);
    }
    Ok(ConfigurationRequest {
        transaction_id: plan.transaction_id,
        state: "AwaitingUac".to_string(),
    })
}

#[tauri::command]
fn read_transaction_result(
    transaction_id: String,
    store: State<'_, TransactionStore>,
) -> Result<Option<transaction_store::StoredResult>, String> {
    store.read_result(&transaction_id).map_err(|error| error.to_string())
}

pub fn run() {
    let store = TransactionStore::default();
    if let Ok(snapshot) = system_probe::probe() {
        let _ = store.verify_pending(&snapshot);
    }
    tauri::Builder::default()
        .manage(store)
        .invoke_handler(tauri::generate_handler![probe_system, sample_memory, list_transactions, request_configuration, request_recovery, read_transaction_result])
        .run(tauri::generate_context!())
        .expect("error while running MemoryExpand");
}
