using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptReaderForm : Form {
        const TextFormatFlags Single = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        readonly Settings preferences;
        readonly Action<string> import;
        readonly Action visibility;
        readonly ToolTip tips = new ToolTip { InitialDelay = 300, ReshowDelay = 100, AutoPopDelay = 10000 };
        readonly RoundedTrayMenu options = new RoundedTrayMenu();
        readonly List<ToolStripMenuItem> sizes = new List<ToolStripMenuItem>();
        readonly SoftButton follow, pin, more, close, up, down, bilingual, open, clear;
        readonly SoftComboBox episodes;
        readonly TextBox search;
        readonly Label hint;
        readonly RoundedInputFrame episodeFrame, searchFrame;
        readonly ReaderPage page;
        Palette theme;
        Font regular, title, small, body, heading, translation;
        ScriptDocument document;
        ScriptPosition position;
        string liveEpisode = "", timecode = "", message = "等待字幕";
        bool following = true, syncing, english, pinned, dropHint;
        int fontMode, bannerTop;
        Rectangle banner;
        bool Loaded { get { return document != null && document.Paragraphs.Count > 0; } }
        int S(int n) { return UI.Px(this, n); }
        internal bool Following { get { return following; } }
        internal string SelectedEpisode { get { return Convert.ToString(episodes.SelectedItem) ?? ""; } }

        internal ScriptReaderForm(Settings settings, Palette palette, Icon icon, Action<string> importFile, Action changed) {
            preferences = settings;
            import = importFile;
            visibility = changed;
            var saved = settings.ScriptReader;
            pinned = Data.Get(saved, "pinned") == null || Data.Bool(saved, "pinned");
            english = Data.Get(saved, "english") == null || Data.Bool(saved, "english");
            fontMode = Math.Max(0, Math.Min(2, Data.Number(saved, "font", 1)));

            Text = "剧本预览";
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            ResizeRedraw = true;
            AllowDrop = true;
            KeyPreview = true;
            follow = Button("跟随播放", "跟随播放", "", (s, e) => SetFollowing(!following));
            pin = Button("置顶", "切换剧本预览置顶", "\uE718", (s, e) => {
                pinned = TopMost = !pinned;
                pin.Active = pinned;
                SaveView();
            });
            more = Button("", "剧本选项", Icons.Settings, (s, e) => {
                if (options.Visible) options.Close();
                else options.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
            });
            more.Ghost = true;
            close = Button("", "关闭剧本预览", Icons.Clear, (s, e) => HideReader());
            close.Ghost = close.Danger = true;
            options.Items.Add("导入 / 更换剧本…", null, (s, e) => import(null));
            options.Items.Add(new ToolStripSeparator());
            foreach (var label in new[] { "紧凑字号", "标准字号", "放大字号" }) {
                int index = sizes.Count;
                var item = new ToolStripMenuItem(label, null, (s, e) => {
                    fontMode = index;
                    UpdateFonts();
                    page.LayoutRows(true);
                    SaveView();
                });
                sizes.Add(item);
                options.Items.Add(item);
            }
            options.Opening += (s, e) => {
                for (int i = 0; i < sizes.Count; i++) sizes[i].Checked = i == fontMode;
                options.ApplyTheme(theme);
            };

            episodes = (SoftComboBox)UI.Combo(112, "未分集");
            episodes.AccessibleName = "阅读集数";
            episodeFrame = new RoundedInputFrame(episodes) { ManualHeight = true };
            Controls.Add(episodeFrame);
            episodes.SelectedIndexChanged += (s, e) => {
                if (syncing) return;
                SetFollowing(false);
                LoadEpisode();
            };
            search = UI.Text(160);
            search.AccessibleName = "搜索场景、动作或台词";
            searchFrame = new RoundedInputFrame(search) { ManualHeight = true };
            Controls.Add(searchFrame);
            hint = new Label { Text = search.AccessibleName, TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.IBeam, AutoEllipsis = true, UseMnemonic = false };
            searchFrame.Controls.Add(hint);
            hint.BringToFront();
            hint.Click += (s, e) => search.Focus();
            searchFrame.Layout += (s, e) => hint.Bounds = search.Bounds;
            search.GotFocus += (s, e) => hint.Visible = false;
            search.LostFocus += (s, e) => hint.Visible = search.TextLength == 0;
            clear = Button("", "清空搜索", Icons.Clear, (s, e) => { search.Clear(); search.Focus(); });
            clear.Ghost = true;
            search.TextChanged += (s, e) => {
                if (syncing) return;
                if (search.TextLength > 0) SetFollowing(false);
                LayoutReader();
                page.FindText(search.Text.Trim());
            };
            up = Button("", "上一场", Icons.ChevronUp, (s, e) => Navigate(-1));
            down = Button("", "下一场", Icons.ChevronDown, (s, e) => Navigate(1));
            bilingual = Button("中英对照", "显示或隐藏配对的英文译文", "", (s, e) => {
                english = !english;
                bilingual.Active = english;
                page.LayoutRows(true);
                SaveView();
            });
            open = Button("导入剧本", "打开 .docx、.txt 或 .md 剧本", Icons.Folder, (s, e) => import(null));
            open.Primary = true;
            page = new ReaderPage(this);
            Controls.Add(page);
            DragEnter += (s, e) => {
                dropHint = !Loaded && (e.AllowedEffect & DragDropEffects.Copy) != 0 &&
                    ScriptOverlayForm.FirstDroppedScript(e.Data) != null;
                e.Effect = dropHint ? DragDropEffects.Copy : DragDropEffects.None;
                Invalidate();
            };
            DragLeave += (s, e) => { dropHint = false; Invalidate(); };
            DragDrop += (s, e) => {
                dropHint = false;
                Invalidate();
                string path = ScriptOverlayForm.FirstDroppedScript(e.Data);
                if (!Loaded && path != null && (e.AllowedEffect & DragDropEffects.Copy) != 0) import(path);
            };
            UpdateFonts();
            Style(palette);
            RestoreBoundsNear(null);
            LayoutReader();
        }

        SoftButton Button(string text, string label, string icon, EventHandler click) {
            var b = new SoftButton { Text = text, AccessibleName = label, Icon = icon, Margin = Padding.Empty };
            b.Click += click;
            tips.SetToolTip(b, label);
            Controls.Add(b);
            return b;
        }

        void UpdateFonts() {
            page.EndSelection();
            var old = new[] { regular, title, small, body, heading, translation };
            regular = new Font("Microsoft YaHei UI", UI.FontPoints(this, 10f));
            title = new Font(regular.FontFamily, UI.FontPoints(this, 12f), FontStyle.Bold);
            small = new Font(regular.FontFamily, UI.FontPoints(this, 9f));
            float size = new[] { 10f, 11f, 13f }[fontMode];
            body = new Font(regular.FontFamily, UI.FontPoints(this, size));
            heading = new Font(regular.FontFamily, UI.FontPoints(this, size), FontStyle.Bold);
            translation = new Font(regular.FontFamily, UI.FontPoints(this, size - 1));
            Font = regular;
            foreach (var font in old) if (font != null) font.Dispose();
        }

        internal void Style(Palette palette) {
            theme = Palette.ScriptWindow(palette);
            page.FinishMotion();
            page.EndSelection();
            theme.Apply(this);
            options.ApplyTheme(theme);
            hint.BackColor = theme.Surface;
            hint.ForeColor = theme.Muted;
            pin.Active = pinned;
            bilingual.Active = english;
            RefreshFollowButton();
            Invalidate(true);
        }

        internal void SetDocument(ScriptDocument doc, string episode) {
            if (ReferenceEquals(document, doc) && doc != null) { SetLiveEpisode(episode); return; }
            position = new ScriptPosition();
            timecode = "";
            message = "等待字幕";
            document = doc;
            liveEpisode = episode;
            following = true;
            syncing = true;
            try {
                if (episodes.IsHandleCreated && episodes.DroppedDown) episodes.DroppedDown = false;
                search.Clear();
                episodes.BeginUpdate();
                episodes.Items.Clear();
                if (Loaded) {
                    episodes.Items.AddRange(doc.Paragraphs.Select(p => p.Ep).Distinct().Cast<object>().ToArray());
                    SelectEpisode(DefaultEpisode());
                }
            } finally { episodes.EndUpdate(); syncing = false; }
            RefreshFollowButton();
            LayoutReader();
            LoadEpisode();
        }

        string DefaultEpisode() {
            if (episodes.Items.Contains(liveEpisode ?? "")) return liveEpisode;
            if (document != null && document.Episodes.Count > 0) return document.Episodes[0];
            return episodes.Items.Count > 0 ? Convert.ToString(episodes.Items[0]) : "";
        }

        void SelectEpisode(string episode) {
            if (episodes.SelectedItem as string == episode) return;
            bool prior = syncing;
            syncing = true;
            try { episodes.SelectedItem = episode; }
            finally { syncing = prior; }
        }

        void LoadEpisode() {
            string episode = SelectedEpisode;
            page.SetParagraphs(Loaded ? document.Paragraphs.Where(p => p.Ep == episode).ToList() : new List<ScriptParagraph>());
            if (search.TextLength > 0) page.FindText(search.Text.Trim());
            Invalidate();
        }

        internal void BrowseEpisode(string episode) {
            if (!episodes.Items.Contains(episode)) return;
            SetFollowing(false);
            if (SelectedEpisode != episode) { SelectEpisode(episode); LoadEpisode(); }
        }

        internal void SetLiveEpisode(string episode) {
            if (liveEpisode == episode) return;
            liveEpisode = episode;
            position = new ScriptPosition();
            timecode = "";
            message = "等待字幕";
            if (following && Loaded && DefaultEpisode() != SelectedEpisode) {
                SelectEpisode(DefaultEpisode());
                LoadEpisode();
            }
            page.Highlight(null, false);
            Invalidate();
        }

        internal void SetPosition(ScriptPosition next, string clock, string label, bool advancing = false) {
            var p = next.Paragraph;
            if (p != null && (document == null || p.Index < 0 || p.Index >= document.Paragraphs.Count ||
                document.Paragraphs[p.Index] != p)) return;
            bool changed = position.Paragraph != p || position.Kind != next.Kind;
            if (!changed && clock == timecode && label == message) return;
            position = next;
            timecode = clock ?? "";
            message = label ?? "";
            if (!following || !Visible) return;
            if (changed) FollowPosition(advancing);
            else Invalidate(new Rectangle(0, 0, follow.Left, S(53)));
        }

        void FollowPosition(bool advancing = false) {
            var p = position.Paragraph;
            // In an unfiltered script, an empty frame must not jump back to episode one.
            string target = p != null ? p.Ep : liveEpisode == "全部集数" && SelectedEpisode.Length != 0
                ? SelectedEpisode : DefaultEpisode();
            if (Loaded && SelectedEpisode != target) { SelectEpisode(target); LoadEpisode(); }
            page.Highlight(p, true, advancing);
            Invalidate();
        }

        void RefreshFollowButton() {
            follow.Text = following ? "跟随播放" : "回到当前";
            follow.AccessibleName = follow.Text;
            follow.Active = following;
            follow.Primary = !following;
            follow.Icon = following ? Icons.Check : Icons.Play;
            tips.SetToolTip(follow, following ? "暂停跟随，手动阅读剧本" : "回到播放头对应的剧本位置并恢复跟随");
        }

        internal void SetFollowing(bool value) {
            if (following == value) return;
            following = value;
            RefreshFollowButton();
            if (following) {
                search.Clear();
                page.Focus();
                FollowPosition();
            } else page.Highlight(null, false);
            Invalidate();
        }

        void Navigate(int direction) {
            SetFollowing(false);
            page.Navigate(direction);
        }

        void UpdateNavigation() {
            bool searching = search.Text.Trim().Length > 0;
            up.Enabled = down.Enabled = searching ? page.HitCount > 0 : page.SceneCount > 0;
            string previous = searching ? "上一处匹配" : "上一场";
            string next = searching ? "下一处匹配" : "下一场";
            if (up.AccessibleName != previous) {
                tips.SetToolTip(up, up.AccessibleName = previous);
                tips.SetToolTip(down, down.AccessibleName = next);
            }
            Invalidate(banner);
        }
    }
}
