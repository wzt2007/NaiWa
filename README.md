# 奶蛙 NaiWa（Windows）

奶蛙是一个 Windows 桌面 AI 伙伴项目，包含聊天、多会话、本地记忆、联网读取、MCP、PowerShell、桌面形象与文件交互等能力。当前源码对应 `capability-tools-181`。

**作者：阿司匹林（GitHub：[@wzt2007](https://github.com/wzt2007)）**

## 仓库内容

- `Source/`：应用源码、资源、构建与版本验收脚本、隔离回归检查。
- `Tests/`：独立测试源码与运行脚本。
- `奶蛙-Windows-完整使用手册.md`：完整使用指南。
- `package.py`：从本地构建产物生成 Windows 发布包。

仓库只保存源码与文档。已排除已编译程序、约 500 MB 的发布压缩包、个人配置和记忆、运行日志、测试截图及历史备份。

## 构建

需要 Windows、PowerShell 5.1 和 .NET Framework 4.8 编译器（`csc.exe`）。在仓库根目录运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Source\build.ps1
```

构建脚本会检查完整手册版本与 `AgentTools.Build` 是否一致。当前 Windows 版本还需要本地模型引擎包：在仓库根目录放置可信的 `local-engine.zip`，或放置包含 `local.engine` 资源的既有 `NaiwaPet.exe`。模型引擎和编译成品不存入 Git 仓库。

## 运行检查

各检查脚本在隔离数据目录运行；不会读取奶蛙的个人配置或记忆，也不需要调用付费模型 API。例如：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Source\Checks\run-settings-ui.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Source\Checks\run-connections.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Source\Checks\run-provider.ps1
```

发布包库存检查：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Source\ValidateRelease.ps1 -Root .
```

更多功能说明、数据位置与安全边界见[完整使用手册](奶蛙-Windows-完整使用手册.md)。
