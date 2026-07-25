use std::path::Path;
use thiserror::Error;

#[derive(Debug, Error)]
pub enum ElevationError {
    #[error("管理员帮助程序不存在。")]
    MissingHelper,
    #[error("Windows 拒绝或未能启动管理员帮助程序（ShellExecute 错误码 {0}）。")]
    ShellExecute(isize),
    #[error("MemoryExpand 仅支持 Windows。")]
    #[allow(dead_code)]
    UnsupportedPlatform,
}

pub fn launch(helper_path: &Path, transaction_id: &str) -> Result<(), ElevationError> {
    if !helper_path.is_file() {
        return Err(ElevationError::MissingHelper);
    }

    #[cfg(target_os = "windows")]
    {
        use std::iter::once;
        use windows_sys::Win32::UI::Shell::ShellExecuteW;
        use windows_sys::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;

        fn wide(value: &str) -> Vec<u16> {
            value.encode_utf16().chain(once(0)).collect()
        }

        let verb = wide("runas");
        let file = wide(&helper_path.to_string_lossy());
        let parameters = wide(&format!("--transaction-id {transaction_id}"));
        let result = unsafe {
            ShellExecuteW(
                std::ptr::null_mut(),
                verb.as_ptr(),
                file.as_ptr(),
                parameters.as_ptr(),
                std::ptr::null(),
                SW_SHOWNORMAL,
            )
        };
        if result as isize <= 32 {
            return Err(ElevationError::ShellExecute(result as isize));
        }
        Ok(())
    }

    #[cfg(not(target_os = "windows"))]
    {
        let _ = transaction_id;
        Err(ElevationError::UnsupportedPlatform)
    }
}
