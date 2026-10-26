# 小鹿的妙妙工具箱

一个整合达芬奇、录屏、剪映批量字幕和电脑文件工具的 Windows 工具箱，支持七套主题与托盘常驻。

## 功能

- **达芬奇**：时间线管理、批量改名与复制、轨道管理、渲染与导出、文件夹同步。
- **Helios**：配合视频下载扩展，在工具箱选择目录，按 `59\59-1-1-随机码.mp4` 自动保存视频，可衔接达芬奇文件夹同步。
- **录屏**：屏幕、窗口和区域录制，支持系统声音或指定应用声音、独立麦克风、暂停、快捷键和悬浮控制；使用独立 OBS 后台，支持 NVIDIA GPU 或 CPU 编码。
- **剪映（试验功能）**：素材与文稿配对、智能字幕识别或文稿匹配、串行导出同名 SRT；本地 OCR 定位界面，字幕处理由剪映完成。
- **文件工具**：批量新建电脑文件夹，支持 `1-3,6-8` 或 `1.2.3.6.7.8`、前后缀、补零和每行一个自定义名称。修改后自动刷新名称列表，勾选后创建；同名文件夹或文件跳过。

Helios浏览器插件统一为[Helios 功能扩展](plugins/helios-extension/README.md)，包含表格引用、分镜复制和视频下载；插件分支为 `codex/helios-extension`，原分支保留历史。

## 下载与使用

从 [Releases](https://github.com/qianyv2345/xiaolu-toolbox/releases) 下载。v6.4.7 使用4个分卷（`.001`～`.004`），同时下载两个 `Merge_` 文件，放在同一目录，双击 `.cmd` 合并并自动校验。解压生成的 ZIP 后运行 `小鹿的妙妙工具箱.exe`。使用达芬奇功能需要先打开 Resolve Studio 项目。

剪映需保留 EXE 旁完整的 `jianying-runtime` 目录，无需另装 Python。运行时剪映保持前台，程序会使用鼠标键盘；按 Esc 或“停止”中止。版本与布局验证范围见 [剪映验证记录](docs/JIANYING_SUBTITLE_BATCH.md)。

标题栏最小化按钮左侧的图钉用于窗口置顶，点亮时保持在其他普通窗口上方，再次点击取消，重启后记住选择。最小化保留在任务栏，关闭窗口后隐藏到托盘，从托盘菜单退出。切换版本前请先退出旧版。

达芬奇插件保留 v5.7，解压对应安装包后运行 `Install.cmd`。

## 开发

Windows 上使用 Python 3 构建，默认包含 OBS 与剪映 OCR：

```powershell
python build/build_desktop.py
```

首次准备剪映运行库：将已校验的模型、字典、`manifest.json` 和许可证放入 `outputs/ocr-models/PP-OCRv5-mobile`，再运行 `python build/prepare_jianying_runtime.py`。已有完整运行库可用 `--jianying-runtime <目录>` 复用。

`--output <目录>` 指定独立输出位置，`--no-zip` 跳过压缩；`--without-jianying` 仅保留剪映扫描预览，`--without-recording` 排除录屏模块，供开发回归检查。

界面位于 `src/desktop`，连接模块位于 `src/connectors`，达芬奇插件位于 `plugins/resolve`。

当前版本 [v6.4.7](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.4.7) 已发布：素材库改为局部放大识别，修复第三张素材文件名漏识别导致暂停，悬停后再次核对文件名。保留删除后等待确认、导出勾选框修复、同名标题、文稿粘贴回读、步骤进度、Helios 和达芬奇同步。Helios 使用说明见 [Helios 功能扩展](plugins/helios-extension/README.md)，两个插件各有独立维护分支，见 [分支安排](docs/BRANCHES.md)。开发进度和验证记录见 [项目状态](docs/PROJECT_STATUS.md)。

渲染配置按项目记住预设、输出目录和勾选状态。“添加任务”后会再次显示时间线、预设、输出目录和总任务数，可双击目录重新选择并保存，也可返回修改；勾选“添加完成后自动开始渲染”后，全部任务成功加入并确认存在时，只启动本次新增任务。自动开始选项按项目保存，每次仍需确认；失败或待确认的任务不会触发自动渲染。

仅录 QQ 音乐等应用：先打开应用，在录屏页将“声音来源”设为“指定应用声音”，点击“刷新声音”并选择“声音应用”；麦克风选择“不录制”即可只收目标应用的声音。画面采集目标可独立选择。应用需保留可枚举的窗口，可以最小化；隐藏到应用自己的托盘后若列表中不可用，请恢复窗口再选择。应用及其子进程按应用采集，同一浏览器内的不同标签页不作为独立声音目标。
当前Helios源码集中于plugins/helios-extension/modules，旧独立插件已归档至archive/helios-standalone/2026-10-26；只构建一个合并安装包。
