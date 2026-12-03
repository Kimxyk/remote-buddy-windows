// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.Services;
using Xunit;

namespace RemoteBuddy.Tests;

public class InstalledApplicationCatalogTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("App/Entry", false)]
    [InlineData("App!Entry", false)]
    [InlineData("App.Entry", true)]
    public void ManifestApplicationRequiresALaunchablePackagedIdentity(string? id, bool valid)
    {
        var application = new System.Xml.Linq.XElement("Application");
        application.SetAttributeValue("Id", id);

        Assert.Equal(valid ? $"Vendor.Editor_abcd123456789!{id}" : null,
            InstalledApplicationCatalog.ResolvePackagedApplicationId("Vendor.Editor_abcd123456789", application));
    }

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

    [Fact]
    public void MergeApplicationFamilies_KeepsRunningExeAndDropsRegistryLauncher()
    {
        // Mirrors WorkBuddy: a registry uninstall entry points at the launcher in
        // the install root, while the running process is the versioned real exe.
        string root = Path.Combine(Path.GetTempPath(), "WorkBuddy");
        var apps = new List<InstalledApplication>
        {
            new("WorkBuddy 5.12.2", Path.Combine(root, "WorkBuddy.exe"), "注册表"),
            new("WorkBuddy-app", Path.Combine(root, "versions", "5.12.2", "WorkBuddy-app.exe"), "进程"),
            new("Other App", Path.Combine(Path.GetTempPath(), "Other", "Other.exe"), "注册表")
        };

        InstalledApplicationCatalog.MergeApplicationFamilies(apps);

        var singleApp = Assert.Single(apps, app => app.DisplayName.Contains("WorkBuddy", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("进程", singleApp.Source);
        Assert.EndsWith("WorkBuddy-app.exe", singleApp.ExecutablePath);
        Assert.Contains(apps, app => app.DisplayName == "Other App");
    }

    [Fact]
    public void MergeApplicationFamilies_KeepsLauncher_WhenAppIsNotRunning()
    {
        string root = Path.Combine(Path.GetTempPath(), "WorkBuddy");
        var apps = new List<InstalledApplication>
        {
            new("WorkBuddy 5.12.2", Path.Combine(root, "WorkBuddy.exe"), "注册表")
        };

        InstalledApplicationCatalog.MergeApplicationFamilies(apps);

        Assert.Single(apps);
    }
}
