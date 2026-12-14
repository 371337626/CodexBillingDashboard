# CodexBillingDashboard

Windows 桌面端 Codex Token 用量与费用估算看板。读取当前用户的本地会话日志，将 Standard / Fast 用量、费用趋势和计费分段展示在同一个界面中。

基于 **.NET 8 WinForms + WebView2**，界面使用本地 HTML / CSS / JavaScript，无需 Node.js 或前端构建工具。

> 费用来自日志用量与价格表的计算，用于个人统计和分析；它不是官方账单，也不表示 Codex 订阅额度或实际扣费金额。

## 功能概览

- **用量统计**：总 Token、输入、输出、缓存读取、推理 Token、缓存命中率和用量事件数。
- **模式拆分**：分别展示 Standard / Fast 的用量、费用和占比。
- **周期趋势**：按日、周、月查看柱状图，选择周期后联动每日明细。
- **分段详情**：点击每日记录，查看模式、时间范围、模型、用量与费用。
- **价格历史**：查看统计范围内生效的价格，支持在线核对和本地保存。
- **数据导出**：界面导出当前范围的 CSV；命令行导出全量 CSV 或 JSON 快照。
- **读取诊断**：展示成功读取和失败的日志文件数量，JSON 快照包含警告信息。

## 环境要求

| 场景 | 要求 |
| --- | --- |
| 运行发布程序 | Windows x64、.NET 8 Desktop Runtime、Microsoft Edge WebView2 Runtime |
| 从源码构建 | Windows、支持 `net8.0-windows` 的 .NET SDK；首次构建需要还原 NuGet 依赖 |
| 读取用量 | 当前 Windows 用户目录下已有 Codex 会话日志 |

日志目录固定为：

```text
%USERPROFILE%\.codex\sessions
```

程序递归读取其中的 `*.jsonl` 文件，目前没有自定义日志路径的界面或命令行参数。

## 从源码启动

在 PowerShell 中执行：

```powershell
git clone https://github.com/371337626/CodexBillingDashboard.git
Set-Location .\CodexBillingDashboard

dotnet restore
dotnet build -c Release
dotnet run --project .\CodexBillingDashboard.csproj -c Release --no-build
```

程序启动后先读取本地日志，再在线核对价格。核对失败时继续使用内置或本地保存的价格历史。

## 打包与分发

在项目根目录双击 `release_package.bat`，或在 PowerShell 中执行：

```powershell
.\release_package.bat
```

脚本执行 `Release / win-x64` 发布，结束后显示结果并暂停。等价的手动发布命令为：

```powershell
dotnet publish .\CodexBillingDashboard.csproj -c Release -r win-x64 --self-contained false -p:AppendRuntimeIdentifierToOutputPath=false -o .\bin\Release\net8.0-windows
```

发布目录及启动程序：

```text
bin\Release\net8.0-windows\
└── CodexBillingDashboard.exe
```

分发时复制完整发布目录，保留依赖 DLL 和 `web` 文件夹。发布参数为 `--self-contained false`，目标电脑需要另行安装 .NET 8 Desktop Runtime 和 WebView2 Runtime。

## 界面使用

1. 打开程序，等待本地日志读取完成。
2. 选择日、周或月视图，以及需要统计的范围。
3. 点击柱状图选择周期；点击每日记录打开计费分段详情。
4. 点击“价格详情”查看有效价格，也可手动在线核对。
5. 点击“刷新”重新读取日志，或点击“导出 CSV”导出当前统计范围。

| 视图 | 可选范围 | 明细展示 |
| --- | --- | --- |
| 日 | 近 7 / 30 / 90 天 | 范围内全部每日记录 |
| 周 | 近 4 / 12 / 26 周 | 所选周的每日记录，周一为一周起点 |
| 月 | 近 3 / 6 / 12 月 | 所选月的每日记录 |

统计范围截至本机当天，日志时间转换为本机时区。周、月范围包含当前尚未结束的周期。

## 命令行导出

在发布目录中执行以下命令，无需启动界面。两种导出都会读取全部会话日志，不受界面选择范围限制：

```powershell
Set-Location .\bin\Release\net8.0-windows

# JSON：每日汇总、计费分段、模型、价格与读取诊断
.\CodexBillingDashboard.exe --snapshot-json .\snapshot.json

# CSV：按计费分段逐行导出
.\CodexBillingDashboard.exe --export-csv .\billing.csv
```

自动化脚本需要等待导出结束时，可以使用 `Start-Process -Wait -PassThru` 并检查退出码：

```powershell
$exportProcess = Start-Process -FilePath .\CodexBillingDashboard.exe -ArgumentList @('--export-csv', '.\billing.csv') -Wait -PassThru
$exportProcess.ExitCode
```

成功返回 `0`，失败返回 `1`。输出文件路径由调用者指定，已有同名文件会被覆盖；导出目录需要事先存在。

