#if RECORDING
using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        // The device list arrives asynchronously. Keep the user's explicit
        // device even when it is temporarily unplugged or has not loaded yet.
        sealed class MissingAudioDevice {
            internal readonly string Id;
            internal MissingAudioDevice(string id) { Id = id; }
            public override string ToString() { return "上次选择的设备未连接"; }
        }

        object[] captureOutputs = new object[0], captureMics = new object[0];
        bool captureAudioRefreshing;
        string captureDeviceError = "";

        static string CaptureDeviceId(ComboBox box, object[] devices) {
            var missing = box.SelectedItem as MissingAudioDevice;
            if (missing != null) return missing.Id;
            int index = box.SelectedIndex - 2;
            return index < 0 || index >= devices.Length ? "" : Data.Text(devices[index], "id");
        }

        static void FillCaptureDevices(ComboBox box, object[] devices, string saved, bool enabled, string defaultLabel) {
            box.BeginUpdate();
            try {
                box.Items.Clear();
                box.Items.Add("不录制");
                box.Items.Add(defaultLabel);
                int index = !enabled ? 0 : String.IsNullOrEmpty(saved) ? 1 : -1;
                foreach (var device in devices) {
                    int item = box.Items.Add(Data.Text(device, "name"));
                    if (index < 0 && Data.Text(device, "id") == saved) index = item;
                }
                if (index < 0) index = box.Items.Add(new MissingAudioDevice(saved));
                box.SelectedIndex = index;
            } finally { box.EndUpdate(); }
        }

        void RestoreCaptureDevices(object saved) {
            bool system = Data.Get(saved, "systemEnabled") == null || Data.Bool(saved, "systemEnabled");
            FillCaptureDevices(captureSystem, captureOutputs, Data.Text(saved, "outputDevice"), system, "默认播放设备");
            FillCaptureDevices(captureMic, captureMics, Data.Text(saved, "inputDevice"), Data.Bool(saved, "micEnabled"), "默认麦克风");
        }

        void ApplyCaptureDevices(object[] outputs, object[] inputs) {
            // Read both current choices after the await. Changing just one
            // while OBS responds must not reset the other or a saved ID.
            string output = CaptureDeviceId(captureSystem, captureOutputs);
            string input = CaptureDeviceId(captureMic, captureMics);
            bool system = captureSystem.SelectedIndex > 0, mic = captureMic.SelectedIndex > 0;
            captureOutputs = outputs;
            captureMics = inputs;
            captureFilling = true;
            try {
                FillCaptureDevices(captureSystem, outputs, output, system, "默认播放设备");
                FillCaptureDevices(captureMic, inputs, input, mic, "默认麦克风");
            } finally { captureFilling = false; }
            UpdateCaptureUi();
        }

        string CaptureDeviceHint() {
            bool output = captureAudioMode.SelectedIndex == 0 && captureSystem.SelectedItem is MissingAudioDevice;
            if (!output && !(captureMic.SelectedItem is MissingAudioDevice)) return "";
            if (captureAudioRefreshing) return "正在读取声音设备…";
            return (output ? "上次的播放设备" : "上次的麦克风") + "不可用，请刷新声音或重新选择。";
        }

        async Task RefreshCaptureAudio() {
            if (captureAudioRefreshing || capturePreparing || (capture != null && capture.Active)) return;
            if (!CaptureBackendAllowed) return;
            captureAudioRefreshing = true;
            UpdateCaptureUi();
            try {
                EnsureCapture();
                await capture.PrepareEncoderAsync(captureEncoding);
                if (IsDisposed || capturePreviewDisposed || capturePreparing || capture.Active) return;
                var data = await capture.DevicesAsync();
                if (IsDisposed || capturePreviewDisposed || capturePreparing || capture.Active ||
                    captureSystem.DroppedDown || captureMic.DroppedDown) return;
                if (captureNotice == captureDeviceError) captureNotice = "";
                captureDeviceError = "";
                ApplyCaptureDevices(Data.Items(Data.Get(data, "outputs")), Data.Items(Data.Get(data, "inputs")));
            } catch (Exception error) {
                captureDeviceError = error.Message;
                if (!IsDisposed) captureNotice = captureDeviceError;
            } finally {
                captureAudioRefreshing = false;
                if (!IsDisposed) UpdateCaptureUi();
            }
            if (!IsDisposed && !capturePreviewDisposed && captureAudioMode.SelectedIndex == 1)
                await RefreshCaptureApplications();
        }

        void CaptureDeviceChanged(object sender, EventArgs e) {
            if (captureFilling || captureLoadingPreferences) return;
            if (captureNotice == captureDeviceError) captureNotice = "";
            TrySaveCapturePreferences();
            UpdateCaptureUi();
        }
    }
}
#endif
