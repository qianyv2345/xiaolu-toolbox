# 小鹿的妙妙工具箱

Windows 工具箱，整合达芬奇、Helios、录屏、剪映字幕批处理和文件工具，支持七套主题。

## 下载与使用

[下载最新版本 v6.4.12](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v6.4.12)。解压后运行 `小鹿的妙妙工具箱.exe`，保留随包运行库。升级前先从托盘退出旧版；关闭窗口会继续在托盘运行。

- 达芬奇：时间线、素材、渲染导出和文件夹同步，需要 Resolve Studio。
- Helios：随包 **Helios 功能扩展 v1.0.2**，包含素材引用、分镜复制、视频下载。浏览器加载扩展，停用旧的三个插件并刷新网页，再连接工具箱。[插件说明](plugins/helios-extension/README.md)
- 录屏：屏幕、窗口、区域及系统/应用声音。
- 剪映字幕批处理为试验功能，运行时保持剪映前台，按 Esc 停止。
- 文件工具：批量新建目录；设置中可启用资源管理器素材导入菜单和快捷键。

达芬奇内插件保留 v5.7，可从历史 Releases 下载。

## 开发

Windows + Python 3，构建：`python build/build_desktop.py`；仅构建扩展：`python build/build_helios_extension.py`。

当前包放在 `outputs/current`，旧包放在 `outputs/archive`；运行库和模型保留在 `outputs` 对应目录。源码为 `src`、`plugins`，旧独立插件在 `archive`。详见[项目状态](docs/PROJECT_STATUS.md)和[分支安排](docs/BRANCHES.md)。
