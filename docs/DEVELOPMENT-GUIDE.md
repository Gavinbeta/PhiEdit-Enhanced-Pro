# PhiEdit Enhanced Pro 开发指南

面向接手本项目的开发者。记录了当前架构、关键机制、代码约定与待办。
阅读前请先构建并运行程序，对照实际界面理解本文描述。

---

## 1. 项目定位

用 C# / WinUI 3 原生重写 Re:PhiEdit Next 的制谱逻辑，不依赖浏览器内核。
`reference/` 下是原始 RPE Next 与 phira-render 源码，**仅供逻辑参考**，受第三方许可约束，不纳入版本管理。
实现新功能前，应先完整阅读参考源码对应部分，确认根因后再改代码，不要照搬其固定像素常量。

---

## 2. 解决方案与分层

```
PhiEdit.sln
├─ src/PhiEdit.Core         纯 .NET 8 领域层，无 UI 依赖
├─ src/PhiEdit.App          WinUI 3 应用层（Microsoft.WindowsAppSDK 1.8 / Win2D 1.4）
└─ src/PhiEdit.Core.Tests   xUnit 单元测试
```

`PhiEdit.Core` 不引用任何 UI 程序集，领域逻辑可在 CLI 或测试中直接复用。

### Core 主要命名空间

| 命名空间 | 职责 |
| --- | --- |
| `Beats` | `Beat`（拍的三元组）、`TempoMap`（拍 ↔ 秒，支持多段变速） |
| `Charts` | `ChartDocument`、`JudgeLine`、`Note`、`NoteLayer`、`MusicLayer`、`NoiseArea`、`WorkspaceLayout`、`ChartViewState` |
| `Editing` | `EditorSession`（会话状态）、`ChartEditor`（**所有写操作唯一入口**）、`UndoStack` |
| `Layout` | `EditViewport`（拍 ↔ 像素、舞台 X ↔ 像素的唯一真源）、`GridLayout`、`VerticalGrid` |
| `Rendering` | `EditorPalette`（绘制颜色与线宽集中定义） |
| `IO` | `RpeJson`、`ProjectStore`、`ChartAssetStore`、`OfficialChartConverter`、`OfficialNoiseConverter`、`ProjectValidator` |
| `Preview` | `PreviewScene`、`PreviewClock`、`NoiseAreaRuntime`、`PreviewRenderOptions`、`IPreviewAudioPlayer` 等 |
| `Bpm` | 专利 US 6,448,484 B1 的测速实现链（能量提取 → 瞬态 → 遮罩搜索 → 别名解析 → 节拍图） |
| `Skins` | `NoteSkin` / `NoteSkinLibrary` / `MiniYaml` |
| `Extensions` | `IEditorExtension` / `IChartSerializer` / `IToolProvider` / `IExtensionRegistry` |

### App 主要类型

| 类型 | 职责 |
| --- | --- |
| `App` | 应用入口、主题（固定 Dark）、版本文本、编辑器窗口管理 |
| `MainWindow` | 主界面窗口：侧栏导航、谱面库、设置、Mica 背景、皮肤/库数据持有者 |
| `Views/LandingPage` | 主界面内容与侧栏（自定义侧栏，非 NavigationView），数据驱动设置页 |
| `EditorWindow` / `EditorWindow.View` | 编辑器窗口：顶栏 Ribbon、编辑画布、属性栏、视图状态与预览联动 |
| `Controls/EditorCanvas` | **一块** `CanvasControl` 绘制音符区与事件区（分区绘制，不是两个画布） |
| `Controls/PreviewCanvas` | Win2D 实时预览，支持 `BackgroundOnly` 模式 |
| `PreviewWindow` | 独立预览窗口，含背景层 + 预览层两个 PreviewCanvas |
| `Services/SettingsStore` | 设置持久化（`%LOCALAPPDATA%/PhiEditEnhancedPro/Settings.json`），读写直接落盘 |
| `Services/SettingsUiFactory` | 按 `SettingSpec` 生成设置卡片，管理依赖显隐与取值 |
| `Services/MicaHelper` | 主界面云母背景（MicaController + TintColor），编辑器不接入 |
| `Controls/BpmTimeline` / `Views/BpmCalculatorView` | BPM 计算器界面与时间轴 |

