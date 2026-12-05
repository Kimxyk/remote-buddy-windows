// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Platform.Windows.Services;

/// <summary>
/// Launch at sign-in. Doubao/Chatterfly voice shortcuts and BthPort ETW button capture need
/// administrator rights, and the manifest is asInvoker, so a plain HKCU Run entry starts the app
/// without them on a normal UAC machine. When it can, the app registers a per-user Task Scheduler
/// logon task with the highest available run level instead, and keeps the Run key as a fallback.
/// </summary>
public static class StartupService
{
    private const string AppName = "RemoteBuddy";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string TaskName = "Remote Buddy (sign-in)";
    private static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static string? CurrentExecutablePath =>
        Environment.ProcessPath
        ?? Process.GetCurrentProcess().MainModule?.FileName
        ?? Path.Combine(AppContext.BaseDirectory, "RemoteBuddy.exe");

    public static bool IsLaunchAtStartupEnabled() =>
        IsElevatedTaskRegisteredForCurrentExecutable() || IsRunKeyEnabledForCurrentExecutable();

    /// <summary>True when the sign-in task exists and starts this executable.</summary>
    public static bool IsElevatedTaskRegisteredForCurrentExecutable()
    {
        string? currentExe = CurrentExecutablePath;
        if (string.IsNullOrEmpty(currentExe)) return false;
        var (exitCode, output) = RunSchtasks(["/Query", "/TN", TaskName, "/XML"]);
        if (exitCode != 0) return false;
        string? command = ExtractTaskCommand(output);
        return command != null && PathsEqual(command, currentExe);
    }

    /// <summary>
    /// When launch at sign-in is on but only the Run key holds it, and this process is elevated,
    /// move it to the elevated sign-in task so the next sign-in starts with administrator rights.
    /// </summary>
    public static void UpgradeRunKeyToElevatedTaskIfPossible(bool isElevated)
    {
        if (!isElevated || !IsRunKeyEnabledForCurrentExecutable() || IsElevatedTaskRegisteredForCurrentExecutable())
            return;
        if (TryRegisterElevatedTask()) DeleteRunKeyValue();
    }

    private static bool IsRunKeyEnabledForCurrentExecutable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            var val = key?.GetValue(AppName) as string;
            if (string.IsNullOrEmpty(val)) return false;
            string? currentExe = Environment.ProcessPath
                ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                ?? Path.Combine(AppContext.BaseDirectory, "RemoteBuddy.exe");
            if (string.IsNullOrEmpty(currentExe)) return true;

            string? registeredExe = ExtractExecutablePath(val);
            if (string.IsNullOrEmpty(registeredExe)) return false;

            try
            {
                return string.Equals(Path.GetFullPath(registeredExe), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(registeredExe, currentExe, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to query Run registry key: {ex.Message}", "StartupService");
            return false;
        }
    }

    internal static string? ExtractExecutablePath(string? registryValue)
    {
        if (string.IsNullOrWhiteSpace(registryValue)) return null;
        string trimmed = registryValue.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            return endQuote > 1 ? trimmed[1..endQuote].Trim() : null;
        }

        const string minimizedFlag = " --minimized";
        if (trimmed.EndsWith(minimizedFlag, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^minimizedFlag.Length].TrimEnd();
        }

        int exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex >= 0)
        {
            int afterExe = exeIndex + 4;
            if (afterExe == trimmed.Length || char.IsWhiteSpace(trimmed[afterExe]))
            {
                return trimmed[..afterExe].Trim();
            }
        }

        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    public static bool SetLaunchAtStartup(bool enable)
    {
        if (!enable)
        {
            DeleteElevatedTask();
            return DeleteRunKeyValue();
        }

        if (TryRegisterElevatedTask())
        {
            // A Run entry would start a second, unelevated copy first; the elevated task would
            // then exit on the single-instance check.
            DeleteRunKeyValue();
            return true;
        }

        AppLogger.Warn("Elevated sign-in task unavailable; falling back to the Run key (starts without administrator rights).", "StartupService");
        return SetRunKeyValue();
    }

