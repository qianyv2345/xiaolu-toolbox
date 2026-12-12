# 小鹿的妙妙工具箱

面向短剧与影视后期剪辑的 Windows 桌面效率工具箱。把达芬奇批量操作、星酱声幕联动、高质量录屏、剪映批量字幕与文件整理集中在一个界面里，支持五套主题与关闭窗口托盘驻留。

## 核心功能

- **达芬奇工具箱**（需 Resolve Studio）：时间线批量改名／复制、按拆集表处理、轨道开关分组、批量渲染（含分轨 WAV）、批量导出（DRT／SRT／素材）、素材上轨、当前帧接片尾及多目录自动同步。
- **星酱联动**：与星酱声幕同步当前达芬奇项目，连接时自动检测并补装「`星酱横屏`」「`星酱竖屏`」渲染预设，仅在对应预设渲染完成时自动推送或拉起星酱并匹配 16:9 / 9:16 比例；支持将导出的字幕与音频导回指定素材箱，可在设置中指定星酱声幕程序路径（留空自动检测）。
- **高质量录屏**：支持整个显示器、指定窗口与框选区域录制，支持系统声音／指定应用独立音频与麦克风采集、GPU 硬件加速及悬浮窗控制。
- **剪映字幕批处理**（试验功能）：自动配对素材与文稿，批处理导出同名 SRT 字幕。默认保持剪映前台，按 Esc 停止；可选“识别时可切出”（仅识别／匹配等待可后台，勿最小化或锁屏）。[后台方案与边界](docs/JIANYING_BACKGROUND.md)
- **文件工具与导入快捷键**：按编号范围或自定义列表批量新建文件夹；设置中可启用资源管理器“添加到达芬奇”菜单与全局导入快捷键。
- **窗口管理**支持置顶多个参考窗口、按鼠标指向选窗、调整透明度、跨屏移动和从托盘隐藏或恢复。首次使用请在侧栏「窗口管理」启用。[窗口管理使用说明](docs/窗口管理.md)

## 当前版本与下载

当前 Windows 桌面版为 **v7.0.1**（`7.0.1.0`）。本版以 v6.9.4 为基线，沿用五套经典主题和原有切页动画。完整包包含录屏组件和剪映的 v6、v5 两套离线 OCR 模型。

- 「分集时长」可按轨道或片段颜色统计，导出逐集时长、区间明细和镜头分类 Excel。对单条成片可在副本上探测场景切点，然后读取人工标色。
- 「一键交付」可以只选一集和一种交付内容，也可以交到两个地址。AI 标记位于「素材上轨」窗口。确认覆盖同名成片后，工具箱在新片渲染成功时替换原片。
- 剪映优先用 PP-OCRv6，同一目标连续两次读不清时用 v5 复核一次，再回到 v6。进度区可以重试当前步骤。目录选择器支持共享目录和映射盘。

桌面版启动时检查 GitHub 正式发行版，运行期间每 6 小时再查一次。也可以打开「设置 → 检查更新」。公开仓库支持直接查询，发现新版后可以从提示打开发布页下载。

