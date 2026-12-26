using System;
using Xiaolu.Desktop;

internal static class ResolveReadinessSpec {
    static int checks;
    static void Check(bool condition, string message) {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    static int Main() {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        // 1. Workspace title classification
        Check(ResolveReadinessGate.IsWorkspaceTitle("DaVinci Resolve Studio - 我靠被骗成为百万富翁"), "Studio project title is workspace");
        Check(ResolveReadinessGate.IsWorkspaceTitle("DaVinci Resolve - 未命名项目"), "Free Resolve project title is workspace");
        Check(ResolveReadinessGate.IsWorkspaceTitle("DaVinci Resolve Studio 21 - Demo"), "Versioned Studio project title is workspace");
        Check(!ResolveReadinessGate.IsWorkspaceTitle("DaVinci Resolve Studio 21"), "Project Manager bar without separator is not workspace");
        Check(!ResolveReadinessGate.IsWorkspaceTitle("Project Manager"), "Project Manager title is not workspace");
        Check(!ResolveReadinessGate.IsWorkspaceTitle("DaVinci Resolve Studio - "), "Empty project name after separator is not workspace");
        Check(!ResolveReadinessGate.IsWorkspaceTitle(""), "Empty title is not workspace");

        // 2. Zombie headless Resolve process is ignored
        var gate = new ResolveReadinessGate();
        var zombie = new[] { new ResolveProcessInfo { ProcessId = 20700, StartUtc = now.AddDays(-12), HasStartTime = true } };
        Check(ResolveReadinessGate.LiveProcessIds(zombie, new ResolveWindowInfo[0], now).Length == 0, "12-day-old headless Resolve is ignored as zombie");
        var eval = gate.Evaluate(zombie, new ResolveWindowInfo[0], now);
        Check(eval.State == ResolveLaunchState.NotRunning && !eval.HasLiveProcess, "zombie-only system evaluates as NotRunning");

        // 3. Freshly launched Resolve (before splash) -> StartingOrManager
        var fresh = new[] {
            zombie[0],
            new ResolveProcessInfo { ProcessId = 26360, StartUtc = now.AddSeconds(-1), HasStartTime = true }
        };
        eval = gate.Evaluate(fresh, new ResolveWindowInfo[0], now);
        Check(eval.State == ResolveLaunchState.StartingOrManager && eval.ActiveProcessId == 26360, "fresh process before window is StartingOrManager");

        // 4. Project Manager screen -> StartingOrManager (must not trigger Ready)
        var pmWindows = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio 21", Width = 1280, Height = 800, Visible = true, Enabled = true, Responding = true }
        };
        eval = gate.Evaluate(fresh, pmWindows, now.AddSeconds(20));
        Check(eval.State == ResolveLaunchState.StartingOrManager, "Project Manager screen stays StartingOrManager");

        // 5. Workspace window disabled (modal Project Manager on top) or not responding -> StartingOrManager
        var disabledWs = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio - Demo", Width = 1920, Height = 1040, Visible = true, Enabled = false, Responding = true }
        };
        Check(gate.Evaluate(fresh, disabledWs, now.AddSeconds(21)).State == ResolveLaunchState.StartingOrManager, "disabled workspace under modal stays StartingOrManager");
        var hungWs = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio - Demo", Width = 1920, Height = 1040, Visible = true, Enabled = true, Responding = false }
        };
        Check(gate.Evaluate(fresh, hungWs, now.AddSeconds(22)).State == ResolveLaunchState.StartingOrManager, "non-responding workspace stays StartingOrManager");

        // 6. Workspace window appears -> Settling for 40s, then Ready
        var wsA = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio - 项目A", Width = 1920, Height = 1040, Visible = true, Enabled = true, Responding = true }
        };
        var t0 = now.AddSeconds(25);
        Check(gate.Evaluate(fresh, wsA, t0).State == ResolveLaunchState.Settling, "new workspace enters Settling first");
        Check(gate.Evaluate(fresh, wsA, t0.AddSeconds(39.9)).State == ResolveLaunchState.Settling, "still Settling before 40s");
        Check(gate.Evaluate(fresh, wsA, t0.AddSeconds(40.1)).State == ResolveLaunchState.Ready, "becomes Ready after 40s settle");

        // 7. Minimized workspace stays Ready (so background sync/render keeps working)
        var minimizedWs = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio - 项目A", Width = 160, Height = 28, Visible = true, Minimized = true, Enabled = true, Responding = true }
        };
        Check(gate.Evaluate(fresh, minimizedWs, t0.AddSeconds(41.0)).State == ResolveLaunchState.Ready, "minimized workspace remains Ready");

        // 8. Project switch (title change on same PID) -> Settling for 1.5s, then Ready
        var wsB = new[] {
            new ResolveWindowInfo { ProcessId = 26360, Title = "DaVinci Resolve Studio - 项目B", Width = 1920, Height = 1040, Visible = true, Enabled = true, Responding = true }
        };
        var tSwitch = t0.AddSeconds(50);
        Check(gate.Evaluate(fresh, wsB, tSwitch).State == ResolveLaunchState.Settling, "project switch enters brief Settling");
        Check(gate.Evaluate(fresh, wsB, tSwitch.AddSeconds(1.0)).State == ResolveLaunchState.Settling, "still Settling at 1.0s after switch");
        Check(gate.Evaluate(fresh, wsB, tSwitch.AddSeconds(1.6)).State == ResolveLaunchState.Ready, "becomes Ready after 1.5s switch settle");

        Check(gate.Evaluate(fresh,hungWs,tSwitch.AddSeconds(2)).State==ResolveLaunchState.StartingOrManager,"hang suspends calls");
        Check(gate.Evaluate(fresh,wsB,tSwitch.AddSeconds(12)).State==ResolveLaunchState.Settling,"first response does not trigger a script");
        Check(gate.Evaluate(fresh,wsB,tSwitch.AddSeconds(16.1)).State==ResolveLaunchState.Ready,"resume after recovery");
        Check(ResolveReadinessGate.NeedsProbe(false,1,1) && ResolveReadinessGate.NeedsProbe(true,1,2) && !ResolveReadinessGate.NeedsProbe(true,2,2),"probe on process or worker change");
        // 9. Already-running Resolve when toolbox starts -> Ready immediately
        var establishedGate = new ResolveReadinessGate();
        var oldProc = new[] { new ResolveProcessInfo { ProcessId = 30001, StartUtc = now.AddMinutes(-10), HasStartTime = true } };
        var oldWs = new[] { new ResolveWindowInfo { ProcessId = 30001, Title = "DaVinci Resolve Studio - 已开项目", Width = 1920, Height = 1040, Visible = true, Enabled = true, Responding = true } };
        Check(establishedGate.Evaluate(oldProc, oldWs, now).State == ResolveLaunchState.Ready, "already-established Resolve is Ready immediately on toolbox launch");

        // 10. Adaptive poll delays and failure backoff
        Check(ResolveReadinessGate.AfterResponseMs(250,999)==250,"fast sync keeps its cadence");
        Check(ResolveReadinessGate.AfterResponseMs(250,1000)==3000,"slow sync backs off");
        Check(ResolveReadinessGate.AfterResponseMs(0,5000)==8000,"slow hidden refresh backs off");
        Check(ResolveReadinessGate.AfterResponseMs(250,10)==250,"fast response restores cadence");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.NotRunning, false, false, false, false, false, 0) == 2000, "not running polls every 2000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.StartingOrManager, false, false, false, false, false, 0) == 1500, "starting/manager polls every 1500ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, true, true, false, false, false, 0) == 250, "checking sync polls every 250ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, true, false, false, false, 0) == 1000, "running sync polls every 1000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, true, false, false, 0) == 1000, "rendering polls every 1000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, true, false, 0) == 1000, "active export polls every 1000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, false, true, 0) == 1000, "active media sort polls every 1000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, false, false, 0) == 2500, "idle connected polls every 2500ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, false, false, 1) == 3000, "1st failure backs off to 3000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, false, false, 2) == 5000, "2nd failure backs off to 5000ms");
        Check(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, false, false, false, false, false, 5) == 8000, "3rd+ failure caps backoff at 8000ms");

        Console.WriteLine("PASS: ResolveReadinessSpec (" + checks + " checks)");
        return 0;
    }
}
