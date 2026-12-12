# 《金庸群侠传XR》iOS / iPadOS 移植与适配报告

> 适用基准：Godot **4.7.2-stable (.NET / C#)** + **.NET 10 (`net10.0`)** + iPadOS / iOS 15.0+ (ARM64)

---

## 一、工程调研结论

| 检查项 | 现状与结论 |
| --- | --- |
| Godot 引擎与 SDK | `Godot.NET.Sdk/4.7.2`（`project.godot` features: `4.7`, `C#`） |
| .NET 目标框架 | `net10.0`（`Directory.Build.props` 与 `src/Game.Godot/engine-free-rpg.csproj`） |
| 宿主项目文件 | `src/Game.Godot/engine-free-rpg.csproj`（仓库根目录方案为 `engine-free-rpg.slnx`） |
| 现有导出排除策略 | Windows/Android 预设通过 `exclude_filter="bin/*,obj/*,assets/animation/*,assets/art/*"` 将动画与图集拆至 `Shared Resources PCK` (`base.pck`)；iOS 预设改为仅排除 `bin/*,obj/*`，将 `assets/animation/*` 与 `assets/art/*` 直接打入主包 PCK，实现安装 IPA 后无需额外 `base.pck` 开箱即玩 |
| 随仓外部 MOD | `mods/jyxr-base`（249.8 MB）、`mods/jyxr-maze-direct-exits`、`mods/jyxr-xuanming-shenzhang`、`mods/jyxr-shengun-resource-pack`（82.1 MB） |

---

## 二、改动文件清单与核心适配说明

### 1. iOS 沙盒路径与首次启动内置 MOD 自动初始化
- `src/Game.Godot/Bootstrap/ProjectDataRootResolver.cs`
  - 为 `ios` / `web_ios` 平台返回 `OS.GetUserDataDir()`（对应 iOS App 沙盒 `Documents/`，即 `user://` 物理目录），规避只读 `.app` Bundle 写入失败问题，并与 iPadOS「文件」App 共享目录完全打通。
  - 新增 `ResolveBundledModsDirectoryPath()`，自动探测 App Bundle 内随包打包的 `bundled_mods/`（兼容 `mods/` 与 `res://bundled_mods`）。
- `src/Game.Application/Mods/BundledModInstaller.cs`（新增）
  - 提供不依赖 Godot 的内置 MOD 初始化器：仅当用户 `Documents/mods` 为空（无任何有效 `mod.json`）时，将内置 MOD 通过临时暂存目录 + 原子移动拷贝到 `Documents/mods/`，避免覆盖用户已有 MOD，也防止中途退出留下残缺目录；自动忽略 `.DS_Store`、`.git`、`.gdignore`、`.nomedia` 等辅助文件。
- `src/Game.Godot/UI/ModLauncher/ModLauncherPanel.cs`
  - 启动器在检测到首次启动且存在内置 MOD 时，显示加载遮罩并在后台线程异步执行 `BundledModInstaller.EnsureInitialized()`，避免阻塞主线程触发 iOS Watchdog。
  - 对 iOS 开放「导入 ZIP」按钮（调用 Godot 原生 `FileDialog`，直接拉起 iPadOS 系统「文件」选择器导入第三方 MOD 压缩包），并补充 iPadOS 文件共享指引文案。

### 2. APFS 大小写敏感文件系统防御
- `src/Game.Application/Mods/ModFilePathResolver.cs`（新增）、`ModContext.cs`、`ModRegistry.cs`
  - 为 `mod.json`、`data/` 及 `packs`（`.pck`）路径提供“精确匹配优先 + 大小写不敏感逐级目录回退”。
- `src/Game.Content/Loading/CaseInsensitivePathResolver.cs`（新增）、`ExternalMediaCatalog.cs`、`JsonContentLoader.cs`、`ModContentLoader.cs`、`DefinitionSourceReader.cs`、`StorySourceReader.cs`
  - `ExternalMediaCatalog` 在保持“高优先级 MOD 覆盖低优先级 MOD”顺序的前提下，每层优先精确匹配、次选大小写不敏感匹配，同时兼容 `assets/art`、`assets/audio` 目录大小写差异。
  - `data`、`patches`、`game-config.json`、`stories`、`*.story`、`*.patch.json` 及各定义文件扫描均启用大小写不敏感回退。
- `src/Game.Godot/Resources/AssetResolver.cs`、`src/Game.Godot/UI/ModLauncher/ModItemCard.cs`
  - 为 `res://` 导入资源及动画资源增加按目录懒缓存的大小写不敏感回退（加载新 MOD / PCK 时自动清缓存）；启动器 MOD 封面图 `poster.*` 同步支持大小写回退。

### 3. iOS NativeAOT / Trimming 兼容性保护
- `src/Game.Expressions/ExpressionRegistries.cs`
  - 移除 `Array.CreateInstance(elementType, ...)` 与 `typeof(Array).GetMethod(nameof(Array.AsReadOnly))!.MakeGenericMethod(elementType)` 动态泛型反射，改为针对 5 种表达式 CLR 类型的静态 `switch`（彻底消除 NativeAOT 对值类型动态泛型的运行时崩溃风险）。
  - 为 `MethodInfo.MetadataToken` 排序增加 `InvalidOperationException` 安全回退，兼容 NativeAOT 裁剪元数据场景。
- `src/Game.Godot/engine-free-rpg.csproj`、`src/Game.Godot/Rd.xml`（新增）
  - 在 `ExportDebug`、`ExportRelease` 及 `RuntimeIdentifier` 为 `ios*` 时统一启用 `JsonSerializerIsReflectionEnabledByDefault=true`、`TrimmerRootAssembly` 与 `RdXmlFile`。
  - 针对 `ios*` 自动启用 `PublishAot=true`、`IlcGenerateCompleteTypeMetadata=true`、`IlcGenerateStackTraceData=true`，并通过 `Rd.xml` 保留 `GodotSharp`、`engine-free-rpg` 及全部 `Game.*` 程序集反射与 JSON 序列化元数据。

### 4. iPad 屏幕安全区（Safe Area）与触控体验适配
- `src/Game.Godot/UI/SafeAreaInsets.cs` + `SafeAreaInsets.cs.uid`（新增）
  - 读取 `DisplayServer.GetDisplaySafeArea()` 并换算到当前 Viewport 逻辑像素边距（桌面端返回 0，零影响）。
- `src/Game.Godot/UI/Hud/HudPanel.cs`、`src/Game.Godot/UI/Battle/BattleScreen.cs`、`ModLauncherPanel.cs`
  - 监听 `Viewport.SizeChanged`，为大地图 HUD（顶部状态栏与右下角轮盘）、战斗 UI 层（含底部技能/行动栏）及启动器底栏自动应用安全区边距，避免 iPad 底部 Home Bar 遮挡关键按钮。
  - 为 HUD 左上角难度/周目图标增加移动端点击 Toast 提示（弥补触屏无 Hover Tooltip）。
- `src/Game.Godot/UI/Battle/Controllers/BattleActionPanelController.cs`
  - 战斗中选择消耗品目标阶段新增触屏「取消」按钮，无需鼠标右键即可撤销使用。
- `src/Game.Godot/UI/MiniGame/LightnessTrainingScreen.cs`
  - 补充原生 `InputEventScreenTouch` / `InputEventScreenDrag` 坐标映射处理，并避免移动端点击开始时瞬移主角。

### 5. 导出预设、CI 流水线与测试工具
- `src/Game.Godot/export_presets.cfg`：新增 `[preset.3]`（`iOS iPad`），启用 ARM64、ETC2/ASTC、通用设备（iPhone + iPad 原生全屏）、`export_project_only=true`，并在 `application/additional_plist_content` 写入 `UIFileSharingEnabled`、`LSSupportsOpeningDocumentsInPlace`、`UIRequiresFullScreen` 与中文显示名 `金庸群侠传XR`。
- `.github/workflows/build-ios-ipa.yml`（新增）：`macos-latest` 云端自动编译未签名 `JYXR-iPad-unsigned.ipa` 并生成 `.sha256` 校验文件。
- `tools/CheckAssetCaseSensitivity.ps1`（新增）：可重复执行的 APFS 资源大小写校验脚本。
- `tests/Game.Tests/BundledModInstallerTests.cs`（新增）、`tests/Game.Tests/ExternalMediaCatalogTests.cs`：补充内置 MOD 安装与大小写回退单元测试。

---

## 三、资源大小写检查结果（APFS 体检）

运行 `./tools/CheckAssetCaseSensitivity.ps1` 结果如下：

- **扫描总数**：`2,309` 处资源引用（覆盖 `mods/*` 的 `resources.json`、角色模型、技能/招式动画、JSON/Patch 与 `.story` 显式路径）
- **APFS 大小写不一致（高危）**：**`0` 处**
- **历史遗留缺失项**：`34` 处（均为 `mods/jyxr-base/data/resources.json` 中源自旧版 Unity 音游/旧 UI 边框的未使用条目，如 `ui/touch/*`、`head/dialog-*`，磁盘上本就不存在对应文件）

> 后续新增或导入第三方 MOD 时，可在仓库根目录随时执行 `./tools/CheckAssetCaseSensitivity.ps1` 做体检。

---

## 四、本地验证结果与未验证项

- **已通过验证**：
  1. `./tools/ValidateGodotScriptUids.ps1`：全部 Godot C# 脚本与 `.cs.uid` 配对完整（退出码 `0`）。
  2. `./tools/CheckAssetCaseSensitivity.ps1`：2,309 条资源引用中 `0` 处大小写不匹配（退出码 `0`）。
  3. XML 校验：`src/Game.Godot/engine-free-rpg.csproj` 与 `src/Game.Godot/Rd.xml` 格式有效。
  4. .NET 10 Roslyn (`csc.dll`) 校验：
     - 全部 22 个新增/修改 C# 文件语法检查 `0` 错误；
     - `Game.Expressions`（含 `ExpressionRegistries.cs` AOT 改造）与 `Game.Application.Mods` 完整语义编译零警告零错误；
     - 实跑行为测试套件验证了 `BundledModInstaller`（首次初始化、跳过 `.DS_Store`、不覆盖已有用户 MOD）、`ModFilePathResolver` 与 `ExternalMediaCatalog`（大小写回退与 MOD 覆盖优先级）全部通过。
- **当前环境受限 / 仍待验证项**：
  1. 当前 Windows 终端环境经由本地代理访问 `api.nuget.org` 时因 SSL 证书链 (`NU1301: PartialChain`) 无法在线还原 `Parlot`、`xunit` 与 `Godot.NET.Sdk/4.7.2`，因此未在本机完成 `dotnet test engine-free-rpg.slnx` 全量测试与 `engine-free-rpg.csproj` 完整构建；GitHub Actions 工作流中已内置 `dotnet test` 门禁，推送后会在云端完整执行。
  2. Godot iOS 导出、NativeAOT (`ios-arm64`) 编译、Xcode 构建及 iPad 真机触控/安全区/文件共享行为需在 GitHub Actions (`macos-latest`) 与目标 iPad 上实机验收。

---

## 五、推送至 GitHub 触发云端编译注意事项

1. **确保大文件完整推送**：
   - `mods/jyxr-base/`（约 250 MB）与 `src/Game.Godot/assets/`（约 112 MB）包含游戏核心资产。推送到 GitHub 前请确认没有被 `.gitignore` 忽略；若单文件超过 100 MB，请使用 Git LFS（工作流已开启 `lfs: true`）。
2. **触发方式**：
   - **手动触发**：进入 GitHub 仓库 → **Actions** → **Build iOS (iPad) Unsigned IPA** → **Run workflow**，可按需选择：
     - `bundle_mode`：
       - `base-and-light-addons`（默认推荐）：内置 `jyxr-base` + `迷宫直达` + `玄冥神掌强化`，IPA 体积较均衡且开箱即玩；
       - `all-mods`：连同 82 MB 的 `神棍资源替换包` 一并内置；
       - `base-only`：仅内置 `jyxr-base`。
     - `bundle_identifier`：默认 `com.jyxr.game`，如你的 `.p12` 描述文件绑定了固定 App ID，可在此直接填入。
   - **Tag 自动触发**：推送任意 `v*` 标签（例如 `git tag v1.1.0-ios && git push origin v1.1.0-ios`）。
3. **产物下载与排错**：
   - 首次编译因需下载 Godot 4.7.2 Mono 模板与执行 NativeAOT，预计耗时 15–25 分钟（后续有缓存会大幅提速）。
   - 成功后在 Workflow Run 页面底部 **Artifacts** 下载 `JYXR-iPad-unsigned-ipa`，解压即得 `JYXR-iPad-unsigned.ipa` 与 `JYXR-iPad-unsigned.ipa.sha256`。
   - 若某步失败，可下载自动上传的 `ios-build-logs` Artifact 查看 `godot-import.log`、`godot-export.log` 与 `xcodebuild.log`。

---

## 六、使用 `.p12` 证书签名安装与 iPad MOD / 存档管理

### 1. 签名安装未签名 IPA
任选以下支持 `.p12` + `.mobileprovision` 的工具即可直接签名安装到 iPad：
- **iPad 端直签**：全能签 / 轻松签 (ESign) / Feather / Scarlet —— 导入 `JYXR-iPad-unsigned.ipa` → 选择你的 `.p12` 证书（输入密码）与 `.mobileprovision` → 点击签名并安装。
- **电脑端签名**：
  - **Windows / macOS**：使用 **Sideloadly** 或 **爱思助手**，载入 IPA 与个人证书安装；
  - **macOS / Linux CLI (`zsign`)**：
    ```bash
    zsign -k cert.p12 -p "<p12密码>" -m profile.mobileprovision -o JYXR-iPad-signed.ipa JYXR-iPad-unsigned.ipa
    ```
    签名后通过 Apple Configurator / Finder / `ios-deploy` / `pymobiledevice3` 安装到 iPad。

### 2. 首次启动与管理 MOD / 存档
1. **开箱即玩**：首次打开《金庸群侠传XR》时，启动器会自动将随包内置的 `jyxr-base` 等 MOD 解压初始化到沙盒 `Documents/mods/`，完成后直接点击「启动!」即可游玩。
2. **通过 iPadOS「文件」App 管理**：
   - 打开系统自带 **「文件」App →「我的 iPad」→「金庸群侠传XR」**，即可直接看到：
     - `mods/`：存放主 MOD 与各类 Addon MOD（每个 MOD 文件夹内直接包含 `mod.json`）；
     - `userdata/<主MOD id>/`：存放 `saves/` 存档、`profile.json` 全局档案与 `settings.json` 设置，可随时备份或与电脑端互传存档；
     - `launcher/settings.json`：启动器勾选与加载顺序配置。
3. **启动器内一键导入 ZIP**：
   - 在游戏启动器界面点击右下角 **「导入 ZIP」**，通过 iPadOS 系统文件选择器选中第三方 MOD `.zip` 包，游戏将自动校验并解压至 `mods/` 目录。
