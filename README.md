# 工坊清道夫 · Workshop Sweeper

工坊清道夫（Workshop Sweeper）是一款 Windows 桌面工具，用于清理 Steam 创意工坊残留：比对本地订阅缓存与工坊清单，找出已退订却仍留在工坊目录里的 Mod 文件夹，统计占用后可在资源管理器中打开目标目录，或勾选后一键移入回收站——回收站自检、可还原、不改订阅与注册表。完全离线、零第三方依赖、自带 .NET 运行时，GPL-3.0 开源。

![工坊清道夫主界面](docs/screenshot-main.png)

> 主界面截图使用真实 Steam 数据（演示环境）：检测到 6 个未订阅残留，共 2.24 GB，涉及 Wallpaper Engine 与 Stellaris 两款游戏。

## 功能亮点

- **自动发现**：从注册表与 `libraryfolders.vdf` 读取所有 Steam 库，合并多账号订阅缓存、多库工坊清单，无需配置。
- **保守判定，宁可不报**：同时比对「本机订阅缓存」和「工坊清单」，只有两边都查不到的文件夹才会进入清理列表；损坏或读不到的记录会跳过对应游戏并给出提示，不会贸然列为残留。
- **清晰的 GUI**：游戏筛选、即时搜索、统计卡片、全选/半选状态、批量选择、大小排序、本地名称识别（`descriptor.mod`、`project.json`）。
- **快捷打开目标文件夹**：每行都有「打开」按钮；也可以直接双击整行。使用资源管理器打开该 Mod 自己的目录，而不是只打开工坊根目录。
- **一键移入回收站**：扫描完成后默认全选；点击底部「移入回收站 (N)」→ 确认即可。也支持单行右侧垃圾桶按钮只清理一个项目。
- **回收站可用性自检**：真正移动之前，先在目标所在磁盘放入一个极小的自检目录并尝试回收，确认它确实出现在 Windows 回收站后才继续；随后立即清理掉自检条目。若回收站被禁用、磁盘不可回收或运行在受限沙箱中，会**拒绝清理并保留所有 Mod**，避免把「移入回收站」变成永久删除。
- **只移动文件，不改订阅**：不会修改 `appworkshop_*.acf`、不会取消 Steam 订阅、不会写注册表；被移走的项目可以在 Windows 回收站中还原。
- **完全离线**：不登录、不联网、不上传任何数据。

## 快速开始

1. 运行 [`Start.cmd`](Start.cmd)（发布目录 / 解压目录里；它会启动同目录的 `WorkshopSweeper\WorkshopSweeper.exe`），或直接双击 `WorkshopSweeper\WorkshopSweeper.exe`（Windows 10/11 x64；自带运行时，无需安装 .NET）。
2. 程序会自动扫描并列出残留项目。顶部统计和左侧游戏筛选会随之更新。
3. 确认列表；默认已全选。点击行首复选框可取消某项；点击某一行（非按钮区域）也可切换选中。
4. 点击底部红色 **移入回收站 (N)** 按钮，在确认弹窗中核对游戏、数量与占用空间，再点 **移入回收站 (N)**。
5. 完成后打开系统回收站即可还原。若部分项目失败，失败项会保留在列表里，并弹窗说明原因。

> **v1.0.2 修复（重要）**
>
> - 若程序放在带 Windows **Low integrity（低完整性）** 标签的目录（部分同步盘、沙箱工作区等），Explorer 启动时进程会继承低完整性，系统会拦截「打开文件夹」「写入回收站」等 Shell 操作，默认日志也写不进去。**请把 zip 解压到普通用户目录（如桌面、文档）再运行；不要从低完整性工作区 / 沙箱里直接运行。**
> - 打开文件夹使用 ShellExecute 打开目录（等同在资源管理器中双击该目录）；移入回收站使用与 Explorer 同源的 `Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(..., RecycleOption.SendToRecycleBin)`（底层 SHFileOperation），并保留回收站自检。
> - 如从其他位置运行，请确保整个 `WorkshopSweeper` 文件夹（exe + 5 个原生 DLL）在一起，不要只移动 exe。

> **历史启动问题（v1.0.0 / v1.0.1）**：v1.0.0 单文件 exe 会把 WPF 原生库自解压到 `%TEMP%\.net`；当 `%TEMP%` 或其 `.net` 子目录不可写时，启动器在进入程序前就退出（退出码 `-2147450720` / `0x80008020`）。v1.0.1 改为免解压文件夹发布，v1.0.2 修复了 Shell 功能。旧的单文件 exe / v1.0.1 压缩包已移除。

