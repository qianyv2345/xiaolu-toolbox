using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        SubtitleAuditView auditWindow;
        RoundedTrayMenu auditChoices;
        string auditEpisode;

        void OpenAudit(string episode) { ShowAudit(episode, null); }
        void OpenPreviewAudit(string episode) { ShowAudit(episode, previewForm); }

        void ShowAudit(string episode, EpisodeScriptPreviewForm preview) {
            var owner = (Form)preview ?? this;
            if (IsDisposed || Disposing || owner.IsDisposed || owner.Disposing) return;
            if (auditChoices != null && auditChoices.Visible) auditChoices.Close();
            var existing = auditWindow;
            if (existing != null && existing.EnsureCurrent()) {
                if (auditEpisode == episode && existing.Owner == owner) {
                    if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                    existing.Activate();
                    return;
                }
                existing.Close();
            }

            var backend = subtitleBackend;
            var document = scriptDoc;
            var lines = EpisodeLines(episode);
            string project = projectId == null ? "" : projectId();
            string timeline = timelineId == null ? "" : timelineId();
            string missing = null;
            if (backend == null || String.IsNullOrEmpty(project))
                missing = backend != null && backend.IsRunning ? "请在达芬奇中打开要核对的项目。" : "请先连接达芬奇。";
            else if (String.IsNullOrEmpty(timeline))
                missing = "请在达芬奇中打开要核对的时间线。";
            else if (document == null || document.Lines.Count == 0)
                missing = "请在剧本悬浮窗点击“导入剧本”，载入包含台词的剧本。";
            else if (lines.Length == 0)
                missing = episode + "没有可核对的台词，请切换到有台词的集数。";
            if (missing != null) {
                UI.ShowInfo(owner, sourcePalette, "字幕文字核对", missing);
                return;
            }

            // Preview can filter independently, or open one row from “全部集数”.
            // Keep its original filter separate from the requested row's episode.
            int track = Track, mode = preferences.SubtitleMode;
            Func<bool> sameSource = () => !IsDisposed && !Disposing && !owner.IsDisposed && !owner.Disposing &&
                (preview == null || preview == previewForm) && document == scriptDoc && backend == subtitleBackend &&
                project == projectId() && timeline == timelineId() && mode == preferences.SubtitleMode && track == Track;
            Func<string> selection = () => preview == null ? SelectedEpisode : preview.SelectedEpisode;
            string selected = selection();
            if (lines.Any(l => l.Ep != lines[0].Ep)) {
                // Wait for the invoking menu to release focus before opening the list.
                owner.BeginInvoke(new Action(() => {
                    if (!sameSource() || !owner.Visible || selection() != selected) return;
                    var selector = preview == null ? epCombo : preview.EpisodeSelector;
                    ChooseAuditEpisode(selector, lines, sameSource, chosen => ShowAudit(chosen, preview));
                }));
                return;
            }

            var context = new SubtitleAuditContext(lines, project, timeline, track,
                () => sameSource() && selected == selection(), backend.Call);
            auditEpisode = episode;
            var view = auditWindow = new SubtitleAuditView(owner, sourcePalette, context, Clipboard.SetText);
            view.FormClosed += (s, e) => { if (auditWindow == view) auditWindow = null; };
            view.Show(owner);
        }

        void ChooseAuditEpisode(SoftComboBox selector, ScriptLine[] lines, Func<bool> sameSource, Action<string> open) {
            if (selector.DroppedDown) return;
            if (selector.Visible && selector.Enabled) {
                selector.Focus();
                // Keyboard navigation may change the active index before Enter.
                // Accept only an explicit commit, detach on Escape or dismissal.
                bool committed = false;
                EventHandler commit = (s, e) => committed = true;
                EventHandler closed = null;
                closed = (s, e) => {
                    selector.SelectionChangeCommitted -= commit;
                    selector.DropDownClosed -= closed;
                    if (!committed || !sameSource() || !selector.IsHandleCreated) return;
                    string chosen = Convert.ToString(selector.SelectedItem);
                    if (chosen == "全部集数" || String.IsNullOrEmpty(chosen)) return;
                    selector.BeginInvoke(new Action(() => {
                        if (sameSource() && selector.Visible && chosen == Convert.ToString(selector.SelectedItem)) open(chosen);
                    }));
                };
                selector.SelectionChangeCommitted += commit;
                selector.DropDownClosed += closed;
                selector.DroppedDown = true;
                if (!selector.DroppedDown) closed(selector, EventArgs.Empty);
                return;
            }

            // Focus mode hides the selector. Offer the same single-episode action
            // next to the settings button without changing the display mode.
            var menu = auditChoices = new RoundedTrayMenu();
            menu.FitToToolbarButton(btnMore);
            foreach (string choice in lines.Select(l => l.Ep).Distinct()) {
                menu.Items.Add("核对 " + choice, null, (s, e) => {
                    if (!sameSource() || !Visible || SelectedEpisode != "全部集数" || !selector.Items.Contains(choice)) return;
                    selector.SelectedItem = choice;
                    if (sameSource() && SelectedEpisode == choice) open(choice);
                });
            }
            menu.ApplyTheme(hudPalette);
            menu.Closed += (s, e) => {
                if (auditChoices == menu) auditChoices = null;
                if (IsHandleCreated && !Disposing) BeginInvoke(new Action(menu.Dispose));
                else menu.Dispose();
            };
            menu.Show(btnMore, new Point(0, btnMore.Height), ToolStripDropDownDirection.BelowLeft);
        }
    }
}
