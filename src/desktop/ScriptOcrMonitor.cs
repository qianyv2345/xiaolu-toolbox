using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal enum ScriptWatchState {
        Idle,
        MissingRuntime,
        MissingScript,
        MissingRegion,
        Paused,
        WaitingSubtitle,
        Matched,
        Unmatched,
        Error
    }

    internal struct FrameDiffResult {
        internal double MeanDiff;
        internal double ChangedRatio;
        internal bool HasChanged;
    }

    internal sealed class ScriptOcrStatus {
        internal ScriptWatchState State;
        internal ScriptMatchResult Match;
        internal ScriptProof Proof;
        internal bool ManualAnchor;
        internal string OcrText = "";
        internal string Message = "";
        internal long ElapsedMs;
        internal int ModelVersion = 6;
        internal long Generation;
    }

    internal sealed class ScriptOcrMonitor : IDisposable {
        const int PollIntervalMs = 250;
        const int IdleReleaseMs = 30000;

        readonly object stateLock = new object();
        readonly Action<ScriptOcrStatus> onUpdate;
        CancellationTokenSource loopCts;
        Task loopTask = Task.FromResult(0);
        bool disposed;

        Rectangle region;
        IList<ScriptLine> sourceLines;
        IList<ScriptLine> lines = new ScriptLine[0];
        string episodeFilter = "全部集数";
        int ocrModel = 6;
        bool paused;
        long generation;
        long captureGeneration;
        int lastMatchedLineIndex = -1;

        internal ScriptOcrMonitor(Action<ScriptOcrStatus> onUpdate) {
            this.onUpdate = onUpdate;
        }

        internal static string ResolveRuntime() {
            string runtime = LocalOcr.FindRuntime();
            if (LocalOcr.Available(runtime)) return runtime;
            string fromEnv = Environment.GetEnvironmentVariable("XIAOLU_OCR_RUNTIME");
            if (!String.IsNullOrWhiteSpace(fromEnv) && LocalOcr.Available(fromEnv)) return fromEnv;
            return null;
        }

        internal void Configure(Rectangle nextRegion, IList<ScriptLine> nextLines, string nextEpisode, int nextModel, bool nextPaused) {
            lock (stateLock) {
                nextEpisode = String.IsNullOrWhiteSpace(nextEpisode) ? "全部集数" : nextEpisode;
                nextModel = nextModel == 5 ? 5 : 6;
                bool dataChanged = !ReferenceEquals(sourceLines, nextLines) || episodeFilter != nextEpisode;
                if (dataChanged || region != nextRegion || paused != nextPaused || ocrModel != nextModel) captureGeneration = ++generation;
                region = nextRegion;
                episodeFilter = nextEpisode;
                ocrModel = nextModel;
                paused = nextPaused;
                if (dataChanged) {
                    sourceLines = nextLines;
                    lines = nextLines ?? new ScriptLine[0];
                    if (episodeFilter != "全部集数") lines = lines.Where(line => line.Ep == episodeFilter).ToArray();
                    lastMatchedLineIndex = -1;
                }
            }
        }

        internal bool IsCurrent(ScriptOcrStatus status) {
            lock (stateLock) return !disposed && status.Generation == generation;
        }

        internal void SetAnchorLine(int lineIndex) {
            lock (stateLock) {
                lastMatchedLineIndex = lineIndex;
                generation++;
            }
        }

        internal void Start() {
            if (disposed || loopCts != null) return;
            loopCts = new CancellationTokenSource();
            var token = loopCts.Token;
            Task previous = loopTask;
            loopTask = Task.Run(async () => {
                try { await previous.ConfigureAwait(false); } catch (Exception error) { Debug.WriteLine(error); }
                if (!token.IsCancellationRequested) await RunLoopAsync(token).ConfigureAwait(false);
            });
        }

        internal void Stop() {
            var stopping = loopCts;
            if (stopping == null) return;
            loopCts = null;
            lock (stateLock) generation++;
            stopping.Cancel();
            loopTask.ContinueWith(completed => stopping.Dispose(), TaskScheduler.Default);
        }

        internal sealed class SubtitleDebounce {
            string lastKey;
            internal bool PendingEmpty { get; private set; }

            internal bool ShouldEmit(string text) {
                string key = NormalizeOcrKey(text);
                if (key.Length == 0 && !String.IsNullOrEmpty(lastKey) && !PendingEmpty) {
                    PendingEmpty = true;
                    return false;
                }
                PendingEmpty = false;
                if (key == lastKey) return false;
                lastKey = key;
                return true;
            }
        }

        sealed class FrameBuffers : IDisposable {
            readonly Bitmap capture;
            Bitmap prepared;
            byte[] previousPixels, currentPixels;

            internal FrameBuffers(Size size) {
                capture = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            }

            internal Bitmap CaptureChanged(Rectangle bounds, bool confirmEmpty) {
                using (new WindowNative.PhysicalPixels(true))
                using (var graphics = Graphics.FromImage(capture)) {
                    graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
                }
                currentPixels = ExtractBgraBytes(capture, currentPixels);
                if (!confirmEmpty && !ComputeFrameDiff(previousPixels, currentPixels).HasChanged) return null;
                if (prepared == null) {
                    int scale = capture.Height < 96 ? 2 : 1;
                    prepared = new Bitmap(capture.Width * scale, capture.Height * scale, PixelFormat.Format24bppRgb);
                }
                using (var graphics = Graphics.FromImage(prepared)) {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(capture, new Rectangle(Point.Empty, prepared.Size));
                }
                return prepared;
            }

            internal void AcceptFrame() {
                var spare = previousPixels;
                previousPixels = currentPixels;
                currentPixels = spare;
            }

            public void Dispose() {
                capture.Dispose();
                if (prepared != null) prepared.Dispose();
            }
        }

        async Task RunLoopAsync(CancellationToken token) {
            LocalOcr ocr = null;
            FrameBuffers frames = null;
            Stopwatch idle = null;
            long activeGeneration = -1;
            var debounce = new SubtitleDebounce();
            ScriptWatchState? lastReported = null;
            try {
                while (!token.IsCancellationRequested) {
                    var elapsed = Stopwatch.StartNew();
                    int interval = PollIntervalMs;
                    Rectangle bounds;
                    IList<ScriptLine> currentLines;
                    int model, anchor;
                    bool isPaused;
                    long currentGeneration, currentCapture;
                    lock (stateLock) {
                        bounds = region;
                        currentLines = lines;
                        model = ocrModel;
                        isPaused = paused;
                        currentGeneration = generation;
                        currentCapture = captureGeneration;
                        anchor = lastMatchedLineIndex;
                    }
                    token.ThrowIfCancellationRequested();
                    if (activeGeneration != currentCapture) {
                        activeGeneration = currentCapture;
                        if (frames != null) { frames.Dispose(); frames = null; }
                        debounce = new SubtitleDebounce();
                        lastReported = null;
                    }
                    try {
                        ScriptWatchState state = ScriptWatchState.Idle;
                        string message = "";
                        if (isPaused) {
                            state = ScriptWatchState.Paused;
                            message = "已暂停识别";
                        } else if (currentLines.Count == 0) {
                            state = ScriptWatchState.MissingScript;
                            message = "请先导入 .docx 剧本（支持直接拖入悬浮窗）";
                        } else if (bounds.Width < 16 || bounds.Height < 16) {
                            state = ScriptWatchState.MissingRegion;
                            message = "请点击「框选」设定达芬奇字幕区域";
                        } else if (ocr == null) {
                            string runtime = ResolveRuntime();
                            if (runtime == null) {
                                state = ScriptWatchState.MissingRuntime;
                                message = "缺少本地 OCR 运行库（jianying-runtime）";
                                interval = 1000;
                            } else {
                                ocr = new LocalOcr(runtime, Path.Combine(ResolveBackend.Logs, "script-overlay-ocr"));
                            }
                        }
                        if (state != ScriptWatchState.Idle) {
                            if (lastReported != state) {
                                lastReported = state;
                                Emit(new ScriptOcrStatus { State = state, Message = message, ModelVersion = model }, currentGeneration);
                            }
                            if (idle == null) idle = Stopwatch.StartNew();
                            if (ocr != null && idle.ElapsedMilliseconds >= IdleReleaseMs) { ocr.Dispose(); ocr = null; }
                        } else {
                            idle = null;
                            lastReported = null;
                            if (frames == null) frames = new FrameBuffers(bounds.Size);
                            Bitmap image = frames.CaptureChanged(bounds, debounce.PendingEmpty);
                            if (image != null) {
                                var words = await ocr.RecognizeBitmapAsync(image, token, model).ConfigureAwait(false);
                                token.ThrowIfCancellationRequested();
                                frames.AcceptFrame();
                                string text = JoinOcrWords(words);
                                if (debounce.ShouldEmit(text)) {
                                    var status = new ScriptOcrStatus { OcrText = text, ModelVersion = model };
                                    if (String.IsNullOrWhiteSpace(text)) {
                                        status.State = ScriptWatchState.WaitingSubtitle;
                                        status.Message = "监听中 · 等待画面字幕…";
                                    } else {
                                        status.Match = ScriptFuzzyMatcher.Match(text, currentLines, "全部集数", anchor);
                                        bool matched = status.Match.Mode != ScriptMatchMode.None && status.Match.Line != null;
                                        status.State = matched ? ScriptWatchState.Matched : ScriptWatchState.Unmatched;
                                        if (!matched) status.Message = "未匹配台词：" + text;
                                    }
                                    status.ElapsedMs = elapsed.ElapsedMilliseconds;
                                    Emit(status, currentGeneration);
                                }
                            }
                        }
                    } catch (OperationCanceledException) { throw; }
                    catch (Exception error) {
                        if (ocr != null) { ocr.Dispose(); ocr = null; }
                        activeGeneration = -1;
                        Emit(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = error.Message, ModelVersion = model }, currentGeneration);
                        interval = 600;
                        elapsed.Restart();
                    }
                    int remaining = interval - (int)elapsed.ElapsedMilliseconds;
                    if (remaining > 0) await Task.Delay(remaining, token).ConfigureAwait(false);
                }
            } catch (OperationCanceledException) { }
            finally {
                if (frames != null) frames.Dispose();
                if (ocr != null) ocr.Dispose();
            }
        }

        void Emit(ScriptOcrStatus status, long currentGeneration) {
            lock (stateLock) {
                if (disposed || currentGeneration != generation) return;
                status.Generation = currentGeneration;
                if (status.State == ScriptWatchState.Matched) lastMatchedLineIndex = status.Match.Line.LineIndex;
            }
            if (onUpdate != null) onUpdate(status);
        }

        internal static byte[] ExtractBgraBytes(Bitmap image, byte[] reuse = null) {
            var rect = new Rectangle(0, 0, image.Width, image.Height);
            var data = image.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try {
                int length = Math.Abs(data.Stride) * image.Height;
                var bytes = reuse != null && reuse.Length == length ? reuse : new byte[length];
                Marshal.Copy(data.Scan0, bytes, 0, length);
                return bytes;
            } finally {
                image.UnlockBits(data);
            }
        }

        internal static FrameDiffResult ComputeFrameDiff(byte[] previous, byte[] current) {
            if (previous == null || current == null || previous.Length != current.Length || current.Length < 4) {
                return new FrameDiffResult { MeanDiff = 255.0, ChangedRatio = 1.0, HasChanged = true };
            }
            long totalDiff = 0;
            int changedPixels = 0, highContrastPixels = 0;
            int pixelCount = current.Length / 4;
            for (int i = 0; i <= current.Length - 4; i += 4) {
                int db = Math.Abs(current[i] - previous[i]);
                int dg = Math.Abs(current[i + 1] - previous[i + 1]);
                int dr = Math.Abs(current[i + 2] - previous[i + 2]);
                totalDiff += db + dg + dr;
                if (db > 18 || dg > 18 || dr > 18) changedPixels++;
                // A punctuation change can be much smaller than 0.2% of the crop.
                if (db + dg + dr >= 300) highContrastPixels++;
            }
            double mean = totalDiff / (pixelCount * 3.0);
            double ratio = (double)changedPixels / pixelCount;
            return new FrameDiffResult {
                MeanDiff = mean,
                ChangedRatio = ratio,
                HasChanged = mean >= 1.5 || ratio >= 0.002 || highContrastPixels >= 6
            };
        }

        internal static string JoinOcrWords(OcrWord[] words) {
            if (words == null || words.Length == 0) return "";
            var valid = words.Where(w => w != null && w.score >= 0.40 && !String.IsNullOrWhiteSpace(w.text)).ToList();
            if (valid.Count == 0) return "";

            // Group words into horizontal visual lines, then order lines top-to-bottom.
            valid.Sort((a, b) => a.Center.Y.CompareTo(b.Center.Y));
            var visualLines = new List<List<OcrWord>>();
            foreach (var word in valid) {
                List<OcrWord> targetLine = null;
                int tol = Math.Max(8, word.height / 2);
                foreach (var line in visualLines) {
                    int avgY = (int)line.Average(w => w.Center.Y);
                    if (Math.Abs(word.Center.Y - avgY) <= tol) {
                        targetLine = line;
                        break;
                    }
                }
                if (targetLine == null) {
                    targetLine = new List<OcrWord>();
                    visualLines.Add(targetLine);
                }
                targetLine.Add(word);
            }

            var sb = new StringBuilder();
            foreach (var line in visualLines) {
                line.Sort((a, b) => a.x.CompareTo(b.x));
                if (sb.Length > 0) sb.Append(' ');
                for (int i = 0; i < line.Count; i++) {
                    if (i > 0) {
                        string prev = line[i - 1].text;
                        string curr = line[i].text;
                        if (!ScriptParser.ContainsHanzi(prev) && !ScriptParser.ContainsHanzi(curr)) sb.Append(' ');
                    }
                    sb.Append(line[i].text.Trim());
                }
            }
            return sb.ToString().Trim();
        }

        static string NormalizeOcrKey(string text) {
            if (String.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text) {
                if (!Char.IsWhiteSpace(ch)) sb.Append(Char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            Stop();
        }
    }
}
