# PhiEdit Enhanced Pro

基于 [Re:PhiEdit Next](https://github.com/kclg-YSJ/rpe-next)（PolyForm-Noncommercial-1.0.0）的**逻辑**重新实现的 Phigros 制谱器。
程序完全抛弃原有 Electron/浏览器内核，使用 **C# + WinUI 3（Windows App SDK）+ Win2D** 构建原生 Windows 桌面应用。

- 目标平台：Windows 10 1809 及以上 / Windows 11（x64 为主）
- 不使用浏览器套壳，不依赖 WebView2 / Chromium / Node 运行时
- 界面为 Fluent 风格，全中文文案，不含 Emoji（图标统一使用 Segoe Fluent Icons 字形）
- 兼容 RPE / PEZ 资源：曲绘、音效、噪域皮肤、Shader、音符资源包

当前版本：**1.20.1_BETA2**

---

## 主要功能

- **主界面**：自定义侧栏（开始 / 谱面库 / 新建 / 渲染 / BPM 计算器 / 格式转换 / 弹出编辑器），内容区按页切换；支持 WinUI 3 云母（Mica）半透明背景，透明度可在设置中调节
- **谱面库**：导入、新建、内置示例、进入编辑、单条导出；视图状态按谱面独立记忆
- **谱面编辑**：一块 `CanvasControl` 同时绘制音符区与判定线事件区（中间可拖动分隔条）；支持放置 / 选择 / 拖动 / 吸附 / 框选 / 复制粘贴 / 镜像 / 撤销重做
- **工作区形态**：双栏（左区 / 右区各选音符、判定线事件、噪域或音乐）或单栏；左右内容不重复
- **判定线与音符层**：开始页顶栏提供判定线管理（增删、显示名）、判定线选择、事件层选择、音符层管理与音符层选择
- **实时预览**：编辑区后方分层叠加实时预览与谱面背景（亮度独立可调）；也可打开独立预览窗口
- **资源兼容**：PEZ / ZIP 导入、音符资源包、背景图、打击音效、旧版 Phigros 谱面（`formatVersion: 3`）
- **音频**：背景音乐与分判定层音效分层播放，音量可调
- **BPM 计算器**：按美国专利 US 6,448,484 B1 的方法从音频测速，给出全速 / 半速读法、别名速度、置信度与节拍时间轴

开发者文档见 [docs/DEVELOPMENT-GUIDE.md](docs/DEVELOPMENT-GUIDE.md)，与原版功能对照见 [docs/FEATURE-PARITY.md](docs/FEATURE-PARITY.md)。

---

## 构建与运行

| 组件 | 版本 |
| --- | --- |
| .NET SDK | 8.0（目标框架 `net8.0-windows10.0.19041.0`） |
| Windows App SDK | 1.8.260209005 |
| Win2D (`Microsoft.Graphics.Win2D`) | 1.4.0 |
| NAudio / PureFlac | 2.2.1 / 1.0.0 |

```powershell
dotnet build PhiEdit.sln -c Debug
dotnet run --project src/PhiEdit.App/PhiEdit.App.csproj
dotnet test src/PhiEdit.Core.Tests/PhiEdit.Core.Tests.csproj
```

> Windows App SDK 的 XAML 编译器在控制台代码页非 UTF-8 时可能静默失败
> （`MSB3073 ... XamlCompiler.exe 已退出，代码为 1`）。先执行 `chcp 65001` 再构建即可。

---

## 版本约定

版本号格式：`[x].[y].[z]_BETA[i]`

- `x`：仅在用户明确要求时变更
- `y`：新增大功能
- `z`：大功能的小功能追加
- `i`：缺陷修复
- 若 `y` 与 `z` 均为 0，则不加 `_BETA[i]` 后缀

当前版本：`1.20.1_BETA2`

---

## 许可

本仓库代码遵循与衍生项目一致的 **PolyForm-Noncommercial-1.0.0** 许可。
`reference/` 下的原始源码版权归原作者所有，未纳入版本管理。
