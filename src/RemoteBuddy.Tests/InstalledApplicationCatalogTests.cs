// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.Services;
using Xunit;

namespace RemoteBuddy.Tests;

public class InstalledApplicationCatalogTests
{
    [Fact]
    public void GetInstalledApplications_ReturnsWellFormedEntries()
    {
        // Call the internal catalog directly (InternalsVisibleTo is configured).
        // Do not assert NotEmpty: a minimal CI image may have no discoverable apps.
        var apps = InstalledApplicationCatalog.GetInstalledApplications(forceRefresh: true);

        foreach (var app in apps)
        {
            Assert.False(string.IsNullOrWhiteSpace(app.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(app.ExecutablePath));
            // Entries may live under WindowsApps, which a standard user cannot
            // stat; a rooted, .exe-suffixed path is all we can assert here.
            Assert.True(Path.IsPathRooted(app.ExecutablePath), $"Not a rooted path: {app.ExecutablePath}");
            Assert.True(string.Equals(Path.GetExtension(app.ExecutablePath), ".exe", StringComparison.OrdinalIgnoreCase),
                $"Not an executable: {app.ExecutablePath}");
        }
    }
}