### 启动时没反应 / 闪退？

1. 确认使用的是发布目录（或解压后的目录）里的 `Start.cmd` 或其中的 `WorkshopSweeper\WorkshopSweeper.exe`，而不是低完整性工作区 / 沙箱里的旧副本。
2. 确认 `WorkshopSweeper` 文件夹内的 5 个 `.dll` 与 `WorkshopSweeper.exe` 在一起。
3. 打开程序目录下的 `WorkshopSweeper\data\logs\app.log`（见下方「数据与便携模式」；若使用 `--data-dir`，则在对应目录）：
   - 有 `Scan complete` → 程序已启动并扫描成功，窗口可能被其他窗口挡住或在任务栏；
   - 完全没有日志 → 用 `Start.cmd` 启动看是否有报错，或把启动后的窗口/提示发给开发者。

> 回收站自检若失败，会明确弹窗并保留全部目标，不会静默永久删除。此时请确认回收站未被禁用，并确认程序位于正常目录（非低完整性工作区 / 沙箱）后重试。

### 界面截图

| 移入回收站确认 | 检测说明 / 扫描信息 |
| --- | --- |
| ![确认弹窗](docs/screenshot-confirm.png) | ![检测说明](docs/screenshot-info.png) |

清理完成后（演示数据）：

![清理干净](docs/screenshot-clean.png)

### 快捷键 & 鼠标操作

| 操作 | 效果 |
| --- | --- |
| 单击行（非按钮/复选框区域） | 切换该行选中状态 |
| 双击行 | 在资源管理器中打开该 Mod 文件夹 |
| 行首复选框 / 表头复选框 | 勾选单个项目 / 全选或取消全选当前列表 |
| `F5` | 重新扫描（未打开弹窗时） |
| `Ctrl + F` | 聚焦搜索框 |
| `Ctrl + A` | 全选当前列表（焦点不在搜索框时） |
| `Esc` | 关闭弹窗；在搜索框内时清空搜索 |
| 搜索框右侧 `×` | 清空搜索 |
| 左侧游戏 | 按游戏筛选；底部统计仍显示本次扫描的总量，底部操作栏按当前可见列表计数 |

搜索匹配 Mod 名称、游戏名、Mod ID、App ID、完整路径，忽略大小写。

## 它是如何判断“未订阅”的？

程序只检查每个 Steam 库中的：

```text
<Steam 库>\steamapps\workshop\content\<AppID>\<ModID>\
```

只有纯数字命名的子文件夹会被视为 Mod 项目。一个文件夹被列为残留，必须同时不在这两类本地记录中：

1. **本机订阅缓存**
   ```text
   <Steam 安装目录>\userdata\<账号>\ugc\<AppID>_subscriptions.vdf
   ```
   读取其中每条 `publishedfileid`；多个本地账号的缓存取并集。

2. **本地工坊清单**
   ```text
   <Steam 库>\steamapps\workshop\appworkshop_<AppID>.acf
   ```
   读取 `WorkshopItemsInstalled` 与 `WorkshopItemDetails` 中的全部 ID；同一 App 在多个库中的清单取并集。

也就是说：**只要订阅缓存或工坊清单任一处还记着这个 Mod，它就不会进入清理列表。**

为什么这样做？

- 只看 `.acf` 会误伤「已订阅但尚未下载完成」的项目：本机实测中，个别目录在订阅缓存里是已订阅状态，但 `.acf` 还没来得及写入。把订阅缓存纳入后可避免误报。
- 只信订阅缓存，又可能在缓存未同步/缺失时漏判。因此清单作为保守的第二重保护。
- 反之，`.acf` 里偶尔会留有已取消订阅的旧条目；这类项目仍然会被保护（宁可少报，不误删）。如果确认是旧记录，可先让 Steam 重新整理清单，或手动处理，本工具不会主动改清单。

其他规则：

- **Steam 输入配置（App `241100`）** 是 Steam 控制器配置，不属于 Mod，自动忽略。
- 非数字命名的文件夹忽略。
- 某游戏的订阅缓存无法解析 → 跳过该游戏并显示扫描提示；某游戏的工坊清单无法解析 → 同样跳过。
- 某游戏只有内容目录、既没有任何订阅缓存也没有任何工坊清单 → 无法可靠判断，跳过并提示，不列入清理。
- 某游戏缺少订阅缓存、但存在工坊清单 → 回退使用清单判断；检测说明会如实显示回退数量。
- 仅显示“文件夹存在但未订阅”的残留；已订阅但还没下载、因而没有文件夹的项目不会出现。

### 本地名称与大小

