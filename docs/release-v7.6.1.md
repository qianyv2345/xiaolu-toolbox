**修复部分 Windows 电脑首次检查更新时无法连接 GitHub 的问题。** 工具箱启动后即可获取最新正式版信息，无需再点一次「检查更新」。

当 .NET Framework 沿用旧协议设置时，工具箱会在创建请求前启用 TLS 1.2。由 Windows 自动选择协议的电脑继续使用系统默认设置。

工具箱仍会在启动时和运行期间每 6 小时检查一次正式版。你也可以随时打开「设置 → 检查更新」。

## 从旧版升级

如果旧版没有提示更新，可直接下载本页的 `xiaolu-toolbox-windows-v7.6.1.zip`，同页的 `SHA256SUMS.txt` 可用于核对文件。

1. 保存正在进行的录屏，等批量任务完成后，从托盘退出旧版。
2. 将完整包解压到新目录，保留 `jianying-runtime` 和 `shell-extension`。
3. 运行 `小鹿的妙妙工具箱.exe`。个人设置和剧本绑定会保留。

本版包含 [v7.6.0 的工作台、剧本对照和字幕核对优化](https://github.com/qianyv2345/xiaolu-toolbox/releases/tag/v7.6.0)。仅更新 Windows x64 独立版，达芬奇内插件仍为 v5.7，无需重新安装。
