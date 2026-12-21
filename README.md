# FM27 Youth Tracker

面向 Football Manager 27 的非官方青训追踪插件。读取当前单机存档的青训梯队数据，在游戏内查看球员排名，并将快照导出为 CSV。

## 功能

- 查看青训球员的姓名、年龄、位置、CA 和 PA 相关数据。
- 根据可见属性和位置权重估算 CA，在真实 CA 不可读时用于排名。
- 通过屏幕顶部的「青训」悬浮球或 `F8` 打开排行榜，按 CA 或 PA 排序。
- 点击排行榜中的球员姓名，可打开游戏内对应的球员页面。
- 按月或按赛季自动保存快照，也可按 `F9` 或在面板中手动保存。
- 导出球员名单、最新快照和排名，供 Excel 或 Google Sheets 使用。

> **快照只保留最新一期。** 每次保存都会覆盖 `snapshots.csv` 和 `ranking.csv`。如需比较多个时间点，请在下次保存前备份这些文件。`players.csv` 保留球员的首次和末次出现信息及最近一次数据。

## 安装与使用

1. 在 Windows x64 的 FM27 安装目录准备适用于 IL2CPP 的 BepInEx 6。首次启动游戏后，确认 `BepInEx/interop/` 已生成。
2. 按下方步骤构建插件，将 `Fm27YouthTracker.Plugin.dll` 和 `Fm27YouthTracker.Core.dll` 复制到 `<FM27安装目录>/BepInEx/plugins/Fm27YouthTracker/`。调试时也可复制 `Fm27YouthTracker.Plugin.pdb`。
3. 启动游戏并载入单机存档。进入游戏世界、加载画面关闭且游戏日期可读取后，状态持续约 1.25 秒，顶部「青训」悬浮球才会出现。点击悬浮球或按 `F8` 打开面板。返回菜单或再次加载时悬浮球会隐藏。
4. 点击「刷新」重新读取显示数据。点击「保存快照」或按 `F9` 导出。自动保存默认按月启用。
5. 点击青绿色球员姓名即可跳转。跳转失败时，面板会显示原因，详细信息见 `plugin.log`。窄屏下可将鼠标移到姓名上查看位置。

项目文档记录的验证环境为 Windows x64、FM27 27.2.1 和 BepInEx 6 be.788。其他游戏版本的兼容性尚未验证。

## 输出文件

默认输出目录为「文档」下的 `Sports Interactive/Football Manager 27/fm27-youth-tracker/`，可通过 `General.OutputDir` 修改。

| 文件 | 内容 |
| --- | --- |
| `snapshots.csv` | 最新一期快照，含日期、球员信息、CA、PA 和预测 CA |
| `players.csv` | 球员名单及首次、末次出现日期，含 `active` / `departed` 状态 |
| `ranking.csv` | 最新一期 CA、PA 排名及预测 CA |
| `plugin.log` | 插件运行日志 |

`departed` 表示球员未出现在本次读取的青训名单中，可能是转出、升队或超龄等原因。

## 数据说明

- `ca` 为可读取的真实 CA。已验证的存档中该值不可用时写入 `0`，面板使用 `ca_predicted` 显示 **CA(预测)**。
- `ca_predicted` 根据可见属性和位置权重计算，范围为 1–200。有效属性少于 8 项、权重覆盖率低于 70% 或位置不受支持时写入 `0`，面板显示 `—`。
- `pa` 优先使用可读取的真实 PA，无法读取时回退到教练组感知潜力。面板会将回退值标为 **PA(感知)**。没有评估时可能为 `0`。
- 排名优先使用真实 CA，缺失时使用预测 CA。无法获得有效值的排名记为 `0`，在面板中显示为 `—`。

预测 CA 和感知潜力仅供参考，不能视为游戏隐藏的真实 CA / PA。

## 配置

首次加载后，配置文件位于 `BepInEx/config/com.fm27plugins.youthtracker.cfg`。

| 配置项 | 默认值 | 说明 |
| --- | --- | --- |
| `General.Enabled` | `true` | 启用插件 |
| `General.OutputDir` | 空 | 自定义输出目录，留空使用默认路径 |
| `Snapshot.AutoEnabled` | `true` | 启用自动快照 |
| `Snapshot.Frequency` | `monthly` | `monthly` 按月，`season` 按赛季 |
| `Snapshot.ManualKey` | `F9` | 手动保存快捷键 |
| `Youth.MaxAge` | `21` | 年龄上限，设为 `0` 或负数时不按年龄过滤 |
| `Youth.IncludeLoanedOut` | `false` | 当前尚未生效 |
| `Guard.MinPlayers` | `1` | 保存快照所需的最低球员数 |
| `Ui.Enabled` | `true` | 显示游戏内悬浮球和面板 |
| `Ui.Hotkey` | `F8` | 面板开关快捷键 |
| `Diagnostics.Probe` | `false` | 输出开发诊断文件 |

数据未就绪或未达到最低球员数时，插件会跳过保存。若面板没有数据，请先载入存档，再点击「刷新」，并查看 `plugin.log`。

## 构建与测试

需要 .NET SDK 8、可运行 .NET 6 测试的运行时，以及由 BepInEx 生成的 `interop` 目录。项目默认的 BepInEx 路径写在插件的 `.csproj` 中，可以在构建时覆盖。

在仓库根目录运行 PowerShell 命令，先将 `$gameDir` 改为本机游戏目录。

```powershell
$gameDir = 'D:\Steam\steamapps\common\Football Manager 27'
$bepInExDir = Join-Path $gameDir 'BepInEx'
dotnet test .\tests\Fm27YouthTracker.Core.Tests\Fm27YouthTracker.Core.Tests.csproj
dotnet build .\src\Fm27YouthTracker.Plugin\Fm27YouthTracker.Plugin.csproj -c Release "-p:BepInExDir=$bepInExDir"
```

构建产物位于 `src/Fm27YouthTracker.Plugin/bin/Release/net6.0/`。也可在默认 BepInEx 路径已配置的情况下运行 `./tools/build.ps1`，将插件文件整理到 `out/Fm27YouthTracker/`。

## 项目结构

| 路径 | 内容 |
| --- | --- |
| `src/Fm27YouthTracker.Core/` | CA 预测、排名、快照和 CSV 处理 |
| `src/Fm27YouthTracker.Plugin/` | BepInEx 插件、游戏数据读取和面板 |
| `tests/Fm27YouthTracker.Core.Tests/` | 核心逻辑单元测试 |
| `tools/` | 构建辅助脚本 |
| `docs/` | 调研、设计和开发文档 |

## 文档

- [环境勘查](docs/01-环境勘查.md)
- [方案调研](docs/02-方案调研.md)
- [插件设计](docs/03-插件设计.md)
- [数据接口勘查](docs/04-数据接口勘查.md)
- [使用与开发说明](docs/05-使用与开发说明.md)

## 使用范围

插件运行时只读游戏数据，不修改球员或存档。请仅在单机存档中使用，避免在联机、排行榜或其他竞技场景启用。

本项目与 Sports Interactive、SEGA 及《Football Manager》系列无关联，未获其认可或授权。