- 名称只是辅助显示，不参与判断。优先读取根目录的 `descriptor.mod`（`name="..."`，常见于 Paradox 游戏），其次读取根目录的 `project.json` 的 `title`（常见于 Wallpaper Engine 等）；否则显示 `工坊项目 <ModID>`。
- 大小递归统计，不跟随符号链接/联接；无权限的文件会跳过。空文件夹显示 `0 B`。
- 游戏名来自 `appmanifest_<AppID>.acf` 的 `name`；若游戏已卸载、只留下工坊目录，会显示 `Steam 应用 <AppID>`。

## 回收站与安全机制

1. **确认弹窗**：列出涉及的游戏、各游戏项目数与合计大小、总数量与总大小；默认焦点在「取消」上，`Esc` 也可关闭。
2. **路径再校验**：移动前重新验证目标必须是
   `...\steamapps\workshop\content\<AppID>\<ModID>`，且正好位于扫描时记录的工坊内容目录下；拒绝符号链接或目录联接。
3. **回收站自检（预检）**：在目标所在磁盘的工坊内容目录创建随机命名的极小自检目录 → 用与正式清理相同的 shell 回收接口移动它 → 检查 `$Recycle.Bin\<用户SID>` 中是否出现新的 `$I` 元数据并包含自检目录路径 → 清理掉这条自检记录。任何一步不成立，都会停止该磁盘上的清理并保留所有目标。
4. **移动**：使用 `Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException)`（底层为 Explorer 使用的 SHFileOperation 回收路径），在独立 STA 线程上执行以保持界面响应；过程中显示「正在移入回收站… n / N」。实测该方式会把目录以真实的 `$I`/`$R` 结构放入系统回收站。
5. **失败处理**：
   - 已被手动删除的目标视为已处理；
   - 回收站不可用 / 文件被占用 / 权限不足等失败项会保留在列表中，并弹出「未能移入回收站」或「部分项目未能移入回收站」，列出原因；
   - 已经成功移动的项会立即从列表、统计和游戏筛选中移除；失败项仍可重试。
6. 若所有项目都已清空，会显示「工坊很干净」状态。之后可随时 `F5` 重新扫描确认。

**建议**：清理前关闭正在运行的游戏和 Steam，避免文件被占用或 Steam 把仍被订阅的内容重新校验/下载。刚在 Steam 中取消订阅时，请先重启或刷新 Steam 再扫描，让本机订阅缓存完成同步。

## 常见问题

**Q：移入回收站会取消订阅吗？**
不会。它只移动本地文件夹，不修改 Steam 订阅和工坊清单。这里的项目本来就没有出现在本机订阅记录里。

**Q：为什么弹窗说“回收站自检未通过”？**
Windows 在本机/本会话中无法真正写入回收站，例如回收站被禁用（“删除时不放入回收站”）、磁盘为不可回收设备、以受限沙箱/低完整性进程运行、回收站目录不可读等。此时**不会移动任何 Mod**，请从正常的桌面会话启动后重试。

**Q：刚取消订阅，为什么没有立刻出现？**
程序以本机订阅缓存与清单为准。请退出并重新打开 Steam，等待同步完成后再用 `F5` 重新扫描。

**Q：没有找到 Steam / Steam 目录不可用？**
点击空状态里的 **选择 Steam 文件夹**，或左下角 **更换目录**，选择包含 `steamapps` 的 Steam 安装目录或游戏库文件夹；之后会保存为自定义目录。打开 **检测规则** 可看到当前使用的目录、库数量和扫描统计，并可 **恢复自动检测**。自定义目录无效时，程序会明确提示而不会偷偷回退到别的 Steam 安装。

**Q：为什么有个游戏叫“Steam 应用 281990”？**
该库只剩工坊内容，缺少游戏的 `appmanifest_*.acf`，拿不到本地游戏名。Mod ID、路径、判定仍完全有效；可对照 App ID（281990 即 Stellaris）确认。

**Q：某个 Mod 名字是“工坊项目 123456”？**
本地目录里没有可识别的名称元数据，就用目录名兜底。可用「打开」直接查看文件夹内容，或按 ID 搜索。

**Q：可以只清理一个吗？**
可以。点击该行右侧的垃圾桶按钮即可只为这一项弹出确认；或取消其他勾选后使用底部按钮。

## 高级用法（可选）

程序支持两个命令行参数，方便测试或多套 Steam 目录：

```powershell
WorkshopSweeper.exe --steam-root "D:\SteamLibrary" --data-dir "D:\WorkshopSweeperData"
```

