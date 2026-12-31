using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Voidstrap.Utility;

internal static class MacRobloxProcesses
{
    internal readonly record struct Snapshot(IReadOnlyList<int> GamePids, IReadOnlyList<int> MenuBarHelpers)
    {
        public bool GameRunning => GamePids.Count > 0;
    }

    internal static bool IsGameRunning() => Scan().GameRunning;

    internal static void CloseIdleMenuBarHelpers()
    {
        Snapshot snapshot = Scan();
        if (snapshot.GameRunning || snapshot.MenuBarHelpers.Count == 0)
            return;
        foreach (int pid in snapshot.MenuBarHelpers)
        {
            try
            {
                using Process helper = Process.GetProcessById(pid);
                helper.Kill();
                helper.WaitForExit(3000);
                App.Logger?.WriteLine("MacRobloxProcesses", $"Closed the idle Roblox menu bar helper {pid} so the launch starts a fresh Roblox");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
            }
        }
    }

    internal static Snapshot Scan()
    {
        List<int> helpers = [];
        List<int> games = [];
        if (!OperatingSystem.IsMacOS())
            return new Snapshot(games, helpers);
        try
        {
            using Process ps = new()
            {
                StartInfo = new ProcessStartInfo("/bin/ps", "-axo pid=,stat=,args=")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            ps.Start();
            Task<string> outputTask = ps.StandardOutput.ReadToEndAsync();
            if (!ps.WaitForExit(3000))
            {
                try
                {
                    if (!ps.HasExited)
                    {
                        ps.Kill(entireProcessTree: true);
                        ps.WaitForExit(1000);
                    }
                }
                catch (Exception stopException) when (stopException is InvalidOperationException or Win32Exception)
                {
                    App.Logger?.WriteLine("MacRobloxProcesses", "The timed-out process scan could not be stopped: " + stopException.Message);
                }
                try
                {
                    outputTask.Wait(TimeSpan.FromSeconds(1));
                }
                catch (Exception readException) when (readException is AggregateException or InvalidOperationException)
                {
                }
                throw new TimeoutException("The macOS process scan did not finish within three seconds");
            }
            string output = outputTask.GetAwaiter().GetResult();
            string executable = "/Contents/MacOS/" + Platform.RobloxPlayerProcessName;
            foreach (string raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = raw.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3 || !int.TryParse(parts[0], out int pid) || parts[1].StartsWith('Z'))
                    continue;
                string args = parts[2];
                int end = args.IndexOf(executable, StringComparison.Ordinal);
                if (end < 0 || (end + executable.Length < args.Length && args[end + executable.Length] != ' '))
                    continue;
                if (args.Contains("-launchToTray", StringComparison.Ordinal))
                    helpers.Add(pid);
                else
                    games.Add(pid);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or TimeoutException)
        {
            App.Logger?.WriteLine("MacRobloxProcesses", "The Roblox processes could not be listed: " + ex.Message);
            foreach (Process process in Process.GetProcessesByName(Platform.RobloxPlayerProcessName))
            {
                games.Add(process.Id);
                process.Dispose();
            }
        }
        return new Snapshot(games, helpers);
    }
}
