// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Xml.Linq;
using RemoteBuddy.Platform.Windows.Services;
using Xunit;

namespace RemoteBuddy.Tests;

public sealed class StartupServiceTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Fact]
    public void SignInTaskRunsElevatedForTheUserWithoutTimeOrBatteryLimits()
    {
        const string exe = @"D:\Tools\Remote Buddy & Co\RemoteBuddy.App.exe";
        var doc = XDocument.Parse(StartupService.BuildTaskXml(exe, @"CORP\alice"));

        Assert.Equal("HighestAvailable", doc.Descendants(Ns + "RunLevel").Single().Value);
        Assert.Equal("InteractiveToken", doc.Descendants(Ns + "LogonType").Single().Value);
        Assert.All(doc.Descendants(Ns + "UserId"), user => Assert.Equal(@"CORP\alice", user.Value));
        Assert.Single(doc.Descendants(Ns + "LogonTrigger"));
        Assert.Equal("PT0S", doc.Descendants(Ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("false", doc.Descendants(Ns + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal("false", doc.Descendants(Ns + "StopIfGoingOnBatteries").Single().Value);
        Assert.Equal("IgnoreNew", doc.Descendants(Ns + "MultipleInstancesPolicy").Single().Value);
        Assert.Equal("--minimized", doc.Descendants(Ns + "Arguments").Single().Value);
        Assert.Equal(@"D:\Tools\Remote Buddy & Co", doc.Descendants(Ns + "WorkingDirectory").Single().Value);
    }

    [Fact]
    public void TaskCommandRoundTripsThroughTheTaskXml()
    {
        const string exe = @"C:\Users\a b\Remote<Buddy>\RemoteBuddy.App.exe";
        Assert.Equal(exe, StartupService.ExtractTaskCommand(StartupService.BuildTaskXml(exe, "PC\\user")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions /></Task>")]
    public void UnreadableTaskXmlHasNoCommand(string xml)
    {
        Assert.Null(StartupService.ExtractTaskCommand(xml));
    }
}
