using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        readonly RoundedTrayMenu moreMenu = new RoundedTrayMenu();
        readonly List<ToolStripMenuItem> opacityItems = new List<ToolStripMenuItem>();
        readonly List<ToolStripMenuItem> fontItems = new List<ToolStripMenuItem>();
        ToolStripMenuItem modelV6Item, modelV5Item, pauseItem, showOcrItem, excludeCaptureItem,
            autoMatchItem, autoEpisodeItem, bilingualItem, focusModeItem, previewWindowItem, readerItem, clickThroughItem, epMenuRoot;

        static ToolStripMenuItem Command(RoundedTrayMenu menu, string text, EventHandler action) {
            var item = new ToolStripMenuItem(text, null, action);
            menu.Items.Add(item);
            return item;
        }

        static RoundedTrayMenu Submenu(RoundedTrayMenu parent, string title) {
            var child = new RoundedTrayMenu();
            parent.Items.Add(new ToolStripMenuItem(title) { DropDown = child });
            return child;
        }

        void BuildMoreMenu() {
            // The same menu serves the gear, body right-click and compact focus mode.
            previewWindowItem = Command(moreMenu, "全集台词预览", (s, e) => TogglePreviewWindow());
            readerItem = Command(moreMenu, "剧本预览", (s, e) => ToggleReader());
            Command(moreMenu, "核对本集字幕", (s, e) => ReviewSelectedEpisode());
            moreMenu.Items.Add(new ToolStripSeparator());

            var scripts = Submenu(moreMenu, "剧本与匹配");
            Command(scripts, "导入 / 更换剧本…", (s, e) => ImportUserScript());
            autoMatchItem = Command(scripts, "自动匹配剧本", async (s, e) => await TriggerAutoMatchAsync());
            Command(scripts, "设置剧本扫描目录…", (s, e) => ConfigureScriptSearchDirs());
            scripts.Items.Add(new ToolStripSeparator());
            autoEpisodeItem = Command(scripts, "根据时间线自动切集", (s, e) => ToggleAutoEpisodeByTimeline());

            epMenuRoot = new ToolStripMenuItem("集数筛选") { DropDown = new RoundedTrayMenu() };
            moreMenu.Items.Add(epMenuRoot);
            moreMenu.Items.Add(new ToolStripMenuItem("字幕来源") { DropDown = sourceMenu });
            Command(moreMenu, "框选字幕区域…", (s, e) => PickSubtitleRegion());
            var models = Submenu(moreMenu, "OCR 识别模型");
            modelV6Item = Command(models, "PP-OCRv6-small（默认）", (s, e) => SetOcrModel(6));
            modelV5Item = Command(models, "PP-OCRv5-mobile（备选）", (s, e) => SetOcrModel(5));
            pauseItem = Command(moreMenu, "暂停识别", (s, e) => TogglePaused());
            moreMenu.Items.Add(new ToolStripSeparator());

            focusModeItem = Command(moreMenu, "专注模式", (s, e) => SetFocusMode(!focusMode));
            focusModeItem.ToolTipText = "收起操作栏，只保留设置与关闭";
            bilingualItem = Command(moreMenu, "中英对照", (s, e) => SetBilingualMode(!bilingualMode));
            clickThroughItem = Command(moreMenu, "鼠标穿透", (s, e) => SetClickThrough(!clickThrough));

            var display = Submenu(moreMenu, "显示设置");
            var sizes = Submenu(display, "台词字号");
            var labels = new[] { "紧凑（10.5 pt）", "标准（12 pt）", "放大（14 pt）" };
            for (int i = 0; i < labels.Length; i++) {
                int chosen = i;
                fontItems.Add(Command(sizes, labels[i], (s, e) => SetFontSizeMode(chosen)));
            }
            var opacity = Submenu(display, "悬浮窗透明度");
            foreach (int pct in new[] { 95, 90, 80, 70 }) {
                int chosen = pct;
                var item = Command(opacity, chosen + "%" + (chosen == 90 ? "（默认）" : ""), (s, e) => SetOpacityPercent(chosen));
                item.Tag = chosen;
                opacityItems.Add(item);
            }
            showOcrItem = Command(display, "显示识别原文", (s, e) => ToggleShowOcrPreview());
            excludeCaptureItem = Command(display, "截图时隐藏（远控也可能看不到）", (s, e) => ToggleHideFromCapture());
            display.Items.Add(new ToolStripSeparator());
            Command(display, "重置大小与位置", (s, e) => ResetGeometryToDefault());
            moreMenu.Items.Add(new ToolStripSeparator());
            if (onRestoreMain != null) Command(moreMenu, "打开工具箱主窗", (s, e) => onRestoreMain());
            Command(moreMenu, "关闭悬浮窗", (s, e) => HideOverlay());
            moreMenu.Opening += (s, e) => SyncMoreMenuState();
        }

        void AddEpisodeChoice(RoundedTrayMenu menu, string episode, bool selected) {
            var source = scriptDoc;
            Command(menu, episode, (s, e) => {
                if (IsDisposed || Disposing || !ReferenceEquals(source, scriptDoc)) return;
                int index = epCombo.Items.IndexOf(episode);
                if (index >= 0) epCombo.SelectedIndex = index;
            }).Checked = selected;
        }

        void SyncMoreMenuState() {
            RefreshSourceMenu();
            string project = getCurrentProjectName == null ? "" : getCurrentProjectName();
            previewWindowItem.Checked = PreviewVisible;
            readerItem.Checked = ReaderVisible;
            focusModeItem.Checked = focusMode;
            bilingualItem.Checked = bilingualMode;
            clickThroughItem.Checked = clickThrough;
            clickThroughItem.Text = hotkeyAvailable ? "鼠标穿透（Alt+L）" : "鼠标穿透（由托盘取消）";
            autoMatchItem.Enabled = btnAutoMatch.Enabled;
            autoMatchItem.Text = String.IsNullOrWhiteSpace(project) ? "自动匹配剧本" : "自动匹配「" + ShortLabel(project, 16) + "」剧本";
            autoMatchItem.ToolTipText = String.IsNullOrWhiteSpace(project) ? "请先连接达芬奇项目" : project;
            autoEpisodeItem.Checked = autoEpisodeByTimeline;
            autoEpisodeItem.ToolTipText = getCurrentTimelineName == null ? "" : getCurrentTimelineName() ?? "";

            string selected = SelectedEpisode;
            epMenuRoot.Text = "集数筛选（" + selected + "）";
            var list = (RoundedTrayMenu)epMenuRoot.DropDown;
            // LoadParsedDocument invalidates these commands even for identical episode names.
            // Batch the first layout so opening the gear doesn't measure each growing list.
            list.SuspendLayout();
            try {
                if (list.Items.Count == 0) {
                    foreach (object entry in epCombo.Items) {
                        string episode = Convert.ToString(entry);
                        AddEpisodeChoice(list, episode, episode == selected);
                    }
                } else {
                    foreach (ToolStripMenuItem item in list.Items)
                        item.Checked = item.Text == selected;
                }
            } finally { list.ResumeLayout(); }
            modelV6Item.Checked = ocrModel == 6;
            modelV5Item.Checked = ocrModel == 5;
            pauseItem.Text = paused ? "恢复识别" : "暂停识别";
            showOcrItem.Checked = showOcrPreview;
            excludeCaptureItem.Enabled = excludeFromCapture;
            excludeCaptureItem.Checked = hideFromCapture;
            foreach (var item in opacityItems) item.Checked = (int)item.Tag == opacityPercent;
            for (int i = 0; i < fontItems.Count; i++) fontItems[i].Checked = i == fontSizeMode;
            moreMenu.ApplyTheme(hudPalette);
        }
    }
}
