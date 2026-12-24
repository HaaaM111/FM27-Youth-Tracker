# FM27 Youth Tracker

面向 Football Manager 27 的非官方青训追踪插件。读取单机存档的青训数据，在游戏内查看排名、成长和球员对比，并将快照导出为 CSV。

## 功能

- 查看青训球员的姓名、年龄、位置、CA 和 PA，按 CA 或 PA 排名。
- 根据可见属性和位置权重估算 CA，在真实 CA 不可读时用于排名。
- 通过顶部「青训」胶囊入口或 `F8` 打开面板；胶囊左侧状态点指示数据就绪状态，中间显示当前青训人数，右侧显示开关快捷键，支持拖动换位，点击球员姓名进入游戏内对应页面。
- 按月或按赛季自动保存快照，也可按 `F9` 或在面板中手动保存。
- 在「成长榜」查看本月或本赛季 CA 变化。点击「走势」查看最近 3、6、12 个月的 CA、PA 和共同可见属性变化。
- 点击「收藏」加入本地关注名单。名单外球员仍可查看已保存的历史。
- 在排名、成长榜和收藏页搜索姓名、ID 或位置。展开「筛选」可按位置组、年龄、CA 和 PA 筛选。
- 选择两名当前青训球员进行对比，查看年龄、位置、CA、PA、近 6 个月成长和可见属性。双方均有记录时，较高的属性值以紫色标示，并展示当前能力对应的星级区间（相对球队/联赛参考，可读取时显示）。
- 自动按存档文件标识分配本地档案，隔离快照、名单、成长历史和收藏。检测到日期回退时创建分支，保留原档案。

## 安装与使用

1. 在 Windows x64 的 FM27 安装目录准备适用于 IL2CPP 的 BepInEx 6。首次启动游戏后，确认 `BepInEx/interop/` 已生成。
2. 将安装包内的 `Fm27YouthTracker` 文件夹复制到 `<FM27安装目录>/BepInEx/plugins/`。也可按下方步骤自行构建，将 `Fm27YouthTracker.Plugin.dll` 和 `Fm27YouthTracker.Core.dll` 放入该文件夹。
3. 启动游戏并载入单机存档。进入游戏世界、加载画面关闭且游戏日期可读取后，屏幕顶部居中的「青训」胶囊入口才会出现。返回菜单或再次加载时胶囊会隐藏。
4. 点击胶囊入口（或拖动到顺手的位置后点击）或按 `F8` 打开面板。点击「刷新」重新读取显示数据，点击「保存快照」或按 `F9` 导出。
5. 点击球员姓名进入球员页面（悬停时高亮为浅紫色）。面板采用贴近 FM27 本体的深石板底色、紫色主强调色、细边框与 4px 圆角外观。跳转失败时，面板会显示原因，详细信息见 `plugin.log`。
6. 点击「成长榜」切换本月或本赛季，点击球员旁的「走势」查看历史。查看变化需要至少两期记录。
7. 在搜索框输入关键词，按回车、Esc 或点击框外结束输入。筛选按钮可反复点击切换条件，点击「重置」清除筛选。
8. 点击两名球员旁的「对比」，再打开顶部「对比 2/2」。可返回列表调整选择，或在对比页清空。近 6 个月成长以该范围内最早的已保存记录为基线。

验证环境为 Windows x64、FM27 27.2.1 和 BepInEx 6 be.788。已在实际游戏中验证：三个存档事件挂接、自动档案识别与文件哈希绑定、胶囊入口与面板开关、PA/CA 榜、总览、手动保存快照写入生涯目录、双人对比、走势单期提示、搜索与筛选、点击球员跳转球员页，以及点击/按键屏蔽。多期成长榜与折线图连线、另存为档案关联与日期回退分支、旧数据导入、多周期比较与位置解析等纯逻辑已由 `tests/` 单元测试覆盖；多期曲线实际显示效果、外租名单读取和星级区间仍需在游戏内复核，其他游戏版本的兼容性未确认。

## 输出文件

默认输出目录为「文档」下的 `Sports Interactive/Football Manager 27/fm27-youth-tracker/`，可通过 `General.OutputDir` 修改。

| 文件 | 内容 |
| --- | --- |
| `plugin.log` | 插件运行日志 |
| `careers/index.json` | 存档文件标识的哈希与本地档案关联、最近观察日期 |
| `careers/<档案ID>/snapshots.csv` | 该档案的最新快照，含日期、球员信息、CA、PA 和预测 CA |
| `careers/<档案ID>/players.csv` | 球员名单及首次、末次出现日期，含 `active` / `departed` 状态 |
| `careers/<档案ID>/ranking.csv` | 该档案最新一期 CA、PA 排名及预测 CA |
| `careers/<档案ID>/development/profile-default/history/YYYY-MM-DD.csv` | 每个游戏日期的球员数据、数据来源和当时可读的属性 |
| `careers/<档案ID>/development/profile-default/favorites.csv` | 该档案的本地收藏名单 |

`snapshots.csv` 和 `ranking.csv` 只保留最新一期。成长历史同一天重复保存会更新该日记录。 `departed` 表示球员未出现在本次读取的青训名单中，可能是转出、升队或超龄等原因。

### 档案识别与旧数据

默认启用自动档案。插件尝试从游戏的载入、创建和保存事件获取文件标识。另存为成功关联后，新旧文件可共用本地档案。检测到日期回退时会复制截至该日期的历史和收藏，建立独立分支。面板显示档案 ID 的前 8 位，完整 ID 可在 `plugin.log` 中查找。

