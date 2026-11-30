// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.App.Services;

internal static class ActionFeedback
{
    public static event Action<string, string>? Failed;

    public static void ReportFailure(string action, string reason) => Failed?.Invoke(action, reason);
}
