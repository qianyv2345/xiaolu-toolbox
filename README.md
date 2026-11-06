# 小鹿的妙妙工具箱

Windows 工具箱，整合达芬奇、Helios、录屏、剪映字幕批处理和文件工具，支持七套主题。

当前版本 **v6.4.33**：素材上轨默认使用各集已有内容上方的第一条可用空轨道；同时添加时，视频在下、图片在上。保留 v6.4.32 的界面与发行包精简。历史变更及验证范围见[项目状态](docs/PROJECT_STATUS.md)。

## 下载与使用

[下载最新版本 v6.4.33](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.4.33)。解压后运行 `小鹿的妙妙工具箱.exe`，保留随包运行库。升级前先从托盘退出旧版；关闭窗口会继续在托盘运行。

- 达芬奇：时间线、素材、渲染导出和文件夹同步，需要 Resolve Studio。
- Helios：随包 **Helios 功能扩展 v1.5.0**，包含素材上传、素材引用、分镜复制、视频下载、图片资产导出和顺场表备份。浏览器加载扩展，停用旧的三个插件并刷新网页，再连接工具箱。已有顺场表先在原扩展目录覆盖更新并同步备份，再切换固定目录。[插件说明](plugins/helios-extension/README.md)
- 录屏：屏幕、窗口、区域及系统/应用声音。
- 剪映字幕批处理为试验功能，默认运行时保持剪映前台，按 Esc 停止。可选“识别时可切出”：仅识别/匹配等待可后台，不能最小化或锁屏，完成后切回剪映核对并继续；导入、输入、导出和清理仍需前台。[后台方案与边界](docs/JIANYING_BACKGROUND.md)
- 文件工具：批量新建目录；设置中可启用资源管理器素材导入菜单和快捷键。

达芬奇内插件保留 v5.7，可从历史 Releases 下载。

更多功能说明：[当前帧接片尾与快捷键](docs/FREEZE_FRAME_AND_SHORTCUTS.md) · [拆集表改名和复制](docs/EPISODE_SPLIT.md) · [素材上轨](docs/MEDIA_IMPORT_AND_OVERLAY.md)。

## 开发

界面修改先读 [UI 开发规范](docs/UI_SPEC.md)。

Windows + Python 3：`python build/build_desktop.py`；仅构建扩展：`python build/build_helios_extension.py`。完整 EXE 构建需要先准备 OBS 和剪映运行库，相关脚本在 `build`。

当前包在 `outputs/current`，旧包和清理备份在 `outputs/archive`，运行库在 `outputs`；这些目录不提交。源码在 `src`、`plugins`。详见[项目状态](docs/PROJECT_STATUS.md)和[分支安排](docs/BRANCHES.md)。
