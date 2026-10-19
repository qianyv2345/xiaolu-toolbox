# 小鹿的妙妙工具箱

独立 Windows EXE 是后续开发的主入口。达芬奇插件 v5.7 保留原样，源码位于 `plugins/resolve`。剪映当前只有入口，尚未接入。

本地主支已合入轻量录屏，当前发布版本为 [v6.2.13](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.2.13)。左侧导航为首页、达芬奇、录屏、剪映、设置；达芬奇模块内分为时间线工具和文件夹同步，并集中提供连接与运行库选择。最小化保留任务栏窗口，关闭窗口后隐藏到托盘。

## 下载和使用

从 [Releases 版本发布](https://github.com/qianyv2345/xiaolu-toolbox/releases) 下载 ZIP：

- **独立 EXE v6.2.13**：解压后运行 `小鹿的妙妙工具箱.exe`；主界面可独立打开，达芬奇功能需要已启动的 Resolve Studio 项目。
- **达芬奇插件 v5.7**：解压整个 ZIP 后运行 `Install.cmd`，安装后从达芬奇“工作区 > 脚本 > Utility > 小鹿的妙妙工具箱”打开。

切换版本前，请先从托盘退出旧版 EXE。独立版和插件可分别使用；同一项目请勿同时开启相同的自动同步任务。

## 源码

```text
src/desktop/                 Windows Forms 独立界面、配置、托盘和连接客户端
src/connectors/recording/    独立 MTA 录屏后台及 ScreenRecorderLib 配置
src/connectors/resolve/      无界面的达芬奇连接进程、复用的功能核心与复制组件
plugins/resolve/            保留的达芬奇插件 v5.7、安装脚本和说明
assets/                     程序图标
build/build_desktop.py       从源码构建并打包独立 EXE
tests/                      数据协议与后台操作测试
outputs/                    本地生成的发布包（不提交）
work/                       本地测试夹具与检查结果（不提交）
```

界面进程不加载 Resolve UIManager。独立 EXE 管理窗口和定时器，通过隐藏的 `fuscript.exe` 子进程，以逐行 JSON 传递请求、进度与结果。请求只作为数据解码，不执行请求内代码。所有修改都核对项目唯一标识，并重新定位时间线/媒体池目录。

输入控件使用统一圆角外框，保持原生编辑、键盘和下拉列表行为。设置说明按完整多行布局显示。目录入口先规范化 Windows 路径并验证目录存在，再由 Shell 直接打开。标题栏使用 [Windows DWM 配色接口](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute)，系统不支持时保留默认标题栏。

所有表格由统一 `RoundedGrid` 提供圆角外框；下拉框闭合状态与原生展开列表均裁切成圆角，保留原生选择行为。展开列表窗口通过 [COMBOBOXINFO](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-comboboxinfo) 定位，区域句柄在设置成功后交由 Windows 管理。

同步保留源文件夹层级和名称，导入新增素材；修改文件只报告，不替换已有素材；删除源文件不会删除媒体池条目。每个项目的同步会话独立，切换时暂停，返回后恢复，手动停止保持停止。本次 EXE 运行期间，连接后台重建后会核对原项目唯一标识、源目录和目标文件夹，再恢复已开启的任务；目标失效或明确同步错误需检查后手动启动。退出并重新启动 EXE 后，同步仍需手动开启。

普通达芬奇接口报错不会直接结束连接进程；后台检查允许等待 120 秒，超时才重连。日志记录请求类型、耗时、超时、后台启动/退出/重置和同步恢复结果，以便追查中断原因。

## 构建

Windows 上使用 Python 3 运行：

```powershell
python build/build_desktop.py
python build/build_resolve_plugin.py
```

使用 Windows 自带的 .NET Framework C# 编译器，无需安装 .NET SDK。产物是包含图标、Lua 连接模块和 PowerShell 素材复制组件的单个 EXE。

运行界面不需要达芬奇启动；使用达芬奇功能时需要 Resolve Studio 和本地脚本连接。连接模块会自动识别运行库，也可在设置中选择 `fuscript.exe`。

## 检查

- `--probe <json路径>`：只读检测真实达芬奇连接及项目目录。
- `--ui-smoke-test <输出目录>`：使用专用测试配置和模拟数据检查界面、主题、排序、勾选、改名/复制预览和托盘生命周期，不修改真实项目。
- `--live-ui-smoke-test <输出目录>`：只读加载真实项目并保存独立界面截图，不执行修改。
- `tests/bridge_spec.lua`：用模拟 Resolve 对象检查改名、复制、轨道、渲染、真实本地 SRT 文件写入及同步状态转换；媒体导入为模拟调用。
- `python tests/run_sync_recovery.py`：模拟连接代次变化，验证同步恢复、原绑定、跨项目隔离、手动停止、恢复失败和 EXE 生命周期。

后续剪映连接应放在 `src/connectors/jianying`，保持与达芬奇 API、项目对象和目录绑定隔离。


## 版本管理

`main` 保存可继续开发的代码。新功能使用临时功能分支，完成后合并回 `main`；EXE、达芬奇与后续剪映模块按目录管理，不按产品长期分成互不合并的分支。编译产物放到 Releases，不放入源码提交。

仓库不包含日志、用户设置、同步记录、真实项目快照、测试截图或历史安装包。当前尚未指定开源许可证；仓库私有性与使用授权分别管理。


后台回归测试（PowerShell，从仓库根目录执行）：

```powershell
# 非标准安装目录时指定 Lua 运行库；常规安装会自动查找。
$env:RESOLVE_LUA_DLL = '你的达芬奇安装目录\lua5.1.dll'
python tests/create_sync_fixture.py
$env:SYNC_TEST_ROOT = (Get-Content work/sync-fixture-path.txt -Raw).Trim()
$env:XIAOLU_PAYLOAD = (Resolve-Path src/connectors/resolve).Path
python tests/run_lua.py tests/bridge_spec.lua
```

## 轻量录屏 v6.2.3（本地试验）

工作区 `D:\2233bf\小鹿工具箱-轻量录屏`，分支 `codex/screenrecorder-recording`，从主支同步诊断基线 `3bfd84d` 建立，仅恢复 `8fe8130` 中的 ScreenRecorderLib 录屏模块。OBS 工作区及其未提交改动完整保留，不带入剪映开发，不改动插件。

构建：`python build/build_desktop.py --recording`，调试时可加 `--no-zip` 或 `--output <目录>`。依赖固定官方 NuGet ScreenRecorderLib 7.0.1，下载包及 DLL 校验信息放在运行库清单，保留其 MIT 许可证；不改变本仓库授权。

录制目标包含整个显示器、指定窗口及相对所选屏幕的区域。分辨率可选原始/720p/1080p/1440p/2160p，短边对应档位并保持比例、限制最长边 4096、使用偶数像素；窗口实际尺寸由录屏库计算。视频目标码率 4/8/12/20/30 Mbps，在编码器设置中传入；内容简单时实际文件码率可以更低。系统声音和麦克风独立下拉选择不录制、默认或具体设备；保存设备 ID，设备失效后关闭该路，不擅自换用另一设备。

软件 H.264 在独立 MTA 后台运行，保留暂停/继续、快捷键、关闭隐藏及托盘退出先保存。录制时设置锁定。预览单个请求/帧在途，录制中由原生后台返回缩略帧；待机轻量桌面预览不会启动编码器，窗口待机预览显示桌面上的区域，可能包含遮挡。全屏缩略预览框选映射回真实屏幕尺寸。隐藏/最小化/离开录屏页后暂停预览工作，继续录制。

自检：`python tests/run_recording.py --exe <试验EXE> --decode`，可用 PyAV 完整解码生成录像，验证两档输出、帧率、暂停时长及系统声音非静音。测试使用独立设置、动画窗口及输出目录，不连接达芬奇。`--recording-workbench <目录>` 可打开带托盘的独立试用窗口，不连接达芬奇。

## 本地主支 v6.2.4（未发布）

轻量录屏已从 `codex/screenrecorder-recording` 合入本地主支（`c9d82d4`）。后续修改在日常主目录 `D:\2233bf\小鹿的妙妙工具箱` 继续；OBS 与剪映工作区保留。默认 `python build/build_desktop.py` 即包含录屏，回归检查可用 `--without-recording`。

- 左侧“达芬奇模块”改名“达芬奇”。
- 文件夹同步的“选择源文件夹”打开管理列表，可添加多个目录（原生选择框 Ctrl/Shift 多选）、移除选中和清空。目录共用所选媒体池父文件夹，每个源保留自身名称/层级和独立日志，后台轮流检查；停止、切换项目、重连恢复覆盖整个集合。兼容旧单目录设置。重复路径去重；互相包含、同名根目录和不存在的源会在导入前拒绝；所有记录锁取得后才开始处理。
- 录屏增加“显示预览”，录制中也可切换，关闭后清空画面并暂停预览采集，录制继续。选项保存在录屏设置中。
- 录像名为 `2026-10-19 14-30.mp4`；窗口录制为 `窗口名 2026-10-19 14-30.mp4`。窗口名中的非法字符转为下划线，超长标题截短。同分钟重名追加 ` (2)`、` (3)`；通过独占创建临时占位锁避免同时选择相同名称，保存完成后移除锁，不覆盖已有录像。Windows 不允许文件名含 `/` 或 `:`，因此使用连字符格式。
- `python tests/run_update.py` 验证多目录设置、校验与并发文件名保留；同步模拟仍使用 `tests/run_lua.py tests/bridge_spec.lua` 和 `tests/run_sync_recovery.py`。

- 录屏“快捷键设置”可自定义开始/停止及暂停/继续组合，支持不设置与恢复默认。编辑时暂停旧键响应；重复组合或系统/其他程序占用时拒绝新设置并保留旧值。默认 Ctrl+Shift+F9、Ctrl+Shift+F10。
- 软件编码 60 FPS 在暂停恢复样本中仍有不稳定情况；严格解码检查保留 60 FPS 断言。`tests/run_recording.py --decode --report-variable-fps` 会完成其余全部解码检查并明确报告帧率偏差，不视作稳定 60 FPS 通过。

### 录屏悬浮控件 v6.2.13

默认使用悬浮球：点击中心圆点开始录制，约 200 毫秒动画展开为计时胶囊；点击胶囊里的方形结束按钮停止并保存，完成后收回球。点击球的外圈、胶囊的外圈或计时文字只展开完整面板，不改变录制状态。内侧按钮严格对应实际绘制的圆形/方形范围，按下与松开必须位于同一个区域，跨区域松开不执行操作。准备与保存期间不重复响应录制操作。按住移动超过约 4 像素即可拖动，无需长按等待；拖动或长时间按住不动不会触发录制；拖动范围限制在显示器工作区。

右键菜单提供打开工具箱、切换完整面板、暂停/继续、结束保存、75%/100%/125%/150% 大小、隐藏、日志和退出。完整面板保留独立操作按钮并增加“收起”。大小及球/面板偏好重启保留；自动显示和手动开关沿用录屏页设置。隐藏悬浮控件继续录制，退出工具箱先完成保存。