原 Helios 下载、顺场表管理和浏览器扩展统一在 [Helios 扩展](https://github.com/qianyv2345/helios-extension) 发布。

- **文件夹同步操作反馈**（v6.6.6）：启动、立即同步和停止时即时显示状态，后台确认前禁止重复提交。
- **保留跟随时间线的渲染预设**（v6.6.5）：识别达芬奇预设的「时间线分辨率」设置，跟随横竖屏时间线尺寸，仅对固定自定义预设显式写入宽高。
- **达芬奇 21 批量渲染修复**（v6.6.4）：切换时间线后显式应用预设中的自定义宽高，逐项核对入队尺寸，发现偏差时暂停自动渲染。包含本地 v6.6.3「更新版」已有的桌面界面更新。
- **全链路性能优化与稳定性加固**（v6.6.3）：优化达芬奇连接层 JSON／目录枚举／单轮批处理／复制脚本长路径与节流写入、剪映 `LockBits` 截图／OCR 无变化跳写及状态等待、OBS／录屏回调锁分离与 JPEG 预览传输，以及桌面端 DPI 缩放、悬停时钟动效、强调色对比、表格单次绘制、线程锁拆解及随包 Helios **v1.6.2** 扩展。
- **文件选择与片尾淡变修复**（v6.6.2）：文件和文件夹选择器从可用的本机目录打开，避免自动探测离线 NAS 导致窗口卡住。片尾校验识别属于本次模板音效的淡变转场，继续检查意外新增的音频素材。
- **星酱预设自动安装与限定预设联动**：内置「`星酱横屏`」「`星酱竖屏`」两个达芬奇渲染预设 XML，连接或切换达芬奇项目时自动检测缺失并静默安装；渲染完成仅对「`星酱横屏`」「`星酱竖屏`」且开启「渲染后自动推给星酱」时自动推送粗剪或拉起星酱（精确传入该任务输出文件，音频与其他预设渲染不再误拉起）。
- **片尾定格自动套用模板与自定义音效轨道**（v6.6）：在「当前帧接片尾」中支持选择项目内模板时间线、识别参考基准点与音效提前帧数（保留调整片段、关键帧、变速与剪辑音量），自动将任意视频轨的定格画面落位到目标视频轨，并支持自动专用音轨 `END_SFX`、指定编号或按名称匹配目标音轨，且支持「全自动片尾」与「已有模板仅补静帧」双模式。
- 延续 **v6.5.1** 精简五套界面主题（`曜石黑`、`纯净白`、`雾霭蓝`、`浅樱粉`、`浅薄荷`）、v6.5.0 达芬奇顶部工具栏分层与全模块响应式布局、交付前防呆确认弹窗。

[下载 Windows x64 完整包 v7.0.1](https://github.com/qianyv2345/xiaolu-toolbox/releases/download/v7.0.1/xiaolu-toolbox-windows-v7.0.1.zip) · [发行说明与 SHA-256 校验文件](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v7.0.1) · [项目状态](docs/PROJECT_STATUS.md)

### 使用说明

- 解压整个文件夹，运行 `小鹿的妙妙工具箱.exe`，保留随包组件（`jianying-runtime`、`shell-extension`）。个人设置自动保留；关闭窗口会隐藏到托盘继续运行，右键托盘可退出。
- 从 v6.4.38 及以前升级请先从托盘退出旧版一次；v6.4.39 起支持打开新版自动交接。
- **分轨 WAV**：使用已保存的“音频”预设（关闭导出视频、Wave / Linear PCM / 48 kHz / 24 bit / 立体声主总线），先添加分轨任务，在达芬奇完成渲染后再点“整理文件名”；整理完成前保留队列任务，遇到文件占用或目标已存在时跳过不覆盖。[分轨使用说明](docs/AUDIO_STEMS.md)
- 达芬奇内插件保留 **v5.7**，可从历史 Releases 下载。

更多专题说明：[当前帧接片尾与快捷键](docs/FREEZE_FRAME_AND_SHORTCUTS.md) · [拆集表改名和复制](docs/EPISODE_SPLIT.md) · [素材上轨](docs/MEDIA_IMPORT_AND_OVERLAY.md) · [版本交接说明](docs/VERSION_HANDOFF.md)。

## 开发与构建

界面修改请先阅读 [UI 开发规范](docs/UI_SPEC.md)。

在 Windows x64 上使用 Python 3 和 .NET Framework 编译器构建。用 v7.0 完整包复用经过校验的运行库时，可在仓库根目录的 64 位 Windows PowerShell 中执行以下命令。首次构建会准备 Windows 资源管理器扩展所需的工具链。

```powershell
$bundle = Read-Host '请输入已解压的 v7.0 完整包文件夹路径'
$exe = (Get-Item -LiteralPath (Join-Path $bundle '小鹿的妙妙工具箱.exe')).FullName
$cache = New-Item -ItemType Directory -Force -Path 'work/obs-payload'
$payload = Join-Path $cache.FullName 'obs-payload-slim.zip'
if (-not (Test-Path -LiteralPath $payload)) {
    $stream = [Reflection.Assembly]::LoadFile($exe).GetManifestResourceStream('Payload.obs.zip')
    try {
        $outFile = [IO.File]::Open($payload, [IO.FileMode]::CreateNew)
        try { $stream.CopyTo($outFile) } finally { $outFile.Dispose() }
    } finally { $stream.Dispose() }
}
python build/build_desktop.py --jianying-runtime (Join-Path $bundle 'jianying-runtime')
```

默认生成 Windows 完整包和 ZIP，`--no-zip` 可跳过压缩。

`outputs/current`、`outputs/archive` 及运行库、`work` 目录不随 Git 提交；源码位于 `src` 与 `plugins`。详见[项目状态](docs/PROJECT_STATUS.md)与[分支安排](docs/BRANCHES.md)。
