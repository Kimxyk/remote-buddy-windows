// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RemoteBuddy.Core.Diagnostics;

/// <summary>
/// Captures a redacted Windows runtime environment and diagnostic summary for troubleshooting
/// and clipboard export, matching the macOS diagnostic export format.
/// </summary>
public sealed record WindowsDiagnosticSnapshot(
    string AppVersion,
    string OsVersion,
    string Architecture,
    bool IsAdministrator,
    bool RemoteConnected,
    int ConnectedRemoteCount,
    string RemoteModel,
    string VirtualMicrophoneStatus,
    string CableOutputStatus,
    string EtwCaptureStatus,
    string VoiceTool,
    string VoiceTriggerMode,
    string VoiceShortcutName,
    string PreferredAudioInput,
    bool RuntimeLogEnabled,
    bool RuntimeLogAvailable,
    string RuntimeLogPath,
    long? RuntimeLogSizeBytes,
    DateTimeOffset? GeneratedAt = null)
{
    public DateTimeOffset EffectiveGeneratedAt => GeneratedAt ?? DateTimeOffset.UtcNow;

    public string FormattedLogSize => FormatByteSize(RuntimeLogSizeBytes);

    public string BuildSummary()
    {
        string logFile = string.IsNullOrEmpty(RuntimeLogPath) ? "-" : Path.GetFileName(RuntimeLogPath.Replace('\\', '/'));
        string[] lines =
        [
            "### Remote Buddy 运行环境与诊断信息 / Runtime Diagnostics",
            $"- **应用版本 / App Version:** {AppVersion}",
            $"- **系统版本 / Windows:** {OsVersion} ({Architecture})",
            $"- **管理员权限 / Administrator:** {(IsAdministrator ? "是 (Yes)" : "否 (No)")}",
            $"- **生成时间 / Generated At:** {EffectiveGeneratedAt.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.fffZ}",
            string.Empty,
            "#### 设备与驱动 / Devices & Drivers",
            $"- 遥控器连接 / Remote Connected: {(RemoteConnected ? $"已连接 (Yes, {ConnectedRemoteCount})" : "未连接 (No)")} [{RemoteModel}]",
            $"- 虚拟麦克风驱动 / Virtual Mic Driver: {VirtualMicrophoneStatus} (CABLE Output: {CableOutputStatus})",
            $"- ETW 按键捕获 / ETW Button Capture: {EtwCaptureStatus}",
            string.Empty,
            "#### 配置与集成 / Configuration",
            $"- 语音工具 / Voice Tool: {VoiceTool} ({VoiceTriggerMode})",
            $"- 语音快捷键 / Voice Shortcut: {VoiceShortcutName}",
            $"- 首选录音设备 / Preferred Audio Input: {PreferredAudioInput}",
            string.Empty,
            "#### 诊断日志 / Runtime Logs",
            $"- 日志记录状态 / Logging Enabled: {(RuntimeLogEnabled ? "已开启 (Enabled)" : "已关闭 (Disabled)")}",
            $"- 日志文件状态 / Log Available: {(RuntimeLogAvailable ? $"存在 ({FormattedLogSize})" : "未找到 (Not Found)")}",
            $"- 日志文件名 / Log File: {logFile}"
        ];
        return string.Join(Environment.NewLine, lines);
    }

    public string BuildClipboardText(IReadOnlyList<string>? recentLogLines = null)
    {
        string summary = BuildSummary();
        IReadOnlyList<string> lines = recentLogLines ?? AppLogger.GetRecentLogLines();
        if (lines.Count == 0)
        {
            return summary;
        }

        var sb = new StringBuilder(summary.Length + lines.Count * 96 + 80);
        sb.Append(summary);
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine("### 最近运行日志 / Recent Runtime Log");
        sb.AppendLine();
        sb.AppendLine("~~~text");
        foreach (string line in lines)
        {
            sb.AppendLine(RedactLogLine(line));
        }
        sb.Append("~~~");
        return sb.ToString();
    }

    public string BuildAuditLog() =>
        $"ABOUT DIAGNOSTICS copied app_version={AppVersion} arch={Architecture} " +
        $"admin={IsAdministrator} remote_connected={RemoteConnected} " +
        $"remote_count={ConnectedRemoteCount} remote_model={RemoteModel} " +
        $"driver={VirtualMicrophoneStatus} etw={EtwCaptureStatus}";

    private static readonly Regex WorkerArguments = new(
        @"\bargs\s*[:=].*|--chromecast-worker\b.*|\bRemoteBuddy_ChromecastEtw_\w+", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex LocalPath = new(
        @"(?:\b[a-z]:[\\/]|\\\\|(?<![\w:/])//[^/\s]|\b(?:HID|BTHLEDEVICE|BTHENUM|USB|SWD)\\).*",
        RegexOptions.IgnoreCase);
    private static readonly Regex DeviceIdentifier = new(
        @"(?<![0-9a-f])(?:0x)?(?:[0-9a-f]{12}|(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})(?![0-9a-f])",
        RegexOptions.IgnoreCase);

    private static string RedactLogLine(string line)
    {
        line = WorkerArguments.Replace(line, "[arguments removed]");
        // Paths can contain spaces and punctuation. Remove the remainder of the line
        // rather than guessing where an unquoted path or device instance ID ends.
        line = LocalPath.Replace(line, "[local path removed]");
        return DeviceIdentifier.Replace(line, "[device ID removed]");
    }

    internal static string FormatByteSize(long? bytes)
    {
        if (!bytes.HasValue || bytes.Value <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes.Value;
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }
        return unitIndex == 0
            ? $"{(long)value} B"
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }
}
