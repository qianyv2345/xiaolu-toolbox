# 小鹿的妙妙工具箱

独立 Windows EXE 是后续开发的主入口。达芬奇插件 v5.7 保留原样，源码位于 `plugins/resolve`。已发布版剪映仍为占位入口；剪映试验分支已接入本地 OCR、Windows 窗口控制和字幕批处理执行器，实际验证进度见 `docs/JIANYING_SUBTITLE_BATCH.md`。

当前源码、本地独立 EXE 和 Releases 最新版本均为 v6.1.6。左侧导航为首页、达芬奇模块、剪映、设置；达芬奇模块内分为时间线工具和文件夹同步，并集中提供连接与运行库选择。最小化保留任务栏窗口，关闭窗口后隐藏到托盘。

## 下载和使用

从 [Releases 版本发布](https://github.com/qianyv2345/xiaolu-toolbox/releases) 下载 ZIP：

- **独立 EXE v6.1.6**：解压后运行 `小鹿的妙妙工具箱.exe`；主界面可独立打开，达芬奇功能需要已启动的 Resolve Studio 项目。
- **达芬奇插件 v5.7**：解压整个 ZIP 后运行 `Install.cmd`，安装后从达芬奇“工作区 > 脚本 > Utility > 小鹿的妙妙工具箱”打开。

切换版本前，请先从托盘退出旧版 EXE。独立版和插件可分别使用；同一项目请勿同时开启相同的自动同步任务。

## 源码

```text
src/desktop/                 Windows Forms 独立界面、配置、托盘和连接客户端
src/connectors/resolve/      无界面的达芬奇连接进程、复用的功能核心与复制组件
src/connectors/jianying/     剪映字幕配对、本地 OCR、窗口控制、SRT 校验与串行执行器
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

剪映试验包单独构建，不替换已发布的稳定包。先将已校验的模型、字典、manifest.json及许可证放在 `outputs/ocr-models/PP-OCRv5-mobile`；模型二进制不提交到源码仓库：

```powershell
python build/prepare_jianying_runtime.py
python build/build_desktop.py --jianying
```

试验包包含便携 Python、RapidOCR、ONNX Runtime 和 PP-OCRv5 中文轻量模型。保留 EXE 旁完整的 `jianying-runtime` 目录；不需要用户另装 Python，不使用 GPT 识别界面。字幕识别/文稿匹配仍由剪映执行。运行时占用前台鼠标键盘，Esc 或“停止”中止；遇到焦点丢失、未知弹窗或校验失败会暂停。

使用 Windows 自带的 .NET Framework C# 编译器，无需安装 .NET SDK。产物是包含图标、Lua 连接模块和 PowerShell 素材复制组件的单个 EXE。

运行界面不需要达芬奇启动；使用达芬奇功能时需要 Resolve Studio 和本地脚本连接。连接模块会自动识别运行库，也可在设置中选择 `fuscript.exe`。

## 检查

- `--probe <json路径>`：只读检测真实达芬奇连接及项目目录。
- `--ui-smoke-test <输出目录>`：使用专用测试配置和模拟数据检查界面、主题、排序、勾选、改名/复制预览和托盘生命周期，不修改真实项目。
- `--live-ui-smoke-test <输出目录>`：只读加载真实项目并保存独立界面截图，不执行修改。
- `tests/bridge_spec.lua`：用模拟 Resolve 对象检查改名、复制、轨道、渲染、真实本地 SRT 文件写入及同步状态转换；媒体导入为模拟调用。
- `python tests/run_sync_recovery.py`：模拟连接代次变化，验证同步恢复、原绑定、跨项目隔离、手动停止、恢复失败和 EXE 生命周期。
- `python tests/run_jianying_subtitle.py`：模拟检查文稿配对、缺失/冲突、SRT 有效性、中止和失败停止；不操作真实剪映。当前剪映开发状态见 `docs/JIANYING_SUBTITLE_BATCH.md`。
- `python tests/run_jianying_automation.py`：离线检查 OCR 文本定位、添加按钮/导出复选框判断和快捷键解析，不发送桌面输入。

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
