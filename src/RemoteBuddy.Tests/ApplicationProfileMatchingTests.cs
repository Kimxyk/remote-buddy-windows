// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Reflection;
using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Core.Models;
using Xunit;

namespace RemoteBuddy.Tests;

public class ApplicationProfileMatchingTests
{
    [Fact]
    public void Matches_ByPackageFamilyName_SurvivesExecutablePathChange()
    {
        var profile = new ApplicationButtonProfile
        {
            ExecutablePath = @"C:\Program Files\WindowsApps\OpenAI.Codex_oldhash\app\ChatGPT.exe",
            PackageFamilyName = "OpenAI.Codex_2p2nqsd0c76g0"
        };

        Assert.True(profile.Matches(
            @"C:\Program Files\WindowsApps\OpenAI.Codex_newhash\app\ChatGPT.exe",
            "OpenAI.Codex_2p2nqsd0c76g0"));

        Assert.False(profile.Matches(
            @"C:\Program Files\WindowsApps\OpenAI.Codex_newhash\app\ChatGPT.exe",
            "SomeOtherApp_abcdefghijklm"));
    }

    [Fact]
    public void Matches_FallsBackToPath_ForLegacyAndUnpackagedApps()
    {
        const string path = @"C:\Tools\MyApp.exe";
        var legacy = new ApplicationButtonProfile { ExecutablePath = path };
        Assert.True(legacy.Matches(path.ToUpperInvariant()));
        Assert.True(legacy.Matches(path, "SomePackage_abc"));
        Assert.False(legacy.Matches(@"C:\Tools\Other.exe"));
    }

    [Fact]
    public void GetPackageFamilyNameFromPath_ParsesPackagedAppPath()
    {
        string windowsApps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        string path = Path.Combine(windowsApps, "OpenAI.Codex_2p2nqsd0c76g0", "app", "ChatGPT.exe");

        Assert.Equal("OpenAI.Codex_2p2nqsd0c76g0",
            ApplicationButtonProfile.GetPackageFamilyNameFromPath(path));
        Assert.Null(ApplicationButtonProfile.GetPackageFamilyNameFromPath(@"C:\Tools\App.exe"));
    }

    [Fact]
    public void TryReadPackageFamilyName_ReturnsStableId_ForRunningPackagedApp()
    {
        var type = typeof(MappingViewModel).Assembly
            .GetType("RemoteBuddy.App.Services.ForegroundApplication");
        Assert.NotNull(type);

        var method = type!.GetMethod("TryReadPackageFamilyName", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        using var process = Process.GetProcessesByName("ChatGPT").FirstOrDefault();
        if (process == null)
        {
            // The packaged app is not running on this machine; nothing to assert.
            return;
        }

        string? familyName = method!.Invoke(null, [(uint)process.Id]) as string;
        Assert.Equal("OpenAI.Codex_2p2nqsd0c76g0", familyName);
    }
}
