// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RemoteBuddy.App.Services;

internal readonly record struct ForegroundApplication(uint ProcessId, string? ExecutablePath)
{
    public static ForegroundApplication? Capture()
    {
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0) return null;

        return new(processId, ReadExecutablePath(processId));
    }

    public bool IsCurrentApplication()
    {
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0) return false;

        return processId == ProcessId || (ExecutablePath is not null &&
            string.Equals(ExecutablePath, ReadExecutablePath(processId), StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadExecutablePath(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process.IsInvalid) return null;

        var path = new StringBuilder(1024);
        int length = path.Capacity;
        bool found = QueryFullProcessImageNameW(process, 0, path, ref length);
        if (!found && Marshal.GetLastPInvokeError() == 122)
        {
            path.EnsureCapacity(32768);
            length = path.Capacity;
            found = QueryFullProcessImageNameW(process, 0, path, ref length);
        }

        return found ? path.ToString() : null;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags, StringBuilder path, ref int length);
}
