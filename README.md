# 小鹿的妙妙工具箱

独立 Windows EXE 是后续开发的主入口。达芬奇插件 v5.7 保留原样，源码位于 `plugins/resolve`。剪映当前只有入口，尚未接入。

当前源码及本地修复版为 v6.2.1（尚未发布，Releases 仍为 v6.1.5）。左侧导航为首页、达芬奇模块、录屏、剪映、设置；达芬奇模块内分为时间线工具和文件夹同步，并集中提供连接与运行库选择。录屏使用内置便携版 OBS，通过 obs-websocket 控制。最小化保留任务栏窗口，关闭窗口后隐藏到托盘。

## 下载和使用

从 [Releases 版本发布](https://github.com/qianyv2345/xiaolu-toolbox/releases) 下载 ZIP：

- **独立 EXE v6.1.5**：解压后运行 `小鹿的妙妙工具箱.exe`；主界面可独立打开，达芬奇功能需要已启动的 Resolve Studio 项目。
- **达芬奇插件 v5.7**：解压整个 ZIP 后运行 `Install.cmd`，安装后从达芬奇“工作区 > 脚本 > Utility > 小鹿的妙妙工具箱”打开。

切换版本前，请先从托盘退出旧版 EXE。独立版和插件可分别使用；同一项目请勿同时开启相同的自动同步任务。

## 源码

```text
src/desktop/                 Windows Forms 独立界面、配置、托盘和连接客户端
src/connectors/resolve/      无界面的达芬奇连接进程、复用的功能核心与复制组件
src/connectors/obs/          obs-websocket 协议客户端与内置便携版 OBS 的运行时管理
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

录屏模块把官方 OBS 便携包精简后内嵌在 EXE 里（去掉调试符号与浏览器源，压缩约 58MB、解压约 160MB），首次开始录制时解压到 `%LOCALAPPDATA%\XiaoluToolbox\obs\32.2.2`，使用独立便携配置 `config\obs-studio`，不读取也不修改用户自己安装的 OBS。启动时用随机本地端口与随机密码，通过 `--websocket_port`、`--websocket_password` 覆盖，并预置 `plugin_config\obs-websocket\config.json` 确保服务开启；不写 `global.ini`，让 OBS 自己完成首次初始化（否则会缺少默认场景集合，创建场景会卡住）。连接后自动准备「小鹿录屏」场景、显示器采集、窗口采集、系统声音与麦克风源。

采集方式有三种：整个显示器、指定窗口、屏幕区域。窗口模式列出当前可见窗口（标题与进程名），切换后画布与输出分辨率跟随窗口尺寸；区域模式按左/上/宽/高裁剪，可用「框选区域」在全屏半透明层上拖选。裁剪通过场景项的 cropLeft/cropTop/cropRight/cropBottom 加 1:1 尺寸实现，不会拉伸画面。系统声音与麦克风各自选择设备，第一项「不录制」即静音该路。格式统一为 mkv。

录屏页提供实时预览（每 3 秒抓一帧，录制中不抓），可直接在预览上拖出矩形作为录制区域，无需依赖全屏遮罩；`框选区域` 仍保留，遮罩覆盖整个虚拟桌面并带操作提示。工具启动后会在后台自动连接并拉起 OBS（约 1.2 秒后开始准备），不必等点击开始录制；`打开文件夹` 会定位到最近一次录制的文件。

普通达芬奇接口报错不会直接结束连接进程；后台检查允许等待 120 秒，超时才重连。日志记录请求类型、耗时、超时、后台启动/退出/重置和同步恢复结果，以便追查中断原因。

## 构建

Windows 上使用 Python 3 运行：

```powershell
python build/build_desktop.py
python build/build_resolve_plugin.py
```

使用 Windows 自带的 .NET Framework C# 编译器，无需安装 .NET SDK。产物是包含图标、Lua 连接模块和 PowerShell 素材复制组件的单个 EXE。

构建会读取 `work/obs-payload/OBS-Studio-32.2.2-Windows-x64.zip`（官方 Releases 的 Windows x64 便携包，约 179MB），首次构建时精简为 `obs-payload-slim.zip` 再内嵌。缺少该文件时构建会停止并提示下载位置；加 `--without-obs` 可以只构建不带录屏组件的调试版本。

运行界面不需要达芬奇启动；使用达芬奇功能时需要 Resolve Studio 和本地脚本连接。连接模块会自动识别运行库，也可在设置中选择 `fuscript.exe`。

## 检查

- `--probe <json路径>`：只读检测真实达芬奇连接及项目目录。
- `--ui-smoke-test <输出目录>`：使用专用测试配置和模拟数据检查界面、主题、排序、勾选、改名/复制预览和托盘生命周期，不修改真实项目。
- `--live-ui-smoke-test <输出目录>`：只读加载真实项目并保存独立界面截图，不执行修改。
- `--obs-selftest <json路径>`：解压内置组件、启动便携版 OBS、握手、准备场景并录制约 2 秒，输出各步骤耗时与文件大小。
- `--obs-ui-smoke-test <输出目录>`：从录屏页走完整流程（含真实录制），保存开始与停止后的界面截图。
- `--obs-probe <json路径> [端口] [密码]`：只对已运行的 obs-websocket 服务验证协议流程，不启动 OBS。
- `python tests/mock_obs_server.py [端口] [密码]`：模拟 obs-websocket 服务端，用于没有 OBS 的环境验证鉴权与请求响应。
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