CSV 使用 UTF-8 BOM 编码，字段包括日期、模式、开始/结束时间、会话、模型、Token、已知费用、费用完整性、未知模型和摘要。JSON 快照还包含本机日志路径。

## 统计与计费口径

### Token 与模式

- 使用 `event_msg / token_count` 中的 `info.total_token_usage` 累计值计算增量；累计值回退时按新的当前值计数。
- 界面“请求数”统计的是有正向总 Token 增量的用量事件数量，不等同于服务端请求账单。
- 每个会话文件初始按 Standard。遇到 `thread_settings_applied` 的 `thread_settings.service_tier=priority` 或 `fast` 时切换 Fast；其他值按 Standard。
- 当前代码将本机时间 **2026-07-30 08:16:08** 设为 Fast 计费分界点；此前用量统一按 Standard。这是项目内置规则，不代表服务平台通用政策。
- 带 `forked_from_id` 的会话在首个 `turn_context` 前只更新累计基线，不将该部分计入用量。
- 顶部模式来自主会话日志中时间最新的模式设置事件；子代理日志的模式事件不用于更新顶部状态，其用量仍参与统计。

### 费用计算

单价单位为美元 / 1,000,000 Token，每个计费分段按其日期匹配价格历史：

```text
费用 = [max(Input - Cached, 0) × Input 单价
      + Cached × Cached 单价
      + Cache write × Cache write 单价
      + Output × Output 单价] ÷ 1,000,000
```

- Reasoning Token 单独展示，不在 Output 费用之外重复加价。
- 当前内置价格映射包含 `gpt-5.6-sol`、`gpt-5.6-terra`、`gpt-5.6-luna` 和 `gpt-5.5`，按模型名称匹配。
- 在线核对目前只解析前三个模型的 Standard / Fast 表；`gpt-5.5` 继续使用本地历史。具体单价以应用“价格详情”和 [PricingCatalog.cs](PricingCatalog.cs) 为准。
- 在线发现价格变化时，以本机核对当天建立新价格记录，不反推真实的历史调价日期。
- 未知模型或缺失的 Cache write 单价会使费用标记为不完整：有已知金额时显示 `$金额+`，没有已知金额时显示 `--`。未知部分不会当作零费用处理。

## 本地数据与网络

| 数据 | 位置或行为 |
| --- | --- |
| 会话日志 | `%USERPROFILE%\.codex\sessions\**\*.jsonl`，只读访问 |
| 价格历史 | `%LOCALAPPDATA%\CodexBillingDashboard\pricing-history.json`，本地读取和保存 |
| 界面资源 | 程序目录下的 `web` 文件夹，由 WebView2 加载 |
| JSON / CSV | 写入用户选择或命令行指定的路径 |
| 价格核对 | 启动、打开价格详情或手动核对时，GET 请求 `https://developers.openai.com/api/docs/pricing.md` |

应用的价格核对请求不包含会话日志。程序独立运行，不依赖或修改原 `Watch-CodexTokenUsage.ps1`。

`.gitignore` 已排除编译产物、WebView2 浏览数据、本地 IDE 设置、日志、常用导出文件、环境文件和签名凭据；根目录打包脚本保留在版本管理中。

## 项目结构

```text
CodexBillingDashboard/
├── Program.cs                    # 程序入口、命令行导出
├── MainForm.cs                   # WinForms / WebView2 宿主与消息处理
├── CodexLogReader.cs             # 日志解析、用量增量与模式分段
├── PricingCatalog.cs             # 价格表、历史存储与在线核对
├── BillingModels.cs              # 用量、费用和快照模型
├── SnapshotPresenter.cs          # 向界面及 JSON 导出提供数据
├── CsvExporter.cs                # CSV 分段导出
├── web/                          # 本地 HTML / CSS / JavaScript
├── CodexBillingDashboard.csproj  # .NET 项目与 WebView2 依赖
├── NuGet.config                  # NuGet 包源
├── app.manifest                  # Windows 应用清单
├── release_package.bat           # Windows x64 发布入口
└── .gitignore                    # 版本管理排除规则
```

## 使用限制与排查入口

- **日志目录不存在或没有数据**：确认当前 Windows 用户下存在上述 `sessions` 目录及 JSONL 文件；本程序不会登录账号下载历史用量。
- **费用显示 `+` 或 `--`**：查看未计价模型提示和价格详情，核对模型名称、模式与生效日期。
- **在线核对失败**：继续使用本地价格历史；当前解析依赖价格页面的固定章节与表格格式，页面结构改变时需要调整解析代码。
- **统计不完整**：查看界面的日志读取失败数，以及 JSON 快照中的 `diagnostics.warnings`；当前最多保留 20 条文件级警告。
- **发布程序无法启动**：核对运行环境、依赖 DLL 和 `web` 目录是否齐全。

提交 Issue 时可提供程序版本或 commit、复现步骤、读取失败数量，以及脱敏后的相关诊断信息。
