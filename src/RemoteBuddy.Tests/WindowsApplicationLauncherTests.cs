// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.Services;
using Xunit;

namespace RemoteBuddy.Tests;

public sealed class WindowsApplicationLauncherTests
{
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
