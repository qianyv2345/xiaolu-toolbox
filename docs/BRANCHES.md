# 分支安排

- `main`：工具箱整合版与正式发布基线。
- `codex/helios-extension`：统一的 **Helios 功能扩展** 插件分支，包含表格引用、分镜/引用复制、站位图上传与视频下载；涉及接收协议时同时维护工具箱Helios兼容层。
- `codex/helios-copy`、`codex/helios-download`：原插件历史分支，后续功能统一在 `codex/helios-extension` 维护，暂保留历史引用。

统一分支包含原两个插件分支的历史；旧分支没有独有待合并提交，不制造空合并。本次v6.4.12将统一扩展及已完成的工具箱兼容更新一起合入main发布。三个源模块已集中到plugins/helios-extension/modules，旧独立插件归档在archive/helios-standalone/2026-10-26；统一清单、界面和构建入口见 `plugins/helios-extension`、`build/build_helios_extension.py`。

`outputs`、`work`、个人设置和测试材料不提交。EXE和插件包作为本地交付或按明确发布请求上传Releases。达芬奇插件保留v5.7，其他已有分支保持原状。
