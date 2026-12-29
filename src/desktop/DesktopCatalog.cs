using System;
using System.Collections.Generic;
using System.Linq;

namespace Xiaolu.Desktop {
    // Registration order defines sidebar, keyboard and home order. A module
    // with no description is available in navigation but has no home tile.
    internal sealed class DesktopModule {
        internal readonly string Name, Icon, Title, Description, Keywords;
        internal readonly Action Build;

        internal DesktopModule(string name, string icon, Action build, string title,
            string description = "", string keywords = "") {
            Name = name;
            Icon = icon;
            Build = build;
            Title = title;
            Description = description;
            Keywords = keywords;
        }
    }

    internal sealed class ToolDestination {
        internal readonly string Title, Section;
        internal readonly Action Open;
        readonly string words;

        internal ToolDestination(string title, string section, string keywords, Action open) {
            Title = title;
            Section = section;
            words = title + " " + section + " " + keywords;
            Open = open;
        }

        internal static IEnumerable<ToolDestination> Find(IEnumerable<ToolDestination> tools, string query) {
            string text = (query ?? "").Trim();
            if (text.Length == 0) return tools;
            var terms = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return tools.Where(t => terms.All(term => t.words.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(t => t.Title.Equals(text, StringComparison.OrdinalIgnoreCase) ? 0 :
                    t.Title.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 :
                    t.Title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 3)
                .ThenByDescending(t => terms.Count(term => t.Title.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
        }
    }

    internal sealed partial class MainForm {
        readonly List<DesktopModule> modules = new List<DesktopModule>();
        readonly List<ToolDestination> tools = new List<ToolDestination>();

        void BuildWorkspace() {
            modules.Add(new DesktopModule("首页", Icons.Home, BuildHome, "工作台", "", "首页 模块"));
            modules.Add(new DesktopModule("达芬奇", Icons.Video, BuildResolveWorkspace, "达芬奇工具箱",
                "管理时间线与素材，批量渲染、导出和交付。", "DaVinci Resolve"));
            if (RecordingBuild)
                modules.Add(new DesktopModule("录屏", Icons.Record, BuildRecording, "高质量录屏",
                    "录制屏幕、窗口或区域，单独采集应用声音。", "OBS 录制 麦克风 编码 声音 画面"));
            modules.Add(new DesktopModule("剪映", Icons.Cut, BuildJianying, "剪映批量字幕",
                "配对视频与文稿，识别语音并导出 SRT 字幕。", "字幕 文稿 OCR SRT 识别"));
            modules.Add(new DesktopModule("文件工具", Icons.Folder, BuildFileTools, "文件工具",
                "按编号范围或自定义名称，批量新建文件夹。", "目录 命名 批量创建 文件夹"));
            modules.Add(new DesktopModule("窗口管理", Icons.Screen, BuildWindowManagement, "窗口管理",
                "置顶参考窗口，调整透明度或移动到其他显示器。", "多屏 全局快捷键 规则"));
            modules.Add(new DesktopModule("设置", Icons.Settings, BuildSettings, "设置", "",
                "主题 外观 日志 更新 右键菜单 导入快捷键 配置 星酱路径"));

            BuildShell();
            foreach (var module in modules) {
                module.Build();
                if (!pages.ContainsKey(module.Name))
                    throw new InvalidOperationException("模块未创建页面：" + module.Name);
                var item = module;
                tools.Add(new ToolDestination(item.Title, item.Name, item.Description + " " + item.Keywords,
                    () => Navigate(item.Name)));
            }
            RegisterResolveTools();
            InitializeImportHotkey();
            InitializeFreezeHotkey();
            SelectResolveView("时间线");
            Navigate("首页");
            ApplyTheme();
        }

        void BuildResolveWorkspace() {
            BuildResolveModule();
            BuildTimelines();
            BuildSync();
            BuildXingJiangSync();
        }

        // Search opens the same pages and dialogs as the normal toolbar.
        // Submitting a search never submits a batch, connects or starts recording.
        void RegisterResolveTools() {
            AddResolveTool("时间线工具", "搜索 筛选 勾选", null);
            AddResolveTool("文件夹同步", "监控 自动同步 目录", null, "文件夹同步");
            AddResolveTool("星酱联动", "声幕 导回", null, "星酱联动");
            AddResolveTool("剧本对照", "剧本 悬浮窗 OCR 字幕 台词 专注 穿透", ShowScriptOverlay);
            AddResolveTool("全集台词预览", "剧本对照 全集预览 台词搜索 跟随 字幕 疑漏 待复核", ShowEpisodePreview);
            AddResolveTool("剧本预览", "完整剧本 剧本原文 场景 人物 动作 画面 对白 跟随播放 播放头", ShowScriptReader);
            AddResolveTool("核对本集", "剧本对照 字幕文字核对 字幕核对 全集核对 逐条核对 错词 缺词 待复核", ReviewCurrentScriptEpisode);
            AddResolveTool("时间线管理", "改名 重命名 复制 拆集表", OpenManagement);
            AddResolveTool("素材上轨", "AI 标记 SRT 叠加 视频 图片", OpenVideoOverlay);
            AddResolveTool("批量渲染", "分轨 WAV 预设 入队", OpenRender);
            AddResolveTool("批量导出", "DRT SRT 素材", OpenExport);
            AddResolveTool("一键交付", "打包 双地址 传输", OpenDelivery);
            AddResolveTool("轨道管理", "开关 分组", OpenTracks);
            AddResolveTool("音轨角色", "音频", OpenAudioRoles);
            AddResolveTool("分集时长", "统计 Excel 场景", OpenEpisodeDuration);
            AddResolveTool("当前帧接片尾", "定格 静帧 模板 音效", OpenFreezeFrame);
            AddResolveTool("无余帧转场", "切点", OpenCutHandles);
            AddResolveTool("时间线质检", "检查 QC", OpenTimelineQuality);
            AddResolveTool("查找媒体池素材", "素材箱", OpenMediaBin);
            AddResolveTool("任务记录", "历史 复查", OpenTaskHistory);
            AddResolveTool("选择运行库", "fuscript 安装目录", ChooseRuntime);
            tools.Add(new ToolDestination("音乐／音效目录", "设置", "达芬奇 素材 BGM 导入", () => {
                Navigate("设置");
                content.Finish();
                importTargetsButton.Focus();
            }));
        }

        void AddResolveTool(string title, string keywords, Action open, string view = "时间线") {
            tools.Add(new ToolDestination(title, "达芬奇", keywords + " Resolve DaVinci", () => {
                Navigate("达芬奇");
                SelectResolveView(view);
                if (open != null) {
                    content.Finish();
                    resolveContent.Finish();
                    open();
                }
            }));
        }
    }
}