    private static bool SetRunKeyValue()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            string? exePath = CurrentExecutablePath;
            if (key == null || string.IsNullOrEmpty(exePath)) return false;
            key.SetValue(AppName, $"\"{exePath}\" --minimized");
            AppLogger.Info($"Registered startup run key for '{exePath}'", "StartupService");
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Failed to update startup run key: {ex.Message}", ex, "StartupService");
            return false;
        }
    }

    private static bool DeleteRunKeyValue()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            if (key == null) return false;
            if (key.GetValue(AppName) != null)
            {
                key.DeleteValue(AppName, false);
                AppLogger.Info("Removed startup run key", "StartupService");
            }
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Failed to remove startup run key: {ex.Message}", ex, "StartupService");
            return false;
        }
    }

    private static bool TryRegisterElevatedTask()
    {
        string? exePath = CurrentExecutablePath;
        if (string.IsNullOrEmpty(exePath)) return false;
        string userId;
        try { userId = WindowsIdentity.GetCurrent().Name; }
        catch (Exception ex)
        {
            AppLogger.Warn($"Could not read the current user for the sign-in task: {ex.Message}", "StartupService");
            return false;
        }

        string xmlPath = Path.Combine(Path.GetTempPath(), $"remote-buddy-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks reads the task definition as UTF-16.
            File.WriteAllText(xmlPath, BuildTaskXml(exePath, userId), Encoding.Unicode);
            var (exitCode, output) = RunSchtasks(["/Create", "/TN", TaskName, "/XML", xmlPath, "/F"]);
            if (exitCode == 0)
            {
                AppLogger.Info($"Registered elevated sign-in task '{TaskName}' for '{exePath}'", "StartupService");
                return true;
            }
            AppLogger.Warn($"Registering sign-in task failed: exitCode={exitCode}, output='{output.Trim()}'", "StartupService");
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Registering sign-in task failed: {ex.Message}", "StartupService");
            return false;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    private static void DeleteElevatedTask()
    {
        var (queryExit, _) = RunSchtasks(["/Query", "/TN", TaskName]);
        if (queryExit != 0) return;
        var (exitCode, output) = RunSchtasks(["/Delete", "/TN", TaskName, "/F"]);
        if (exitCode == 0) AppLogger.Info($"Removed sign-in task '{TaskName}'", "StartupService");
        else AppLogger.Warn($"Removing sign-in task failed: exitCode={exitCode}, output='{output.Trim()}'", "StartupService");
    }

    internal static string BuildTaskXml(string exePath, string userId)
    {
        string exe = SecurityElement.Escape(exePath);
        string dir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? string.Empty);
        string user = SecurityElement.Escape(userId);
        // ExecutionTimeLimit PT0S: the default (72 h) would stop a long-running tray app.
        // Priority 5: the default task priority (7) runs below normal, which hurts audio latency.
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Start Remote Buddy at sign-in with administrator rights for voice shortcuts and remote button capture.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                  <Delay>PT5S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{exe}</Command>
                  <Arguments>--minimized</Arguments>
                  <WorkingDirectory>{dir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    internal static string? ExtractTaskCommand(string taskXml)
    {
        if (string.IsNullOrWhiteSpace(taskXml)) return null;
        try
        {
            var doc = XDocument.Parse(taskXml.TrimStart('\uFEFF'));
            return doc.Descendants(TaskNs + "Command").FirstOrDefault()?.Value.Trim().Trim('"');
        }
        catch
        {
            return null;
        }
    }

    private static bool PathsEqual(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private static (int ExitCode, string Output) RunSchtasks(IReadOnlyList<string> arguments)
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (string argument in arguments) info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process == null) return (-1, string.Empty);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                try { process.Kill(); } catch { }
                return (-1, "timed out");
            }
            return (process.ExitCode, stdout.Result + stderr.Result);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
