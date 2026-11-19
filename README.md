# 小鹿的妙妙工具箱

面向短剧与影视后期剪辑的 Windows 桌面效率工具箱。把达芬奇批量操作、星酱声幕联动、Helios 扩展协同、高质量录屏、剪映批量字幕与文件整理集中在一个界面里，支持七套主题与关闭窗口托盘驻留。

## 核心功能

- **达芬奇工具箱**（需 Resolve Studio）：时间线批量改名／复制、按拆集表处理、轨道开关分组、批量渲染（含分轨 WAV）、批量导出（DRT／SRT／素材）、素材上轨、当前帧接片尾及多目录自动同步。
- **星酱联动**：与星酱声幕同步当前达芬奇项目，支持渲染完成后自动推送粗剪，并将导出的字幕与音频导回指定素材箱；可在设置中指定星酱声幕程序路径（留空自动检测）。
- **Helios 协同**（随包扩展 **v1.6.1**）：配套浏览器扩展提供素材上传、跨集引用复制、顺场表备份与视频自动下载入库；v1.6.1 保护未保存的列对应设置并修正面板版本显示。[插件说明](plugins/helios-extension/README.md)
- **高质量录屏**：支持整个显示器、指定窗口与框选区域录制，支持系统声音／指定应用独立音频与麦克风采集、GPU 硬件加速及悬浮窗控制。
- **剪映字幕批处理**（试验功能）：自动配对素材与文稿，批处理导出同名 SRT 字幕。默认保持剪映前台，按 Esc 停止；可选“识别时可切出”（仅识别／匹配等待可后台，勿最小化或锁屏）。[后台方案与边界](docs/JIANYING_BACKGROUND.md)
- **文件工具与导入快捷键**：按编号范围或自定义列表批量新建文件夹；设置中可启用资源管理器“添加到达芬奇”菜单与全局导入快捷键。

## 当前版本与下载

当前源码版本 **v6.5.0**：

- 优化达芬奇顶部工具栏分层（连接状态移至顶栏右侧紧凑 `StatusBadge`，左侧页签与右侧工具对齐并支持窄窗自动折行）。
- 优化全模块响应式布局与控件体验（筛选行／路径行按比例自适应、图标按钮居中排版、表头防截断、滚动条横向命中扩展到整条预留槽）。
- 整合星酱联动与设置页程序路径入口，修复 `import_to_bin` 匹配 `folderId` 及连接状态同步问题；更新随包 Helios 扩展至 **v1.6.1**。

最近一次 GitHub Releases 发行包为 **v6.4.49**：[下载完整 Windows 发行包 v6.4.49](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.4.49)（或按下方“开发”命令构建 `v6.5.0` 整合包，本地最新验证目录为 `outputs/current/小鹿的妙妙工具箱_独立EXE_v6.5.0_更新版`）。历史变更与验证范围见[项目状态](docs/PROJECT_STATUS.md)。

### 使用说明

- 解压整个文件夹，运行 `小鹿的妙妙工具箱.exe`，保留随包组件（`jianying-runtime`、`shell-extension`、`Helios功能扩展`）。个人设置自动保留；关闭窗口会隐藏到托盘继续运行，右键托盘可退出。
- 从 v6.4.38 及以前升级请先从托盘退出旧版一次；v6.4.39 起支持打开新版自动交接。
- **分轨 WAV**：使用已保存的“音频”预设（关闭导出视频、Wave / Linear PCM / 48 kHz / 24 bit / 立体声主总线），先添加分轨任务，在达芬奇完成渲染后再点“整理文件名”；整理完成前保留队列任务，遇到文件占用或目标已存在时跳过不覆盖。[分轨使用说明](docs/AUDIO_STEMS.md)
- **Helios 扩展**：在浏览器加载随包 `Helios功能扩展`（或独立包 `outputs/current/helios-extension-1.6.1.zip`），停用旧插件并刷新网页后再连接工具箱；已有顺场表建议先同步备份再切换扩展目录。
- 达芬奇内插件保留 **v5.7**，可从历史 Releases 下载。

更多专题说明：[当前帧接片尾与快捷键](docs/FREEZE_FRAME_AND_SHORTCUTS.md) · [拆集表改名和复制](docs/EPISODE_SPLIT.md) · [素材上轨](docs/MEDIA_IMPORT_AND_OVERLAY.md) · [版本交接说明](docs/VERSION_HANDOFF.md)。

## 开发与构建

界面修改请先阅读 [UI 开发规范](docs/UI_SPEC.md)。

- **构建完整桌面包**（Windows + Python 3）：`python build/build_desktop.py`（完整构建需先通过 `build/` 脚本准备 OBS 与剪映运行库；快速跳过打 ZIP 可加 `--no-zip`）。
- **仅构建 Helios 扩展**：`python build/build_helios_extension.py`。

`outputs/current`、`outputs/archive` 及运行库、`work` 目录不随 Git 提交；源码位于 `src` 与 `plugins`。详见[项目状态](docs/PROJECT_STATUS.md)与[分支安排](docs/BRANCHES.md)。
