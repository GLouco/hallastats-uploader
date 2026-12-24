using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace HallaStatsUploader;

/// <summary>
/// One-download install: the first time the exe runs from anywhere else (Downloads, Desktop…), it copies itself to
/// %LocalAppData%\HallaStats\HallaStatsUploader.exe, starts that copy and exits, so deleting the download later changes
/// nothing. Running a newer download again hands over to it: the installed copy is asked to quit, then replaced.
/// Never relocates under a debugger, from a bin\Debug or bin\Release build folder, or with --portable / --no-install.
/// Any failure is logged and the app simply keeps running from where it is. Settings, token and upload history stay in
/// Config.Home (%AppData%\HallaStatsUploader), which never depended on the download folder.
/// </summary>
static class Installer
{
    public const string InstalledFlag = "--installed-from-copy";
    /// <summary>Passed by Updater.cs to the version it just downloaded: if that can't be installed, the old one starts again.</summary>
    public const string UpdateFlag = "--update";
    /// <summary>A test copy (HALLASTATS_UPLOADER_HOME) has its own names, so it never talks to or replaces the real app.</summary>
    static readonly string Scope = Config.IsTestHome ? "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(Config.Home).ToLowerInvariant())))[..12] : "";
    /// <summary>Set by a newer copy that is about to replace this one: the tray app quits when it is signalled.</summary>
    public static readonly string QuitEventName = @"Local\HallaStatsUploader.Quit" + Scope;
    /// <summary>Set when the user launches the exe again while it's already in the tray: brings MainForm to front.</summary>
    public static readonly string ShowEventName = @"Local\HallaStatsUploader.Show" + Scope;
    public static readonly string MutexName = @"Local\HallaStatsUploader.Single" + Scope;

    public static void SignalRunningInstanceToShow()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var ev))
                using (ev) ev.Set();
        }
        catch { }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "HallaStatsUploader";

    public static string Dir => Config.IsTestHome ? Path.Combine(Config.Home, "app") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HallaStats");
    public static string InstalledExe => Path.Combine(Dir, "HallaStatsUploader.exe");

    /// <summary>Portable / developer runs: no self-install and no automatic startup changes.</summary>
    public static bool IsPortable(string[] args)
    {
        if (Debugger.IsAttached) return true;
        if (args.Any(a => a.Equals("--portable", StringComparison.OrdinalIgnoreCase) || a.Equals("--no-install", StringComparison.OrdinalIgnoreCase))) return true;
        var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
        var parts = dir.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < parts.Length; i++)
            if (parts[i].Equals("bin", StringComparison.OrdinalIgnoreCase) &&
                (parts[i + 1].Equals("Debug", StringComparison.OrdinalIgnoreCase) || parts[i + 1].Equals("Release", StringComparison.OrdinalIgnoreCase)))
                return true;
        return false;
    }

    public static bool RunningInstalled => SamePath(Environment.ProcessPath, InstalledExe);

    /// <summary>Returns true when the installed copy was started and this process should exit now.</summary>
    public static bool TryRelocate(string[] args)
    {
        var self = Environment.ProcessPath;
        if (self == null || IsPortable(args) || args.Contains(InstalledFlag) || RunningInstalled) return false;
        try
        {
            Directory.CreateDirectory(Dir);
            StopRunningCopy();
            CopyExe(self, InstalledExe);
            var psi = new ProcessStartInfo(InstalledExe) { UseShellExecute = false, WorkingDirectory = Dir };
            psi.ArgumentList.Add(InstalledFlag);
            if (args.Contains("--minimized")) psi.ArgumentList.Add("--minimized");
            Process.Start(psi);
            Log.Write($"installed to {InstalledExe} from {self}; handed over");
            return true;
        }
        catch (Exception e)
        {
            if (args.Contains(UpdateFlag) && File.Exists(InstalledExe))
            {
                // the old exe is only replaced in one move at the very end, so it is still whole
                Log.Write($"update failed, starting the old version again: {e.Message}");
                try { Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = false, WorkingDirectory = Dir }); return true; } catch { }
            }
            Log.Write($"self-install failed, running from {self} instead: {e.Message}");
            return false;
        }
    }

    /// <summary>Asks a running tray app (any version) to quit and waits until the single-instance mutex is free.</summary>
    static void StopRunningCopy()
    {
        if (MutexFree(0)) return;
        try { if (EventWaitHandle.TryOpenExisting(QuitEventName, out var ev)) using (ev) ev.Set(); } catch { }
        if (MutexFree(5000)) return;
        if (Config.IsTestHome) throw new IOException("the running test copy didn't close");
        // v0.1.x doesn't listen for the quit signal: close it the hard way (it only watches a folder, nothing to lose)
        var me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("HallaStatsUploader").Concat(Process.GetProcessesByName("HallaStats-Uploader")))
        {
            using (p)
            {
                if (p.Id == me) continue;
                try { p.Kill(); p.WaitForExit(5000); Log.Write($"closed older running copy (pid {p.Id})"); } catch { }
            }
        }
        MutexFree(3000);
    }

    /// <summary>Waits up to ms for the single-instance mutex (taking and releasing it). An abandoned mutex counts as free.</summary>
    static bool MutexFree(int ms)
    {
        using var m = new Mutex(false, MutexName);
        try
        {
            if (!m.WaitOne(ms)) return false;
        }
        catch (AbandonedMutexException) { }
        m.ReleaseMutex();
        return true;
    }

    /// <summary>Copies the exe's bytes to a temp file next to the target, then swaps it in (retrying briefly while the
    /// old file is still locked by a process that is exiting). Copying the bytes (not File.Copy) leaves the browser's
    /// "downloaded from the internet" stream on the original download only.</summary>
    static void CopyExe(string from, string to)
    {
        var tmp = to + ".new";
        using (var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            src.CopyTo(dst);
        for (var i = 0; ; i++)
        {
            try { File.Move(tmp, to, overwrite: true); return; }
            catch (Exception) when (i < 20) { Thread.Sleep(250); }
        }
    }

    /// <summary>
    /// Start-with-Windows bookkeeping on every launch (not in portable mode): the first run turns it on and says so,
    /// later runs keep the Run entry pointing at the exe that is actually running (the installed one), and a user who
    /// turned it off stays off. Returns true on the first run, so the tray can show the "starts with Windows" note.
    /// </summary>
    public static bool InitAutostart(Config cfg)
    {
        var first = !cfg.AutoStartInitialized;
        if (first)
        {
            cfg.StartWithWindows = true;
            cfg.AutoStartInitialized = true;
            cfg.Save();
            Log.Write("first run: Start with Windows turned on (tray menu turns it off)");
        }
        try { ApplyStartup(cfg.StartWithWindows); }
        catch (Exception e) { Log.Write($"startup entry not updated: {e.Message}"); }
        return first;
    }

    static string RunCommand => $"\"{Environment.ProcessPath}\" --minimized";

    /// <summary>Writes (or fixes) the HKCU Run entry for the running exe, or removes it.</summary>
    public static void ApplyStartup(bool on)
    {
        if (Config.IsTestHome) return;
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (!on) { k.DeleteValue(RunName, throwOnMissingValue: false); return; }
        if (k.GetValue(RunName) as string == RunCommand) return;
        k.SetValue(RunName, RunCommand);
        Log.Write($"startup entry set to {RunCommand}");
    }

    public static bool StartupEntryExists()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string;
    }

    static bool SamePath(string? a, string? b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