- `--steam-root <路径>`：临时指定 Steam 安装目录 / 游戏库文件夹；优先级高于设置中保存的自定义目录，且不会写入设置。指定路径无效时直接显示“Steam 目录不可用”，不会自动回退。
- `--data-dir <路径>`：指定设置与日志目录（默认见下）。

**数据与便携模式**

- 默认数据目录：程序目录下的 `data\`，例如 `<发布目录>\WorkshopSweeper\data\`。
  - `settings.json`：仅保存可选的自定义 Steam 目录；
  - `logs\app.log`：扫描摘要、回收操作与错误日志（UTF-8）。
- 若程序目录不可写（如放在 `Program Files`），会回退到 `%LOCALAPPDATA%\WorkshopSweeper`；再不可写则回退到 `%TEMP%\WorkshopSweeper`。
- 若可执行文件旁边已经存在 `settings.json`，程序会把该 exe 目录作为数据目录（便携模式，日志在 exe 同目录的 `logs\app.log`）。把 `settings.json` 与 exe 放在一起即可随 U 盘携带。
- 也可以完全忽略这些文件：程序所有功能都不依赖设置或日志。

## 构建与测试

需要 [.NET 9 SDK](https://dotnet.microsoft.com/)（Windows x64）。仓库根目录运行：

```powershell
./build.ps1                    # 运行核心测试 + 发布免解压文件夹 + 生成 zip
./build.ps1 -SkipTests         # 只发布
# 若 PowerShell 禁止运行脚本：
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
# 或直接运行 build.cmd
```

发布目标为 `net7.0-windows`，把 .NET 7 运行时一起打进 `dist\WorkshopSweeper\`，所以最终用户不需要安装任何运行时；`.NET 9 SDK` 仅用于编译。首次在联网环境构建时，SDK 会按需从 NuGet 还原 net7 的 targeting/runtime pack。项目使用单节点构建（`-m:1`）避免 WPF + WinForms 混合引用时偶发的还原图问题；`build.ps1` 已包含该参数。

**为什么不是单文件 exe？** `PublishSingleFile=true` 默认会把 WPF 原生库自解压到 `%TEMP%\.net\<应用>\<哈希>`。当 `%TEMP%` 或 `.net` 子目录不可写时，程序会在进入任何托管代码前退出，没有任何界面与日志。因此从 v1.0.1 起改用 `IncludeNativeLibrariesForSelfExtract=false` 的文件夹发布：`dist\WorkshopSweeper\` 仅 6 个文件，不需要临时目录。

> **构建目录完整性提示**：若构建输出目录带 **Low integrity** 标签（部分工作区 / 沙箱环境），直接运行 `dist\WorkshopSweeper` 仍会被系统拦截 Shell 功能；构建完成后把 `dist\WorkshopSweeper` 复制到普通用户目录再运行。普通开发机上没有这个限制。

或手动：

```powershell
# 核心测试（无需管理员权限，测试完成自动清理夹具）
$env:WORKSHOP_SWEEPER_TEST_DIR = "$PWD\.test-temp"
dotnet run --project tests\WorkshopSweeper.Tests\WorkshopSweeper.Tests.csproj -c Release

# 查看本机真实 Steam 的扫描结果（只读）
dotnet run --project tests\WorkshopSweeper.Tests\WorkshopSweeper.Tests.csproj -c Release -- --real

# 发布免解压、自包含文件夹（输出到 dist\WorkshopSweeper）
dotnet publish src\WorkshopSweeper.App\WorkshopSweeper.App.csproj -c Release -r win-x64 --self-contained true `
  /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=false /p:EnableCompressionInSingleFile=true `
  /p:DebugType=None /p:DebugSymbols=false -o dist\WorkshopSweeper --ignore-failed-sources -m:1 /nodeReuse:false
