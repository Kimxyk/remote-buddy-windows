// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using RemoteBuddy.App.Services;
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
    public void GetPackageFamilyNameFromPath_ParsesVersionedPackagedAppPath()
    {
        string windowsApps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        // Real WindowsApps folder names include version and architecture before
        // the double underscore that separates the publisher id.
        string path = Path.Combine(
            windowsApps, "OpenAI.Codex_26.1123.12889.0_x64__2p2nqsd0c76g0", "app", "ChatGPT.exe");

        Assert.Equal("OpenAI.Codex_2p2nqsd0c76g0",
            ApplicationButtonProfile.GetPackageFamilyNameFromPath(path));
        Assert.Null(ApplicationButtonProfile.GetPackageFamilyNameFromPath(@"C:\Tools\App.exe"));
    }

    [Theory]
    [InlineData("OpenAI.Codex_26.1123.12889.0_x64__2p2nqsd0c76g0", "OpenAI.Codex_2p2nqsd0c76g0")]
    [InlineData("Microsoft.WindowsTerminal_1.19.10821.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe")]
    [InlineData("SomeApp_1.0.0.0_neutral__abc123", "SomeApp_abc123")]
    [InlineData("OpenAI.Codex_2p2nqsd0c76g0", null)]
    public void ParseWindowsAppsFolderName_ExtractsPfnWithoutVersion(string folderName, string? expected)
    {
        Assert.Equal(expected, ApplicationButtonProfile.ParseWindowsAppsFolderName(folderName));
    }

    [Fact]
    public void Matches_StaleVersionedPfn_FailsAfterAppUpdate_ButRepairedPfnSurvives()
    {
        const string oldPath = @"C:\Program Files\WindowsApps\OpenAI.Codex_26.1123.12889.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe";
        const string newPath = @"C:\Program Files\WindowsApps\OpenAI.Codex_27.0.0.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe";
        const string realPfn = "OpenAI.Codex_2p2nqsd0c76g0";

        var stale = new ApplicationButtonProfile
        {
            ExecutablePath = oldPath,
            PackageFamilyName = "OpenAI.Codex_26.1123.12889.0_x64__2p2nqsd0c76g0"
        };
        // After an update the path changes, and the stale versioned PFN never
        // equals the identity reported by GetPackageFamilyName.
        Assert.False(stale.Matches(newPath, realPfn));

        // ConfigService repairs the PFN from the exe path on load; the repaired
        // profile keeps matching even though the exe path changed.
        stale.PackageFamilyName = ApplicationButtonProfile.GetPackageFamilyNameFromPath(oldPath);
        Assert.Equal(realPfn, stale.PackageFamilyName);
        Assert.True(stale.Matches(newPath, realPfn));
    }

    [Fact]
    public void TryReadPackageFamilyName_ReturnsPackagedIdentity_WhenProcessIsPackaged()
    {
        // A packaged process is not guaranteed on CI; assert the shape of the
        // result instead of a hardcoded product name so the test stays portable.
        var process = Process.GetProcesses()
            .FirstOrDefault(p => p.ProcessName.Contains("Codex", StringComparison.OrdinalIgnoreCase) ||
                                 p.ProcessName.Contains("ChatGPT", StringComparison.OrdinalIgnoreCase));
        if (process == null) return; // no packaged app running on this machine

        using (process)
        {
            string? familyName = ForegroundApplication.TryReadPackageFamilyName((uint)process.Id);
            if (familyName == null) return; // process exists but is unpackaged
            Assert.Contains('_', familyName);
            Assert.False(string.IsNullOrWhiteSpace(familyName.Split('_')[0]));
        }
    }
}
