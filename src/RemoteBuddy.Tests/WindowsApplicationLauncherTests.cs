// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.Services;
using RemoteBuddy.Core.Models;
using Xunit;

namespace RemoteBuddy.Tests;

public sealed class WindowsApplicationLauncherTests
{
    [Fact]
    public void PackagedApplicationUsesItsStableIdEvenWhenTheOldExecutableIsGone()
    {
        var profile = new CustomApplicationProfile
        {
            ApplicationUserModelId = "Vendor.Editor_abcd123456789!Editor",
            ExecutablePath = @"C:\Program Files\WindowsApps\Vendor.Editor_1.0.0.0_x64__abcd123456789\Editor.exe"
        };
        string? target = null;
        bool accepted = WindowsApplicationLauncher.LaunchOrActivateCustom(profile,
            (path, _) => { target = path; return true; });

        Assert.True(accepted);
        Assert.Equal(@"shell:AppsFolder\Vendor.Editor_abcd123456789!Editor", target);
    }

    [Theory]
    [InlineData("shell:AppsFolder")]
    [InlineData(@"Vendor.App_abcd123456789!Wrong\Path")]
    [InlineData("Vendor.App_abcd123456789!")]
    public void InvalidPackagedApplicationIdIsNotLaunched(string appId)
    {
        var profile = new CustomApplicationProfile { ApplicationUserModelId = appId };
        var failures = new List<string>();
        bool accepted = WindowsApplicationLauncher.LaunchOrActivateCustom(
            profile, (_, _) => throw new InvalidOperationException("Unexpected launch"), failures.Add);

        Assert.False(accepted);
        Assert.Single(failures);
    }

    [Theory]
    [InlineData(true, @"C:\Program Files\Example\Example.exe")]
    [InlineData(true, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Example.lnk")]
    [InlineData(true, "https://example.com/")]
    [InlineData(true, "ms-settings:bluetooth")]
    [InlineData(false, @"C:\Program Files\Example\Example.exe")]
    public void ShellTargetUsesOnlyTheLauncherForTheCurrentElevation(bool isElevated, string target)
    {
        var explorerTargets = new List<string>();
        var directTargets = new List<string>();

        bool accepted = WindowsApplicationLauncher.TryOpenShellTarget(
            target, "open test target", () => isElevated, explorerTargets.Add, directTargets.Add);

        Assert.True(accepted);
        Assert.Equal(isElevated ? [target] : Array.Empty<string>(), explorerTargets);
        Assert.Equal(isElevated ? Array.Empty<string>() : [target], directTargets);
    }

    [Fact]
    public void ExplorerFailureDoesNotStartTargetDirectly()
    {
        var directTargets = new List<string>();
        var failures = new List<string>();

        bool accepted = WindowsApplicationLauncher.TryOpenShellTarget(
            "https://example.com/",
            "open test URL",
            () => true,
            _ => throw new InvalidOperationException("Desktop Shell is unavailable."),
            directTargets.Add,
            failures.Add);

        Assert.False(accepted);
        Assert.Empty(directTargets);
        Assert.Equal("Desktop Shell is unavailable.", Assert.Single(failures));
    }

    [Fact]
    public void ElevatedDesktopExplorerFallsBackToDirectStart()
    {
        var directTargets = new List<string>();
        var failures = new List<string>();

        bool accepted = WindowsApplicationLauncher.TryOpenShellTarget(
            "https://example.com/",
            "open test URL",
            () => true,
            _ => throw new ElevatedDesktopShellException(),
            directTargets.Add,
            failures.Add);

        Assert.True(accepted);
        Assert.Equal(["https://example.com/"], directTargets);
        Assert.Empty(failures);
    }

    [Fact]
    public void ElevatedDesktopFallbackReportsDirectStartFailure()
    {
        var failures = new List<string>();

        bool accepted = WindowsApplicationLauncher.TryOpenShellTarget(
            "https://example.com/",
            "open test URL",
            () => true,
            _ => throw new ElevatedDesktopShellException(),
            _ => throw new InvalidOperationException("No handler."),
            failures.Add);

        Assert.False(accepted);
        Assert.Equal("No handler.", Assert.Single(failures));
    }

    [Fact]
    public void UnknownElevationDoesNotStartTarget()
    {
        var launchedTargets = new List<string>();

        bool accepted = WindowsApplicationLauncher.TryOpenShellTarget(
            "https://example.com/",
            "open test URL",
            () => throw new InvalidOperationException("Process elevation could not be read."),
            launchedTargets.Add,
            launchedTargets.Add);

        Assert.False(accepted);
        Assert.Empty(launchedTargets);
    }
}
