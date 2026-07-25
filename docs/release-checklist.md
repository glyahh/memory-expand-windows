# MemoryExpand 发布检查清单

## 构建与测试

- [ ] `pnpm test` 通过。
- [ ] `pnpm --dir apps/desktop build` 通过。
- [ ] `cargo test --manifest-path apps/desktop/src-tauri/Cargo.toml` 通过。
- [ ] `dotnet test apps/elevated-helper/tests/MemoryExpand.ElevatedHelper.Tests.csproj` 通过。
- [ ] 自包含 Helper 已发布到 `apps/desktop/src-tauri/resources/MemoryExpand.ElevatedHelper.exe`。
- [ ] `pnpm --dir apps/desktop tauri build` 已生成 NSIS 安装包。

## 可还原 Windows 虚拟机

- [ ] 默认 C 盘页面文件迁移至本地 NTFS G 盘：UAC、重启、运行时路径与大小均验证。
- [ ] C 与 G 同物理盘：UI 提示仅释放 C 盘空间，不承诺独立 I/O。
- [ ] 已挂载 G/VHDX：VHDX 容量和 NTFS 分区按计划扩展，宿主盘空间不足时阻止。
- [ ] 非 NTFS、网络盘、可移动盘、只读盘、锁定卷与空间不足卷均拒绝。
- [ ] UAC 取消、Helper 启动失败、页面文件写入失败、VHDX 扩容失败均留下失败或恢复记录。
- [ ] 重启后未生效进入 `RecoveryRequired`；恢复后重启验证为 `Restored`。

## 发布

- [ ] 主程序、Helper 和安装程序完成 Authenticode 签名。
- [ ] 生成 NSIS EXE、portable ZIP、SHA-256 清单与发布说明。
- [ ] 在干净 Windows 10/11 x64 系统完成安装、启动与卸载测试。