```

**测试覆盖**

- `tests/WorkshopSweeper.Tests`：纯核心测试。覆盖 VDF 解析（转义、注释、嵌套、异常输入）、容量格式化、Steam 路径归一化、无效自定义目录不回退、内容路径安全校验，以及一个综合夹具：多库、多账号、订阅缓存、清单回退、空订阅缓存、清单/缓存损坏、无元数据、系统 App 忽略、本地标题读取、空文件夹与递归大小统计。运行后会断言命中/保护的项目集合与所有计数。
- `tests/WorkshopSweeper.IntegrationProbe`：**手动集成探针**，必须在正常的桌面会话（能真正使用回收站）中运行。它会在系统临时目录下创建测试专用目录；对临时盘所在驱动器（存在第二块就绪固定盘时再加测一块）做真实回收站落地检查（检查 `$I`/`$R` 元数据），再测试资源管理器打开文件夹，并清理自己产生的测试文件和回收站条目。自动化沙箱无法成功写入回收站时该探针会按预期失败；它不属于默认测试。

**验证说明**：已在真实 Steam 数据上验证扫描结果（与人工比对订阅缓存/清单一致；损坏保护、缓存回退、多账号等均有夹具测试）。v1.0.2 在 Medium 完整性的正常进程中做了端到端验证：从发布目录启动 → 扫描 → 点击「打开」成功在现有 Explorer 中打开目标文件夹；用测试夹具项目执行批量移入回收站 → 界面提示成功并变为「工坊很干净」，受订阅保护的条目保留，系统盘 `$Recycle.Bin\<SID>` 中出现对应 `$I` 元数据（测试后已清理）。**请只使用发布目录或解压 zip 后的副本**；低完整性工作区 / 沙箱中的副本仍会出现 Shell 操作被拦截，不代表当前发布版的行为。

## 项目结构

```text
WorkshopSweeper/
├─ src/
│  ├─ WorkshopSweeper.Core/          扫描核心（无 UI 依赖）
│  │  ├─ Models/                     SteamEnvironment, OrphanMod, ScanResult
│  │  └─ Services/                   VdfParser, SteamDiscovery, SteamScanner,
│  │                                  LocalMetadataReader, ContentPathValidator, SizeFormatter
│  ├─ WorkshopSweeper.FolderPicker/  基于 WinForms FolderBrowserDialog 的目录选择（隔离以避开命名空间冲突）
│  └─ WorkshopSweeper.App/           WPF 界面与 Shell 集成
│     ├─ Themes/                     Palette.xaml, Controls.xaml
│     ├─ ViewModels/                 MainViewModel, ModItemViewModel...
│     ├─ Services/                   RecycleBinService, ShellService, SettingsStore, AppOptions
│     ├─ Assets/                     app.ico, logo.png
│     ├─ MainWindow.xaml(.cs)        界面与交互
│     └─ App.xaml(.cs)
├─ tests/
│  ├─ WorkshopSweeper.Tests/         核心测试（控制台，自动断言）
│  └─ WorkshopSweeper.IntegrationProbe/  手动集成探针
├─ tools/make_ui_fixture.py          生成用于手动 UI 测试的小型假 Steam 环境
├─ dist/                            构建输出（build.ps1 生成，不入库）
├─ docs/                            截图与图标
├─ build.ps1
└─ README.md
```

**发布目录（解压 zip 或自建发布目录）**

```text
WorkshopSweeper/                ← 发布目录
├─ Start.cmd                    推荐启动入口
├─ WorkshopSweeper/             运行文件：WorkshopSweeper.exe + 5 个原生 DLL
├─ README.md
├─ docs/                        截图
└─ WorkshopSweeper-v1.0.2-win-x64.zip
```

## 已知限制

- 判定完全基于本机文件；若 Steam 云端订阅状态与本机缓存不一致（如刚操作完、离线、账号切换），以本机记录为准。建议先刷新/重启 Steam。
- 多个本地账号的订阅缓存取并集：只要任一本地账号订阅了该 Mod，它就会被保护（保守策略）。
- 名称识别只是两个常见格式的 best-effort；不联网查询创意工坊标题。
- 不处理 Steam 的下载缓存（`steamapps\workshop\downloads`），只检查 `content` 下的已存在项目。
- 发布包为 Windows x64 文件夹形式（exe + 5 个原生 DLL，免解压）；ARM64 或 32 位 Windows 需要自行用对应 RID 发布。
- 应用未做商业代码签名；首次运行可能触发 SmartScreen 提示，选择“更多信息 → 仍要运行”即可。请只从可信来源获取本程序。

## 隐私

本工具不包含网络请求代码，不读取 Steam 登录凭据，不上传文件路径、Mod 列表或任何遥测数据。日志仅写入本机数据目录。

---

图标为项目自制（扫帚 + 星芒）；界面小图标使用 Windows 自带的 `Segoe MDL2 Assets` 字体，不随附任何第三方资源。界面主字体为微软雅黑 UI，路径使用 Consolas。

## 致歉文案

本项目曾由一位 2B 碳基小模型 subagent 协助，它产生了能帮助上级的幻觉：因为项目上下文太多、注意力涣散，在窗体后端调试过程中尝试操作窗体前端导致崩溃，并尝试拖动窗体，反复干扰到 UI 的视觉校验。本项目我只对其产生了负面影响，故署名委托千问，并以此文案致歉。

![2B 碳基小模型参数表](docs/subagent-2b-params.png)
