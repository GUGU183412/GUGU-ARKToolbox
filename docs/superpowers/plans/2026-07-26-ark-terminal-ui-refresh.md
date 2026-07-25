# Ark Terminal UI Refresh Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 将现有 GUGU 方舟工具箱升级为“方舟生存终端”视觉，并加入可关闭的功能性动效和安装进度反馈，发布为 V0.1.7。

**Architecture:** 新增 `Themes/ArkTheme.xaml` 作为唯一视觉令牌与基础控件样式来源；`MainWindow.xaml` 只负责窗口构图和业务控件；`MainWindow.xaml.cs` 只新增窗口、标签、拖放与安装进度相关的动效协调。测试项目通过源码契约检查防止主题、动效钩子和版本再次漂移。

**Tech Stack:** WPF, XAML, C# 7.x, .NET Framework 4.8, MSBuild, 自有控制台测试工具。

---

### Task 1: UI contract tests

**Files:**
- Create: `Tests/UiContractTests.cs`
- Modify: `Tests/Program.cs`
- Modify: `Tests/GUGUToolbox.PatchTests.csproj`

- [ ] 添加四项源码契约测试：主题资源、窗口布局、功能动效、0.1.7 版本一致性。
- [ ] 运行 `MSBuild.exe Tests/GUGUToolbox.PatchTests.csproj /t:Rebuild /p:Configuration=Debug` 后执行测试程序，确认新增测试因资源和钩子尚未存在而失败。

### Task 2: Theme and window composition

**Files:**
- Create: `Themes/ArkTheme.xaml`
- Modify: `App.xaml`
- Modify: `GUGUToolbox.csproj`
- Modify: `Themes/Generic.xaml`
- Modify: `MainWindow.xaml`

- [ ] 定义背景、表面、文字、边框、强调色、圆角与动效时长资源。
- [ ] 实现 Button、CheckBox、RadioButton、输入控件、GroupBox、ScrollViewer、ProgressBar 和 `RoundedTabItem` 的一致样式及焦点/禁用状态。
- [ ] 将窗口改为 860×680 的深色终端构图，重做标题栏与标签导航，保留所有业务控件名和事件。
- [ ] 在汉化补丁页加入 `installProgressBar` 和明确的空闲、拖放、安装状态层级。
- [ ] 重新构建并运行测试，确认主题与布局契约通过。

### Task 3: Functional motion

**Files:**
- Modify: `MainWindow.xaml`
- Modify: `MainWindow.xaml.cs`

- [ ] 添加 `WindowEntranceStoryboard`，窗口加载时在系统允许动画的情况下执行 240ms 淡入位移。
- [ ] 添加 `MainTabs_SelectionChanged`，标签内容在系统允许动画的情况下执行 180ms 淡入位移。
- [ ] 添加 `AnimateDropZone`，拖入/离开/选择完成时执行 160ms 反馈。
- [ ] 安装开始显示进度条，每个文件更新进度，成功为 100%，失败保留错误状态。
- [ ] 运行全部测试和 Release 构建。

### Task 4: Version, visual review, and release

**Files:**
- Modify: `Properties/AssemblyInfo.cs`
- Modify: `release.ps1`
- Modify: `README.md`
- Modify: `项目架构说明.md`

- [ ] 将程序、脚本、文档和窗口显示版本统一为 0.1.7，并记录 UI 焕新说明。
- [ ] 启动 Release 程序并捕获实际窗口截图；按视觉复核表检查并修正可见问题。
- [ ] 运行 `release.ps1 -NoPause`，确认完整构建、测试和 ZIP 生成成功。
- [ ] 使用三个真实 V9.7 ZIP 再运行测试程序，确认安装兼容性未回归。
- [ ] 提交隔离分支，合并到 `main`，在 `main` 上重新验证，推送分支与 `v0.1.7` 标签。

