// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Win32;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Platform.Windows.Input;

/// <summary>
/// Reads Windows Bluetooth driver (BthPort) registry settings
/// required for real-time ETW event capture of Chromecast (G9N9N) button ACL frames.
/// </summary>
public static class BthPortRegistryHelper
{
    private const string BthPortParametersKey = @"SYSTEM\CurrentControlSet\Services\BthPort\Parameters";
    private const string EtwLogSensitiveData = "EtwLogSensitiveData";
    private const string MaxEtwBytes = "MaxEtwBytes";
    private const string EtwDropLargeEvents = "EtwDropLargeEvents";

    public static bool IsConfigured()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(BthPortParametersKey, false);
            if (key == null) return false;

            object? sensitive = key.GetValue(EtwLogSensitiveData);
            object? maxBytes = key.GetValue(MaxEtwBytes);
            object? dropLarge = key.GetValue(EtwDropLargeEvents);

            bool sensitiveOk = sensitive is int s && s == 1;
            bool maxBytesOk = maxBytes is int m && m >= 1024;
            bool dropLargeOk = dropLarge is int d && d == 0;

            return sensitiveOk && maxBytesOk && dropLargeOk;
        }
        catch (Exception ex)
        {
            AppLogger.Debug($"Failed to check BthPort registry settings: {ex.Message}", "BthPortRegistryHelper");
            return false;
        }
    }
}