自动识别依赖游戏版本和事件提供的文件信息。缺少标识时会使用独立的临时档案。仅有文件名、同名覆盖、同日分支或未捕获的加载事件可能造成识别歧义。需要固定使用某份档案时，将 `Development.AutoProfiles` 设为 `false`，在 `Development.Profile` 填入完整的 32 位档案 ID，重启游戏。填 `default` 则使用输出目录下旧版的 `development/profile-default/`。

旧版数据保留在原处。若要复制旧版成长历史和收藏，先确认要关联的存档，设置 `Development.ImportLegacyProfile=default`，重启并载入该存档。插件会将不晚于当前游戏日期的历史和收藏导入首次启用的自动档案，保留目标已有记录。一个旧档案只能关联一个自动档案。查看日志确认导入后清空该配置并重启。旧版最新快照、名单和排名不会导入。

## 数据说明

- `ca` 为可读取的真实 CA。该值不可用时写入 `0`，面板使用预测 CA。
- `ca_predicted` 根据可见属性和位置权重计算，范围为 1–200。有效属性少于 8 项、权重覆盖率低于 70% 或位置不受支持时写入 `0`，面板显示 `—`。
- `pa` 优先使用可读取的真实 PA，无法读取时回退到教练组感知潜力。没有评估时可能为 `0`。面板中 `~` 表示预测 CA 或感知 PA。
- 排名优先使用真实 CA，缺失时使用预测 CA。无法获得有效值的排名记为 `0`，在面板中显示为 `—`。
- 成长榜以当前数据与本月或本赛季开始前最近一期比较。若没有更早记录，则使用该期间最早的已保存记录。赛季按 7 月 1 日划分。缺少基线的球员不会进入成长榜。
- 成长榜只比较同源 CA 或同源预测 CA。走势中不同来源的数据点不会连线。属性变化比较所选范围首末两期共同可见的属性，记录范围随球员位置而定。
- CA 筛选优先使用真实 CA，缺失时使用预测 CA。PA 筛选也包含感知 PA。预测 CA 和感知潜力仅供参考。

## 配置

首次加载后，配置文件位于 `BepInEx/config/com.fm27plugins.youthtracker.cfg`。

| 配置项 | 默认值 | 说明 |
| --- | --- | --- |
| `General.Enabled` | `true` | 启用插件 |
| `General.OutputDir` | 空 | 自定义输出目录，留空使用默认路径 |
| `Snapshot.AutoEnabled` | `true` | 启用自动快照 |
| `Snapshot.Frequency` | `monthly` | `monthly` 按月，`season` 按赛季 |
| `Snapshot.ManualKey` | `F9` | 手动保存快捷键 |
| `Youth.MaxAge` | `21` | 年龄上限，设为 0 或负数时不按年龄过滤 |
| `Youth.IncludeLoanedOut` | `false` | 设为 `true` 时额外读取青训梯队 `PlayersOutOnLoan` 外租名单并合并去重（仍受 `MaxAge` 限制）；若青训外租列表为空则回退读取一线队外租列表并按年龄过滤 |
| `Guard.MinPlayers` | `5` | 保存快照所需的最低球员数（不足时视为数据未就绪，跳过写入） |
| `Ui.Enabled` | `true` | 显示游戏内入口胶囊和面板 |
| `Ui.Hotkey` | `F8` | 面板开关快捷键 |
| `Ui.Scale` | `0` | 面板与胶囊缩放系数；`0` 按屏幕高度自适应（1080p 为基准），可手动指定如 `1.5` |
| `Ui.CaPreferPredicted` | `true` | 排名、CA 筛选、总览与成长统一使用预测 CA（PA 仍显示感知潜力） |
| `Ui.ShowEstimateMarker` | `true` | 在预测 CA / 感知 PA 前显示 `~` 标记；设为 `false` 隐藏 |
| `Development.AutoProfiles` | `true` | 根据存档文件标识自动隔离档案 |
| `Development.Profile` | `default` | 关闭自动档案时使用的档案名或完整自动档案 ID |
| `Development.ImportLegacyProfile` | 空 | 将指定旧档案的历史和收藏导入首次启用的自动档案 |
| `Diagnostics.Probe` | `false` | 输出开发诊断文件（默认构建不含 Probe 实现，需使用 `-p:EnableProbe=true` 编译才生效） |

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

默认 Release/普通构建通过条件编译将 1141 行 `Probe.cs` 替换为空操作桩（`#if FM27_PROBE`），减小插件体积并杜绝误开诊断；仅在显式传入 `-p:EnableProbe=true` 时编译完整 Probe 实现。

构建产物位于 `src/Fm27YouthTracker.Plugin/bin/Release/net6.0/`。也可在默认 BepInEx 路径已配置的情况下运行 `./tools/build.ps1`：它会先清空并重建 `out/Fm27YouthTracker/`，避免混入旧 DLL。加 `-DeployToGame` 参数会在构建后直接复制到游戏 `BepInEx/plugins/Fm27YouthTracker/` 并逐个校验 MD5（游戏运行中文件可能被锁定，部署前请先关闭游戏）。

## 项目结构

| 路径 | 内容 |
| --- | --- |
| `src/Fm27YouthTracker.Core/` | CA 预测、排名、档案、成长历史、搜索和 CSV 处理 |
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