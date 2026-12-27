using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        TextBox xingJiangExeBox;
        SoftButton enableExplorer, removeExplorer, checkUpdates, importTargetsButton;

        void BuildSettings() {
            var layout = UI.Stack(Page("设置"), 166, 216, 62, 0);
            layout.Padding = new Padding(18, 14, 18, 8);
            layout.Controls.Add(BuildAppearanceSettings(), 0, 0);
            layout.Controls.Add(BuildIntegrationSettings(), 0, 1);
            var note = new Label {
                Name = "SettingsNote", Dock = DockStyle.Fill, Margin = Padding.Empty,
                Text = "关闭窗口后，工具箱会在托盘继续运行。需要退出时，请右键点击托盘图标。"
                    + "\r\n星酱声幕程序路径留空时，工具箱会自动查找常见安装目录。",
                Padding = new Padding(4, 6, 0, 0), AutoEllipsis = false, UseMnemonic = false
            };
            layout.Controls.Add(note, 0, 2);
        }

        Label SettingsHeading(string title) {
            return new Label {
                Text = title, Dock = DockStyle.Fill, Margin = Padding.Empty,
                Font = new Font(Font.FontFamily, 12, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
        }

        Control BuildAppearanceSettings() {
            RoundCardPanel card;
            var layout = UI.CardStack(out card, 18, 10, true, 12, 36, 50, 50);
            layout.Controls.Add(SettingsHeading("外观与维护"), 0, 0);
            var themes = UI.Combo(248, Palette.All.Select(p => p.Name).ToArray());
            themes.Name = "ThemePicker";
            themes.SelectedItem = CurrentPalette.Name;
            themes.SelectedIndexChanged += (s, e) => {
                string selected = Convert.ToString(themes.SelectedItem);
                if (selected == Preferences.Theme || selected == "") return;
                string previous = Preferences.Theme;
                Preferences.Theme = selected;
                try { Preferences.Save(); }
                catch (Exception error) {
                    Preferences.Theme = previous;
                    themes.SelectedItem = previous;
                    SetStatus("主题保存失败，已保留原主题。" + error.Message);
                    return;
                }
                CurrentPalette = Palette.Find(selected);
                ApplyTheme();
            };
            layout.Controls.Add(UI.Row(UI.Label("界面主题", 130), themes), 0, 1);
            checkUpdates = UI.Button("检查更新", async (s, e) => {
                if (checkingRelease) { SetStatus("正在检查工具箱更新，请稍候。"); return; }
                checkUpdates.Text = "检查中…";
                checkUpdates.Enabled = false;
                try { await CheckRelease(true); }
                finally {
                    if (!IsDisposed) { checkUpdates.Text = "检查更新"; checkUpdates.Enabled = true; }
                }
            }, 128);
            checkUpdates.Icon = Icons.Refresh;
            var logs = UI.Button("打开日志目录", (s, e) => OpenLogs(), 150);
            var config = UI.Button("打开配置目录", (s, e) => OpenFolder(Settings.Folder), 150);
            logs.Icon = config.Icon = Icons.Folder;
            layout.Controls.Add(UI.Row(UI.Label("工具箱维护", 130), logs, config, checkUpdates), 0, 2);
            return card;
        }

        Control BuildIntegrationSettings() {
            RoundCardPanel card;
            var layout = UI.CardStack(out card, 18, 10, true, 12, 36, 50, 50, 50);
            layout.Controls.Add(SettingsHeading("素材导入与应用联动"), 0, 0);
            enableExplorer = UI.Button("启用第一层右键菜单", async (s, e) => await UpdateExplorerIntegration(true), 182);
            removeExplorer = UI.Button("移除右键菜单", async (s, e) => await UpdateExplorerIntegration(false), 140);
            removeExplorer.Danger = true;
            importTargetsButton = UI.Button("音乐／音效目录", (s, e) => OpenImportTargets(), 164);
            importTargetsButton.Icon = Icons.Folder;
            layout.Controls.Add(UI.Row(UI.Label("素材右键菜单", 130), enableExplorer, removeExplorer, importTargetsButton), 0, 1);
            importKeyLabel = UI.Label("", 220);
            importKeyLabel.AutoEllipsis = true;
            TrackFullText(importKeyLabel);
            var shortcut = UI.Button("自定义快捷键", (s, e) => ConfigureImportShortcut(), 140);
            layout.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("素材导入快捷键", 130), importKeyLabel, shortcut
            }, 0, 100, 0), 0, 2);
            xingJiangExeBox = UI.Text(300);
            xingJiangExeBox.ReadOnly = true;
            xingJiangExeBox.Text = Preferences.XingJiangExePath;
            var pick = UI.Button("选择程序", (s, e) => {
                try {
                    string path = PathPicker.ChooseFile(this, "选择星酱声幕程序", "可执行程序|*.exe|所有文件|*.*");
                    if (!String.IsNullOrEmpty(path)) SaveXingJiangProgram(path);
                } catch (Exception error) { SetStatus(error.Message); }
            }, 112);
            var reset = UI.Button("自动检测", (s, e) => SaveXingJiangProgram(""), 108);
            reset.Ghost = true;
            layout.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("星酱声幕程序", 130), xingJiangExeBox, pick, reset
            }, 0, 100, 0, 0), 0, 3);
            return card;
        }

        async Task UpdateExplorerIntegration(bool enable) {
            if (changingExplorerMenu) return;
            enableExplorer.Enabled = removeExplorer.Enabled = false;
            try { await ChangeModernExplorerMenu(enable); }
            finally {
                if (!IsDisposed) enableExplorer.Enabled = removeExplorer.Enabled = true;
            }
        }

        void SaveXingJiangProgram(string path) {
            string previous = Preferences.XingJiangExePath;
            Preferences.XingJiangExePath = path;
            try { Preferences.Save(); }
            catch (Exception error) {
                Preferences.XingJiangExePath = previous;
                SetStatus("星酱声幕程序路径保存失败，已保留原设置。" + error.Message);
                return;
            }
            xingJiangExeBox.Text = path;
            SetStatus(path == "" ? "已切换为自动检测星酱声幕路径。" : "星酱声幕程序路径已保存。");
        }
    }
}
