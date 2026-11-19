# 小鹿的妙妙工具箱

Windows 工具箱，整合达芬奇、Helios、录屏、剪映字幕批处理和文件工具，支持七套主题。

当前源码版本 **v6.5.0**：优化达芬奇模块顶部栏与时间线筛选、多页响应式布局、图标按钮居中排版、紧凑状态徽章与滚动条横向拖动命中区，整合星酱声幕联动与设置程序路径入口，修复回导素材箱 `folderId` 匹配和连接状态显示问题。最近一次 GitHub Releases 发行包为 **v6.4.49**，历史变更和验证范围见[项目状态](docs/PROJECT_STATUS.md)。

## 下载与使用

[下载最近发行包 v6.4.49](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.4.49)（或按开发步骤构建 `v6.5.0`，本地最新验证目录为 `outputs/current/小鹿的妙妙工具箱_独立EXE_v6.5.0_更新版`）。解压整个文件夹，运行 `小鹿的妙妙工具箱.exe`，保留随包运行库。个人设置保留；从 v6.4.38 及以前升级，先从托盘退出旧版一次，此后支持新版自动交接。关闭窗口会继续在托盘运行。

分轨 WAV 使用保存好的“音频”预设，先添加分轨任务，到达芬奇完成渲染，再回工具箱点“整理文件名”。整理完成前保留队列任务；只处理确认完成的文件，占用或目标已存在时跳过、不覆盖。[分轨使用说明](docs/AUDIO_STEMS.md)。

- 达芬奇：时间线、素材、渲染导出和文件夹同步，需要 Resolve Studio。
- Helios：v6.4.49 随包扩展为 **v1.6.0**。包含素材上传、素材引用、分镜复制、视频下载、图片资产导出和顺场表备份；v1.6.0 另支持跨集引用复制与逐项选择。浏览器加载扩展，停用旧的三个插件并刷新网页，再连接工具箱。已有顺场表先在原扩展目录覆盖更新并同步备份，再切换固定目录。[插件说明](plugins/helios-extension/README.md)
- 录屏：屏幕、窗口、区域及系统/应用声音。
- 剪映字幕批处理为试验功能，默认运行时保持剪映前台，按 Esc 停止。可选“识别时可切出”：仅识别/匹配等待可后台，不能最小化或锁屏，完成后切回剪映核对并继续；导入、输入、导出和清理仍需前台。[后台方案与边界](docs/JIANYING_BACKGROUND.md)
- 文件工具：批量新建目录；设置中可启用资源管理器素材导入菜单和快捷键。

达芬奇内插件保留 v5.7，可从历史 Releases 下载。

更多功能说明：[当前帧接片尾与快捷键](docs/FREEZE_FRAME_AND_SHORTCUTS.md) · [拆集表改名和复制](docs/EPISODE_SPLIT.md) · [素材上轨](docs/MEDIA_IMPORT_AND_OVERLAY.md)。

独立扩展 **Helios v1.6.0**：引用复制支持跨集，并可逐项选择人物穿搭、场景、道具和站位图；安装包位于 `outputs/current/helios-extension-1.6.0.zip`，也随 v6.4.49 整合包提供。[操作与验证范围](plugins/helios-extension/README.md)。已发布的历史包未替换。

本地修复版 **Helios v1.6.1**：保护尚未保存的列对应设置，避免自动刷新和备份同步覆盖；修正面板版本显示。独立包 `outputs/current/helios-extension-1.6.1.zip`，更新方式见[插件说明](plugins/helios-extension/README.md)。未替换 v6.4.49 整合包或历史 Release。

## 开发

界面修改先读 [UI 开发规范](docs/UI_SPEC.md)。

Windows + Python 3：`python build/build_desktop.py`；仅构建扩展：`python build/build_helios_extension.py`。完整 EXE 构建需要先准备 OBS 和剪映运行库，相关脚本在 `build`。

当前包在 `outputs/current`，旧包和清理备份在 `outputs/archive`，运行库在 `outputs`；这些目录不提交。源码在 `src`、`plugins`。详见[项目状态](docs/PROJECT_STATUS.md)和[分支安排](docs/BRANCHES.md)。
