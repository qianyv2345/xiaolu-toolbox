using System;
using System.Drawing;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        ScriptReaderForm readerForm;
        ScriptPlayback playback;
        int lastReaderFrame = -1;
        bool ReaderExists { get { return readerForm != null && !readerForm.IsDisposed; } }
        internal bool ReaderVisible { get { return ReaderExists && readerForm.Visible; } }
        internal bool WatchingScript { get { return Visible || PreviewVisible || ReaderVisible; } }
        internal ScriptReaderForm ReaderWindow { get { return readerForm; } }

        internal void ToggleReader() {
            if (ReaderVisible) readerForm.HideReader();
            else ShowReader();
        }

        internal void ShowReader(string episode = null) {
            if (!ReaderExists) {
                readerForm = new ScriptReaderForm(preferences, sourcePalette, Icon,
                    path => ImportUserScript(readerForm, path), ReaderVisibilityChanged);
                readerForm.SetDocument(scriptDoc, SelectedEpisode);
            }
            if (!ReaderVisible) {
                // OCR marshals updates through this form even when only the reader is open.
                if (!IsHandleCreated) CreateHandle();
                Rectangle? near = PreviewVisible ? (Rectangle?)previewForm.Bounds : Visible ? (Rectangle?)Bounds : null;
                readerForm.ShowReader(near);
                UpdateReaderStatus(currentStatus);
            } else readerForm.Activate();
            if (!String.IsNullOrEmpty(episode) && episode != "全部集数" && episode != SelectedEpisode)
                readerForm.BrowseEpisode(episode);
        }

        void ReaderVisibilityChanged() {
            if (Disposing || IsDisposed) return;
            lastReaderFrame = -1;
            if (!Visible && !PreviewVisible) PushMonitorConfig();
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        void UpdateReaderStatus(ScriptOcrStatus status) {
            if (!ReaderVisible || status == null) return;
            if (status.State == ScriptWatchState.Matched && status.Match != null) {
                var kind = status.ManualAnchor ? ScriptPositionKind.Manual :
                    status.Native ? ScriptPositionKind.Subtitle : ScriptPositionKind.Ocr;
                var target = ScriptPosition.FromLine(scriptDoc, status.Match.Line, kind);
                if (target.Paragraph != null) readerForm.SetPosition(target, status.Cue == null ? "" : status.Cue.Time, "");
                return;
            }
            string label;
            switch (status.State) {
                case ScriptWatchState.Paused: label = "识别已暂停"; break;
                case ScriptWatchState.Unmatched: label = "字幕未匹配"; break;
                case ScriptWatchState.MissingRegion: label = "未框选字幕"; break;
                case ScriptWatchState.MissingRuntime: label = "OCR 不可用"; break;
                case ScriptWatchState.Error: label = "读取失败"; break;
                case ScriptWatchState.MissingScript: label = scriptDoc != null && scriptDoc.Paragraphs.Count > 0 ? "原文阅读" : "等待剧本"; break;
                default: label = status.Native && status.State == ScriptWatchState.Idle
                    ? (String.IsNullOrEmpty(projectId == null ? "" : projectId()) ? "未连接达芬奇" : "等待时间线")
                    : "等待字幕"; break;
            }
            readerForm.SetPosition(new ScriptPosition(), "", label);
        }

        void UpdateReaderFrame(object data, SubtitleCue cue) {
            if (!ReaderVisible || playback == null) return;
            if (currentStatus != null && currentStatus.ManualAnchor) return;
            int frame = Data.Number(data, "frame");
            bool advancing = lastReaderFrame >= 0 && frame > lastReaderFrame && frame - lastReaderFrame <= playback.HalfSecond;
            lastReaderFrame = frame;
            var target = playback.At(frame);
            // A sequence match can disambiguate repeated lines and split subtitles.
            // A single fuzzy hit is useful only where the sequence had no clear match.
            if (target.Paragraph == null && cue != null && currentStatus != null && currentStatus.Native && currentStatus.Cue == cue &&
                currentStatus.Match != null && currentStatus.Match.Line != null) {
                var hit = ScriptPosition.FromLine(scriptDoc, currentStatus.Match.Line, ScriptPositionKind.Subtitle);
                if (hit.Paragraph != null) target = hit;
            }
            readerForm.SetPosition(target, Data.Text(data, "timecode"), cues.Length == 0
                ? (SelectedEpisode == "全部集数" ? "等待识别集数" : "暂无时间信息") : cue == null ? "字幕间隙" : "字幕未匹配", advancing);
        }
    }
}
