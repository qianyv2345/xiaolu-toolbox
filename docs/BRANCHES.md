# 分支安排

- `main`：工具箱整合版与正式发布基线，保留可构建的源码和插件目录。
- `codex/helios-copy`：Helios 分镜复制插件，主要维护 `plugins/helios-copy` 及对应测试。
- `codex/helios-download`：Helios 视频下载插件，主要维护 `plugins/helios-download` 及对应测试；涉及桌面接收接口时同时核对工具箱兼容性。

两个插件分支从本次整合版基线建立。分支保存整个仓库；后续分别提交各自插件修改，验证后再按需要合回 `main`，不复制成两份独立仓库。

`outputs`、`work`、个人设置和测试材料不提交。EXE 与插件安装包放在 Releases，达芬奇插件保留 v5.7。其他已有分支继续保留。
