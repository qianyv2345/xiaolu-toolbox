#if RECORDING
using System;
using System.IO;
using System.Windows.Forms;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool captureLoadingPreferences;
        string CapturePreferencesPath { get { return Path.Combine(Settings.Folder, "录屏设置.json"); } }

        void LoadCapturePreferences() {
            try {
                captureLoadingPreferences = true;
                if (!File.Exists(CapturePreferencesPath)) return;
                var data = Data.Parse(File.ReadAllText(CapturePreferencesPath));
                string folder = Data.Text(data, "folder");
                if (!String.IsNullOrWhiteSpace(folder)) captureFolder.Text = folder;
                SelectCaptureFps(Data.Number(data, "fps", 30));
                captureEncoding = CaptureEncodingOptions.Load(data);
                captureAudioMode.SelectedIndex = Data.Bool(data, "applicationAudio") ? 1 : 0;
                captureAudioApplication = Data.Text(data, "audioApplication");
                FillCaptureApplications();
                RestoreCaptureDevices(data);
                captureCursor.Checked = !Data.Bool(data, "hideCursor");
                capturePreviewToggle.Checked = !Data.Bool(data, "hidePreview");
                captureFloatingAuto.Checked = !Data.Bool(data, "disableAutoFloating");
                captureHideMain.Checked = Data.Bool(data, "hideMainOnStart");
                captureFloatingCompact = !Data.Bool(data, "expandedFloating");
                captureFloatingSize = Math.Max(75, Math.Min(150, Data.Number(data, "floatingSize", 100)));
                if (captureFloating != null) captureFloating.RestorePreferences(captureFloatingCompact, captureFloatingSize);
                if (Data.Get(data, "startHotkey") != null) captureStartKey = (Keys)Data.Number(data, "startHotkey");
                if (Data.Get(data, "pauseHotkey") != null) capturePauseKey = (Keys)Data.Number(data, "pauseHotkey");
                if (!ValidCaptureKey(captureStartKey)) captureStartKey = Keys.Control | Keys.Shift | Keys.F9;
                if (!ValidCaptureKey(capturePauseKey)) capturePauseKey = Keys.Control | Keys.Shift | Keys.F10;
                captureResolution.SelectedIndex = Math.Max(0,
                    Math.Min(captureResolution.Items.Count - 1, Data.Number(data, "resolution")));
                int rate = Data.Number(data, "bitrate", 8000000);
                int index = captureBitrate.Items.IndexOf((rate / 1000000) + " Mbps");
                if (index >= 0) captureBitrate.SelectedIndex = index;
            } catch (Exception error) {
                captureNotice = "无法读取录屏设置。" + error.Message;
            } finally {
                captureLoadingPreferences = false;
                UpdateCaptureUi();
            }
        }

        void TrySaveCapturePreferences() {
            try { SaveCapturePreferences(); }
            catch (Exception error) { SetStatus("未能保存录屏设置。" + error.Message); }
        }

        // Modal editors use this throwing variant so they can restore a saved
        // hotkey or encoding option if persistence fails.
        void SaveCapturePreferences() {
            if (captureLoadingPreferences) return;
            Directory.CreateDirectory(Settings.Folder);
            var data = Data.Obj(Data.Map(
                "folder", captureFolder.Text.Trim(), "fps", SelectedCaptureFps(),
                "hideCursor", !captureCursor.Checked, "hidePreview", !capturePreviewToggle.Checked,
                "disableAutoFloating", !captureFloatingAuto.Checked, "hideMainOnStart", captureHideMain.Checked,
                "expandedFloating", !captureFloatingCompact, "floatingSize", captureFloatingSize,
                "startHotkey", (int)captureStartKey, "pauseHotkey", (int)capturePauseKey,
                "resolution", captureResolution.SelectedIndex, "bitrate", SelectedCaptureBitrate(),
                "outputDevice", CaptureDeviceId(captureSystem, captureOutputs),
                "inputDevice", CaptureDeviceId(captureMic, captureMics),
                "applicationAudio", captureAudioMode.SelectedIndex == 1, "audioApplication", captureAudioApplication,
                "systemEnabled", captureSystem.SelectedIndex > 0, "micEnabled", captureMic.SelectedIndex > 0));
            captureEncoding.Save(data);
            SettingsFile.Write(CapturePreferencesPath, Data.Serialize(data));
        }
    }
}
#endif