---

## 3. 关键机制

### 3.1 编辑数据与撤销

- `EditorSession` 保存当前判定线、事件层、音符层、选择集、网格参数、视口等；**不直接写谱面**。
- 所有写操作（增删音符/事件/判定线、移动、镜像等）必须经 `ChartEditor`，内部压入 `UndoStack`（`IUndoableAction`），保证 Ctrl+Z / Ctrl+Y 可用。
- 领域模型改动前先局部解析并验证，全部通过再一次性提交；异常路径要回滚，不留半完成状态。

### 3.2 时间轴与网格

- 时间轴**自下而上**流逝，判定线（播放头）固定在下方。
- `EditViewport` 是纵向位置的唯一真源：滚轮、缩放、进度条、播放推进都只改它，变化后广播给画布与底栏。
- 网格：整拍线红色加粗；横线（细分）绿色；竖线黄色，**奇数根时中央线加粗**。网格只画到判定线，音符可越过判定线继续绘制。

### 3.3 编辑画布（EditorCanvas）

- 单块 `CanvasControl`，`Layout(width)` 把宽度切为左区/中缝/右区；由 `WorkspaceLayout` 决定每区绘制内容。
- `DrawRegion` 按 `WorkspaceContent` 分发：`Notes` 画音符、`Events` 画事件、`Noise` 画噪域时间条、`Music` 列出各音符层指派与静音状态。
- 透明模式下降低底色 Alpha，让下方预览层透出。

### 3.4 预览分层

预览由**两层** `PreviewCanvas` 叠加（编辑器内与独立预览窗口结构一致）：

```
黑底 → ChartBackgroundPreview（BackgroundOnly=true，谱面背景图）→ EmbeddedPreview（音符/判定线/HUD，透明清屏）→ EditorCanvas
```

- `PreviewRenderOptions.BackgroundOnly=true` 时只画黑底 + 背景图，跳过纹理/场景加载。
- 预览层用 `ContentOpacity` 控制内容不透明度，背景层用 `BackgroundBrightness` 控制亮度，两者互不干扰。
- 关闭预览时停止渲染（RenderingEnabled=false），避免时钟继续推进触发采样。
- 时钟推进必须基于当前位置，不能用固定锚点（会导致倒退）。

### 3.5 工作区布局

`WorkspaceLayout`（每谱面独立记忆在 `ChartViewState.Layout`）：

- 双栏：`Left` / `Right` 各为 `Notes | Events | Preview | Music`，`EnsureDistinct()` 保证左右不同。噪域已完整删除（改独立编辑方式），实时预览可作为栏位显示。
- 单栏：`Single` 指定唯一内容。
- 打开谱面时优先恢复记忆值，否则读设置 `editor.workspace*` 的默认值。

### 3.6 设置系统

- `SettingsStore` 直接读写 JSON，无内存缓存；`Changed` 事件通知实时生效（如云母透明度）。
- `SettingSpec` 描述一条设置：Key / Title / Kind（Combo / Toggle / Slider / Action / Info）/ Default / Options / SliderMin/Max/Default / DependsOnKey/Value。
- 依赖规则：父项值匹配时才显示子项，**否则整张隐藏卡片**（不变灰、不占位、不禁用）；父项隐藏时子项级联隐藏。分组由 `SettingsUiFactory` 自动处理，不要手工标记。
- 设置页视觉标准：内容区 900px 居中，分类标题 24px，卡片深色无边框圆角横条，标题 14px 不加密 + 说明 13px 次要灰，右侧控件右对齐。
- 新增设置项后在 `LandingPage.xaml.cs` 的 `AppearanceGroups/LibraryGroups/EditorGroups` 中按侧栏顺序添加，编号 Sxxx 自动生成。

### 3.7 主界面云母背景

