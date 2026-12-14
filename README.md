# CodexBillingDashboard

独立的 Windows Codex Token 计费看板。原 `Watch-CodexTokenUsage.ps1` 不参与运行，也不会被修改。

## 技术结构

- .NET 8 WinForms：Windows EXE 宿主、日志读取、计费和导出。
- WebView2：加载本地 HTML/CSS/JavaScript 界面。
- 数据源：`%USERPROFILE%\.codex\sessions\**\*.jsonl`。
- 网络：日志只在本地读取且不会上传；启动和价格详情会访问 OpenAI 官方价格页核对单价，失败时继续使用本地价格历史。

## 界面交互

- 日视图展示统计范围内全部每日记录，点击柱状图会定位并高亮对应日期。
- 周/月视图按所选周期展示每日记录，点击每日行进入计费分段详情。
- 顶部导出 CSV 仅导出当前统计范围；命令行导出仍保持全量记录。
- 价格详情先显示本地历史，再在线核对官方价格；价格变化后自动重算费用。

## 计费规则

- 2026-07-30 08:16:08 之前全部按 Standard。
- 每个会话初始为 Standard。
- 此后遇到 `thread_settings_applied.service_tier=priority/fast` 才切换 Fast。
- 遇到 `default` 或空 tier 切回 Standard。
- `forked_from_id` 会话在首个 `turn_context` 前的累计 Token 视为继承基线，不计入当日用量。
- 未知模型不猜测价格，费用显示为已知金额下限并标记 `+`。

## 构建

```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false -p:AppendRuntimeIdentifierToOutputPath=false -o .\bin\Release\net8.0-windows
```

发布目录：

```text
bin\Release\net8.0-windows
```

## 只读诊断

不启动界面，直接把当前快照写入 JSON：

```powershell
.\CodexBillingDashboard.exe --snapshot-json .\snapshot.json
```

该命令只读取 Codex 会话日志，不修改日志或原 PowerShell 脚本。

也可以不打开保存对话框，直接导出 CSV：

```powershell
.\CodexBillingDashboard.exe --export-csv .\billing.csv
```
