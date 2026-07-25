<div align="center">
  <img src="apps/desktop/src-tauri/icons/128x128.png" alt="MemoryExpand" width="112" height="112" />

  <h1>MemoryExpand</h1>
  <p><strong>Windows 页面文件编排与内存可观测性工具</strong></p>
  <p>为 Windows 10/11 提供受控的页面文件配置、内存监控、重启验证与恢复事务。</p>

  <p>
    <a href="https://github.com/glyahh/memory-expand-windows/releases"><img src="https://img.shields.io/github/v/release/glyahh/memory-expand-windows?include_prereleases&display_name=release&style=flat-square&label=Preview" alt="Preview Release" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D4?style=flat-square" alt="Windows 10/11" />
    <img src="https://img.shields.io/badge/Desktop-Tauri%202-24C8DB?style=flat-square" alt="Tauri 2" />
    <img src="https://img.shields.io/badge/Runtime-.NET%208-512BD4?style=flat-square" alt=".NET 8" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache--2.0-D22128?style=flat-square" alt="Apache 2.0" /></a>
  </p>

  <p>
    <a href="#核心能力">核心能力</a> ·
    <a href="#工作流">工作流</a> ·
    <a href="#架构">架构</a> ·
    <a href="#下载与运行">下载与运行</a> ·
    <a href="#从源码构建">从源码构建</a>
  </p>
</div>

---

> **Technical Preview**
>
> MemoryExpand is progressing through a staged Windows validation program covering storage topology, elevation boundaries, restart verification, and recovery workflows. The current preview is intended for engineering evaluation on Windows 10/11 x64.

## 核心能力

| 能力 | 说明 |
| --- | --- |
| 页面文件策略 | 读取当前页面文件状态，生成目标卷与容量计划，并在写入前完成预检。 |
| 目标卷防护 | 拒绝非 NTFS、非固定盘、离线、只读、锁定或空间不足的目标卷。 |
| VHDX 感知 | 识别既有已挂载 VHDX、宿主盘容量和 C/目标卷的物理盘关系。 |
| 重启后验证 | 只以重启后的实际页面文件路径与大小作为生效依据。 |
| 恢复事务 | 在系统变更前保存快照；失败或未验证生效时提供恢复路径。 |
| 内存监控 | 展示物理内存、提交空间、页面文件与短期趋势数据。 |

### 产品边界

- 产品围绕 Windows 页面文件与提交空间策略进行配置、观测和验证。
- 当系统实际发生换页时，磁盘访问速度仍低于内存；它的目标是降低内存不足风险，而不是替代内存条。
- C 盘和目标盘位于同一物理磁盘时，产品只释放 C 盘空间，不承诺独立 I/O 性能。
- 不创建服务、计划任务或常驻管理员进程；设备数据与操作记录默认保留在本机。

## 工作流

```text
探测系统状态 -> 生成配置计划 -> 安全预检 -> 用户确认 / UAC
      -> 一次性 Helper 写入配置 -> 重启 -> 运行时验证 -> 完成或恢复
```

每一步均有明确状态。预检失败、用户取消 UAC、Helper 写入失败或重启后状态不匹配时，界面不会把操作显示为成功。

## 架构

```mermaid
flowchart LR
    UI[Vue 3 Desktop UI] --> Host[Tauri 2 / Rust Host]
    Host --> Probe[SystemProbe]
    Host --> Policy[PolicyEngine + SafetyValidator]
    Host --> Store[Local Transaction Store]
    Host -->|UAC: transaction ID only| Helper[.NET 8 Elevated Helper]
    Helper --> Windows[Windows Pagefile / VHDX APIs]
    Windows --> Verify[Restart Verifier]
    Verify --> Store
    Store --> UI
```

### 最小权限设计

主程序只读取系统状态和管理本地事务。只有用户确认系统变更后，Windows 才会通过 UAC 启动一次性 .NET Helper。Helper 仅接受事务 ID，并重新校验用户 SID、nonce、过期时间、目录 ACL、实时卷状态和空间条件；它不接受任意 PowerShell、路径或命令行参数。

## 下载与运行

前往 [Releases](https://github.com/glyahh/memory-expand-windows/releases) 获取当前预览版：

- `MemoryExpand-0.1.0-x64-setup.exe`：Windows 当前用户安装包。
- `MemoryExpand-0.1.0-x64-portable.zip`：便携版；解压后保持 `MemoryExpand.exe` 与 `resources` 目录的相对位置不变。
- `SHA256SUMS.txt`：发布文件的 SHA-256 校验值。

运行条件：Windows 10/11 x64，以及 Microsoft Edge WebView2 Runtime。读取与监控不需要管理员权限；确认系统配置时才会请求 UAC。

## 从源码构建

### 前置条件

- Node.js 与 pnpm
- Rust stable
- .NET 8 SDK
- Visual Studio C++ Build Tools
- NSIS
- WebView2 Runtime（运行桌面程序时需要）

```powershell
pnpm install
pnpm test
cargo test --manifest-path apps/desktop/src-tauri/Cargo.toml
dotnet test apps/elevated-helper/tests/MemoryExpand.ElevatedHelper.Tests.csproj
.\scripts\build-windows.ps1
```

`build-windows.ps1` 会先从 .NET 源码发布一次性 Helper，再由 Tauri 生成 Windows 包。生成的 EXE、PDB、`node_modules` 和构建产物均不进入源码控制。

## 工程验证轨道

| 项目 | 状态 |
| --- | --- |
| 前端、Rust、.NET 单元测试 | 已完成自动化覆盖与构建检查 |
| 安装包与便携包 | 已生成并附带 SHA-256 完整性清单 |
| 真实页面文件迁移与重启验证 | Windows 兼容性验证进行中 |
| VHDX 扩容与恢复 | 场景化验证与恢复链路持续完善 |
| Authenticode 签名 | 发布签名流程待接入 |

## 许可证

本项目采用 [Apache License 2.0](LICENSE) 发布。完整条款见仓库根目录的 `LICENSE`。

---

<div align="center">
  <sub>MemoryExpand · Windows pagefile orchestration and memory observability</sub>
</div>