- 仅 `MainWindow` 接入，`EditorWindow` 不接入。
- `MicaHelper.Apply(enable, tint)` 用 `MicaController` + `SystemBackdropConfiguration`（固定 Dark 主题），通过 `TintColor` 控制壁纸透出程度；**不要用 Light 主题**（会把 UI 染成灰白）。
- 背景透明度 / 卡片透明度两个滑动条（默认 70 / 50）由 `ApplyMica` 动态改画刷 Alpha 与 tint。
- 系统不支持时静默回退纯色背景。

### 3.8 数据持久化

- 谱面库：`%LOCALAPPDATA%/PhiEditEnhancedPro/Library`，`ChartLibraryStore` 管理索引与条目。
- 视图状态：`ChartViewState` 随库条目保存，实现每谱面独立记忆。
- 设置：`%LOCALAPPDATA%/PhiEditEnhancedPro/Settings.json`。
- 自动保存：由 `editor.auto-save` 等设置控制（时机与保存对象可配）。

---

## 4. 代码约定

- **界面禁止使用 Emoji**，图标统一 Segoe Fluent Icons 字形。
- 编辑区必须是**一块** `CanvasControl`，音符区与事件区由同一画布分区绘制，不允许拆成两个画布再伪装。
- 所有可展开列表的子项标题格式：`【父名（灰）】·【子项名（白）】`；侧栏列表文字与图标一律白色。
- "主题色"指设置项 `appearance.accent-source` 决定的颜色；当前系统强调色只是临时占位。
- 外部文件来源路径（Index.json / ZIP 条目）必须先安全规范化校验再拼接；ZIP/资源读取统一走 `ChartAssetStore` 限制。
- 异步请求用独立 CTS 或请求代次判断，仅当前请求可更新 UI，避免旧请求竞态。
- 公共数值入口校验 0 / 负数 / NaN / 无穷；音频偏移/时长/倍速在所有声部一致处理。
- 版本号：`[x].[y].[z]_BETA[i]`，规则见 README；每完成一个功能或修复都要改版本号。
- 写任何程序前先完整阅读 `reference/` 中对应参考源码（PhiEdit-Base-main.zip / phira-render-main.zip 解压于 `reference/`）。

---

## 5. 测试与验证

```powershell
dotnet test src/PhiEdit.Core.Tests/PhiEdit.Core.Tests.csproj
```

- 测试不要 `Thread.Sleep` 后取精确时间值断言，取操作完成后的冻结值更稳定。
- 每次修改后：构建通过 → 测试通过 → **启动主窗口供用户查看**（不得只报告构建/测试结果）→ 提交并按规则升版本。
- 供用户查看的窗口不得置顶。

---

## 6. 待办与已知限制

- **噪域 / 音乐编辑区**：目前是查看性质（噪域时间条、音乐层指派与静音状态），尚未实现编辑交互（拖动改时间、指派音乐等）。
- **侧栏高度**：窗口纵向很矮时退出项可能被展开子列表挤压；相关高度计算曾多次尝试，目前回退到简单方案，待重新设计（建议独立 ScrollViewer 或分页）。
- **工作区记忆**：`ChartViewState.Layout` 已持久化，但设置与记忆的优先级在极端情况下仍需更多实测。
- **多选导出**：谱面库多选导出尚未实现（当前仅单条导出）。
- **IChartSerializer / IToolProvider / IEditorExtension**：扩展接口已定义，但尚未有实际外部扩展加载机制。
- **自动保存**：设置项已就位，仍需按不同保存时机做更多端到端验证。
- **独立预览窗口**：背景层已修复，播放时钟切换（预览时钟 ↔ 音频时钟）后背景层与预览层的同步需更多实测。
- **平台**：以 x64 为主，x86 / ARM64 未逐一验证。

---

## 7. 相关文档

- `docs/ARCHITECTURE.md`：早期架构说明（部分内容已过时，以本文为准）
- `docs/FEATURE-PARITY.md`：与原版 RPE 的功能对照
- `docs/BPM-BENCHMARK.md`：BPM 计算器基准测试集
