using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Voidstrap.Models.Persistable;
using Voidstrap.Extensions;

namespace Voidstrap.Utility;

internal sealed class MacTasxOptimizer : IDisposable
{
    private const string LogIdent = "MacTasxOptimizer";

    private const int TickIntervalMs = 500;

    private const int ScanEveryTicks = 4;

    private readonly CancellationTokenSource _cancellation = new();

    private readonly HashSet<int> _throttled = [];

    private readonly HashSet<(int ProcessId, bool Background)> _loggedFailures = [];

    private Task? _loop;

    private int _started;

    private bool _disposed;

    public static bool ShouldRun(AppSettings? settings) => Platform.IsMacOS && settings != null && settings.TasxOptimization;

    public void Start()
    {
        if (_disposed || !OperatingSystem.IsMacOS() || Interlocked.Exchange(ref _started, 1) != 0)
            return;
        App.Logger.WriteLine(LogIdent, "TASX optimization started");
        _loop = Task.Run(() => RunAsync(_cancellation.SafeToken()));
    }

    private async Task RunAsync(CancellationToken token)
    {
        int tick = 0;
        List<int> games = [];
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (tick % ScanEveryTicks == 0)
                {
                    games = [.. MacRobloxProcesses.Scan().GamePids];
                    Forget(games);
                }
                Apply(games, Voidstrap.Platform.MacOS.MacOSOverlayWindow.FrontmostWindowOwner());
                tick++;
                await Task.Delay(TickIntervalMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "Optimizer loop failed: " + ex.Message);
        }
        finally
        {
            ReleaseAll();
        }
    }

    private void Apply(List<int> games, int frontmost)
    {
        if (frontmost <= 0)
        {
            RestoreTrackedBackgroundProcesses();
            return;
        }

        foreach (int pid in games)
        {
            bool background = pid != frontmost;
            if (_throttled.Contains(pid) == background)
                continue;

            if (!Voidstrap.Platform.MacOS.MacOSProcessPolicy.SetBackground(pid, background))
            {
                if (_loggedFailures.Add((pid, background)))
                    App.Logger.WriteLine(LogIdent, $"Roblox {pid} could not be {(background ? "throttled" : "restored to foreground priority")}; the change will be retried");
                continue;
            }

            _loggedFailures.Remove((pid, background));
            if (background)
                _throttled.Add(pid);
            else
                _throttled.Remove(pid);

            App.Logger.WriteLine(LogIdent, background ? $"Roblox {pid} is in the background, throttled it" : $"Roblox {pid} is focused, running at full speed");
        }
    }

    private void Forget(List<int> games)
    {
        List<int> gone = [];
        foreach (int pid in _throttled)
        {
            if (!games.Contains(pid))
                gone.Add(pid);
        }
        foreach (int pid in gone)
        {
            _throttled.Remove(pid);
            _loggedFailures.RemoveWhere(failure => failure.ProcessId == pid);
        }
    }

    private void RestoreTrackedBackgroundProcesses()
    {
        foreach (int pid in new List<int>(_throttled))
        {
            if (Voidstrap.Platform.MacOS.MacOSProcessPolicy.SetBackground(pid, false))
            {
                _throttled.Remove(pid);
                _loggedFailures.Remove((pid, false));
                App.Logger.WriteLine(LogIdent, $"Roblox {pid} restored to foreground priority because the frontmost app could not be determined");
            }
            else if (_loggedFailures.Add((pid, false)))
            {
                App.Logger.WriteLine(LogIdent, $"Roblox {pid} could not be restored after foreground detection failed; restoration will be retried");
            }
        }
    }

    private void ReleaseAll()
    {
        RestoreTrackedBackgroundProcesses();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cancellation.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _cancellation.Dispose();
        GC.SuppressFinalize(this);
    }
}
