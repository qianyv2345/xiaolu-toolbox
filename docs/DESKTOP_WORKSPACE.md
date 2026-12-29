# Windows 桌面工作台开发说明

独立版 v7.6.3 沿用 .NET Framework、Windows Forms 和既有设置文件。达芬奇内插件仍为 v5.7。运行库准备步骤见 [README](../README.md#开发与构建)，尺寸、动画和验收规则见 [UI 开发规范](UI_SPEC.md)。

## 从操作找到代码

下表中的 C# 文件均位于 `src/desktop`。桌面仍使用 `MainForm` 分部类组合页面。目录解析、勾选索引、同步请求和批次计划由独立类型负责，可用模拟数据验证。

| 要调整的功能 | 入口 | 需要保持的行为 |
| --- | --- | --- |
| 启动、单实例、退出 | `Program.cs`、`MainForm.cs`、`InstanceHandoff.cs` | 最小化留任务栏，关闭隐藏到托盘。退出或切换版本前先核对仍在执行的任务。 |
| 增加工具、修改入口及搜索词 | `DesktopCatalog.cs`、`ToolFinder.cs` | 侧栏序号和首页卡片随模块注册顺序生成。搜索结果复用现有入口，打开后仍由用户确认具体任务。 |
| 导航、状态、主题和页面尺寸 | `DesktopShell.cs`、`ModernHomeCard.cs`、`Navigation.cs`、`WindowChrome.cs`、`LayoutViewport.cs` | 保留当前模块，页面对象只创建一次。隐藏或最小化时停止装饰动画和预加载。 |
| 输入框、表格及公共绘制 | `Widgets.cs`、`RoundedInputs.cs`、`RoundedTextArea.cs`、`SoftCheckBox.cs`、`SoftProgressBar.cs` | 使用当前主题，按运行时比例计算尺寸。表格无内部网格线，焦点移到屏幕外的输入框时滚动显示。 |
| 托盘、工具栏和二级菜单 | `Tray.cs`、`PopupMenuRenderer.cs`、`PopupMenuScroll.cs` | 打开时先刷新项目，再按字体、图标和可用屏幕区域测量。长菜单局部滚动。 |
| 下拉框和展开列表 | `RoundedInputs.cs`、`RoundedComboPopup.cs` | 复用原生选择和键盘逻辑，收起时的框高与展开列表行高分开，勾选标记与鼠标悬停分开。 |
| 连接、轮询和任务进度 | `ResolveSession.cs`、`ResolveProjectCatalog.cs`、`Backend.cs` | 先解析完整目录，再替换页面数据。命令持有项目标识，异步回调还会检查请求是否过期。 |
| 时间线列表 | `ResolveTimelinePage.cs`、`TimelineGridRows.cs` | 勾选代表批量范围，高亮代表当前视图的行选择。同一项目内按时间线 ID 保留结果与勾选，切项目时清空。 |
| 时间线管理 | `Dialogs.cs`、`TimelineCopyEpisodes.cs` | 默认批量复制。指定集数时将去重后的有序数组作为 `options.numbers` 传给连接层，留空时仍用 `start` 和 `count`。两者都走整批重名检查。 |
| 剧本对照 | `ScriptOverlayIntegration.cs`、`ScriptOverlayForm.cs`、`ScriptOverlayLayout.cs`、`ScriptOverlayReadout.cs`、`ScriptOverlayMenu.cs` | 主窗协调自动匹配和入口，悬浮窗分别管理状态、尺寸、字幕绘制和菜单。保留旧版保存的物理宽度及框选坐标。 |
| 全集台词预览 | `EpisodeScriptPreviewForm.cs`、`SubtitleSource.cs` | 支持独立打开。导入、切换项目和切换集数时校验剧本来源。空白窗支持导入，已有台词时忽略误拖。 |
| 剧本预览 | `ScriptParser.cs`、`ScriptPlayback.cs`、`ScriptReaderIntegration.cs`、`ScriptReaderForm.cs`、`ScriptReaderWindow.cs`、`ScriptReaderPage.cs` | 保留原文段落，与台词核对共用字幕快照。估算位置只用于显示，手动翻阅要暂停跟随。 |
| 等待下载和自动上轨 | `VideoOverlayForm.cs`、`OverlayDownloadBatch.cs` | 在后台读取目录，保留手动指定。文件稳定后预检，预检后再核对同一批文件。写入前可取消，失败后不自动重试写入。 |
| 核对本集 | `SubtitleAuditWindow.cs`、`SubtitleAuditView.cs` | 按发起窗口的选择确定集数。读取字幕、异步回调、定位播放头时校验项目、时间线与轨道。自动核对与手动标记独立。 |
| 文件夹同步 | `ResolveSyncPage.cs`、`SyncRequest.cs`、`SyncSources.cs` | 交给后台前复制来源、目标、间隔和映射。检查返回后重新核对项目和选择。目标失效时请用户重选。 |
| 历史记录和设置 | `TaskHistory.cs`、`TaskHistoryForm.cs`、`DesktopSettingsPage.cs` | 新建记录写入成功后才淘汰旧记录。按记录 ID 恢复光标。质检可按原范围复查，历史窗口不会重放写入操作。 |
| 剪映批量字幕 | `JianyingForm.cs`、`JianyingPreview.cs`、`JianyingQueue.cs`、`JianyingBatchFlow.cs` | 扫描使用独立参数，修改输入后丢弃旧结果。重试保留已保存的字幕。 |
| 批量创建文件夹 | `FolderBatch.cs`、`FolderBatchForm.cs`、`FolderBatchWorkflow.cs` | 预览与创建分开。已存在的同名文件或文件夹跳过。停止后保留已创建目录。 |
| 录屏 | `RecordingPage.cs`、`RecordingForm.cs`、`RecordingPreview.cs`、`RecordingDevices.cs`、`RecordingPreferences.cs` | 窄屏只滚动设置区，停止按钮始终留在操作区。设备按 ID 恢复，已指定的设备缺失时须显式重选或关闭该声源。 |
| 窗口管理 | `WindowManagerForm.cs`、`WindowManagerEffects.cs` | 按受管窗口状态启用操作。全部取消置顶前二次核对目标，默认选项为取消。 |

## 操作和布局约定

- 侧栏各项保持相同间距。侧栏、首页卡片和查找入口仅在鼠标停留后短暂提示键位。主按钮文字、图标、焦点线和勾选标记统一使用 `Palette.OnAccent`。
- `Ctrl+K` 打开工具查找。支持用空格组合中文和英文关键词。方向键移动，回车打开，Esc 关闭。主窗口内的 `Ctrl+1` 至 `Ctrl+7` 对应当前侧栏顺序。无录屏构建自动省去录屏入口。
- 达芬奇时间线页中，`Ctrl+F` 选中搜索词。回车定位第一条，Esc 清除搜索。用 Ctrl 或 Shift 高亮多行，空格切换勾选。筛选隐藏的勾选仍会参加批量操作，提示栏提供查看和取消入口。
- 默认窗口 1360 × 880，正常最小窗口 1100 × 720，均按逻辑像素设计。系统 DPI 在 `UI.ScaleFor` 读取。`ThemedForm` 首次显示前统一缩放。动态更新固定行高时用 `UI.RowHeight` 区分是否已缩放，避免把初始逻辑尺寸放大两次。
- 工作区放不下最小尺寸时先缩短侧栏、调整工具条和录屏布局，再使用局部滚动条。跨屏移动结束后按目标工作区约束窗口，移回有足够空间的屏幕时恢复之前的尺寸。程序保持系统 DPI 感知。
- `PageHost` 分批创建隐藏页面的窗口句柄，按工作区大小准备页面。切页动画只改变位置。首次绘制后开始计时，避免高分屏重绘占掉大半段动画。传入 `--results` 后，导航自检会记录页面准备时间、切换耗时和各主题的实际位移。停用 Windows 客户区动画后直接显示目标页。
- 时间线数据顺序不变时重用表格行。修改某一项的进度只更新对应模型与可见行。不要在每次勾选或后台状态更新时重建整个列表。

## 验证

下面的页面测试通过独立 Windows 桌面运行，使用临时配置与模拟项目。运行完整自检时请指定刚编译的工具箱程序。`--screenshots` 只输出测试窗口，未指定时不保存窗口截图。

```powershell
python tests/run_desktop_workspace.py --screenshots 'work/desktop-review'
python tests/run_tray_menu.py --screenshots 'work/menu-review'
python tests/run_combo_popup.py --screenshots 'work/combo-review'
python tests/run_script_overlay_layout.py --modes native virtual96 sim125 sim150 sim175 sim200 --screenshots 'work/overlay-review'
python tests/run_subtitle_audit_window.py --modes native virtual96 sim125 sim150 sim200 --screenshots 'work/audit-review'
python tests/run_script_parser.py
python tests/run_timeline_workspace.py
python tests/run_jianying_page.py
python tests/run_window_manager_page.py
python tests/run_freeze_shortcuts.py --fixture-only
python tests/run_update.py
python tests/run_desktop_package.py 'outputs/current/小鹿的妙妙工具箱_独立EXE_v7.6.3_剧本预览与自动上轨版/小鹿的妙妙工具箱.exe'
```

`run_desktop_workspace.py`、`run_tray_menu.py` 和 `run_combo_popup.py` 都支持 `--modes native virtual96 sim125 sim150`。工作台和菜单测试还支持 `lite`。`native` 采用系统 DPI，有第二台显示器时移动真实测试窗口并检查返回位置和尺寸。`virtual96` 使用 Windows 的 96 DPI 虚拟化。`sim125` 和 `sim150` 只对测试进程调整尺寸和字体，用于检查分数比例的布局。`lite` 编译无录屏配置。没有改动系统缩放选项。

`run_tray_menu.py` 在独立桌面打开托盘菜单、子菜单、工具栏和长菜单，验证实际尺寸、文本和键盘交互。`run_combo_popup.py` 验证展开和收起时的窗口、定位、勾选、滚动以及鼠标和键盘选择。`run_desktop_workspace.py` 另核对侧栏间距、键位提示及主按钮文字和图标像素。

`run_script_overlay_layout.py` 检查旧版 628 × 94 窗口、宽窄切换、专注模式、长句滚动、空白导入和全集预览。`run_subtitle_audit_window.py` 使用模拟轨道检查选集、问题筛选、定位、复制和过期结果。带 `sim` 前缀的模式只在测试进程中模拟，不能替代多台物理显示器上的移动试验。窗口截图使用隔离桌面的 Win32 窗口。按钮颜色检查向子控件发送 `WM_PRINTCLIENT`，避免桌面合成缓存造成取色偏差。

`run_update.py` 在创建更新请求时拦截调用，离线检查旧版 .NET 协议设置、已启用 TLS 1.2 和 Windows 系统默认三种情况。验证 GitHub 连接时需另启进程检查首次请求，同一进程内的再次请求可能掩盖初始化顺序问题。

`run_desktop_package.py` 依次调用工作流、输入、素材、分轨、星酱、文件工具、导航和综合界面自检。可通过 `--results` 指定一个新目录保存详细输出。星酱自检使用本机回环地址、临时目录和模拟导回结果。测试不会操作真实达芬奇或剪映工程。定格快捷键的 `--fixture-only` 仅覆盖隔离方案，实际键位仍需结合本机启用的自定义方案核对。

构建参数 `--explorer-runtime` 只接受 v7.5.9 正式包的 `shell-extension` 文件集合。构建脚本逐项校验文件名、大小和 SHA-256。使用 `python tests/run_explorer_runtime.py (Join-Path $bundle 'shell-extension')` 可检查缺失、被改动、目录重叠和原有产物保护。采用已有组件不会安装扩展或新建签名证书。发布前请另行确认操作范围、版本号和本机集成验证结果。
