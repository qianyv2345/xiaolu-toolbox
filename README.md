# 小鹿的妙妙工具箱

一个整合达芬奇工具和录屏功能的 Windows 工具箱，支持七套主题与托盘常驻。

## 功能

- **达芬奇**：时间线管理、批量改名与复制、轨道管理、渲染与导出、文件夹同步。
- **录屏**：屏幕、窗口和区域录制，支持系统声音、麦克风、暂停、快捷键和悬浮控制；使用独立 OBS 后台，支持 NVIDIA GPU 或 CPU 编码。
- **剪映**：暂未实现。

## 下载与使用

从 [Releases](https://github.com/qianyv2345/xiaolu-toolbox/releases) 下载，解压后运行 `小鹿的妙妙工具箱.exe`。使用达芬奇功能需要先打开 Resolve Studio 项目。

最小化保留在任务栏，关闭窗口后隐藏到托盘，从托盘菜单退出。切换版本前请先退出旧版。

达芬奇插件保留 v5.7，解压对应安装包后运行 `Install.cmd`。

## 开发

Windows 上使用 Python 3 构建：

```powershell
python build/build_desktop.py
```

界面位于 `src/desktop`，连接模块位于 `src/connectors`，达芬奇插件位于 `plugins/resolve`。

当前源码为 v6.2.21，安装包以 Releases 为准。开发进度和验证记录见 [项目状态](docs/PROJECT_STATUS.md)。
