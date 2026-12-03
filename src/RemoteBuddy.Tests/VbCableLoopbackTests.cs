// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using NAudio.CoreAudioApi;
using RemoteBuddy.Platform.Windows.Audio;
using Xunit;

namespace RemoteBuddy.Tests;

public class VbCableLoopbackTests
{
    [Fact]
    public void EndpointResolutionUsesAdapterIdentityAndSelectsOneCompletePair()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var (input, output) = VirtualAudioAuditor.SelectCableEndpoints(
            [
                new("a-render", "VB-Audio Virtual Cable", first, DeviceState.Active),
                new("b-renamed", "VB-Audio Virtual Cable", second, DeviceState.Active),
                new("unrelated", "CABLE Input", second, DeviceState.Active)
            ],
            [
                new("a-disabled", "VB-Audio Virtual Cable", first, DeviceState.Disabled),
                new("b-renamed-output", "VB-Audio Virtual Cable", second, DeviceState.Active)
            ]);

        Assert.Equal("b-renamed", input?.Id);
        Assert.Equal("b-renamed-output", output?.Id);
    }

    [Fact]
    public void EndpointResolutionDoesNotCrossPairMismatchedOrAmbiguousEndpoints()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        VirtualAudioAuditor.CableEndpoint render = new("render", "VB-Audio Virtual Cable", first, DeviceState.Active);
        VirtualAudioAuditor.CableEndpoint capture = new("capture", "VB-Audio Virtual Cable", second, DeviceState.Active);

        Assert.Null(VirtualAudioAuditor.SelectCableEndpoints([render], [capture]).Output);
        Assert.Null(VirtualAudioAuditor.SelectCableEndpoints(
            [render], [capture with { ContainerId = null }, capture with { Id = "another", ContainerId = null }]).Output);
        Assert.Equal(DeviceState.Disabled, VirtualAudioAuditor.SelectCableEndpoints(
            [render], [capture with { ContainerId = first, State = DeviceState.Disabled }]).Output?.State);
        Assert.Equal("capture", VirtualAudioAuditor.SelectCableEndpoints(
            [render with { ContainerId = null }], [capture with { ContainerId = null }]).Output?.Id);
    }

    [Fact]
    public void CorrelationFindsDelayedAndAttenuatedTestTone()
    {
        short[] tone = VbCableLoopbackProbe.CreateTestTone();
        var captured = new short[12000];
        var noise = new Random(100);
        for (int i = 0; i < captured.Length; i++)
        {
            captured[i] = (short)noise.Next(-32, 33);
        }
        for (int i = 0; i < tone.Length; i++)
        {
            captured[2891 + i] += (short)(tone[i] / 4);
        }

        Assert.InRange(VbCableLoopbackProbe.FindCorrelation(tone, captured), 0.95, 1.001);
    }

    [Fact]
    public void CorrelationRejectsSilenceAndUnrelatedAudio()
    {
        short[] tone = VbCableLoopbackProbe.CreateTestTone();
        var captured = new short[12000];
        Assert.Equal(0, VbCableLoopbackProbe.FindCorrelation(tone, captured));

        for (int i = 0; i < captured.Length; i++)
        {
            captured[i] = (short)(10000 * Math.Sin(2 * Math.PI * 800 * i / 16000));
        }

        Assert.InRange(VbCableLoopbackProbe.FindCorrelation(tone, captured), 0, 0.5);
        Assert.Equal(0, VbCableLoopbackProbe.FindCorrelation(tone, captured.AsSpan(0, tone.Length - 1)));
    }

    [Fact]
    public async Task ProbeDefersWhileVoicePlaybackOwnsTheCable()
    {
        VbCableLoopbackProbe.BeginVoicePlayback();
        try
        {
            Assert.Equal(CableLoopbackResult.VoiceBusy, await VbCableLoopbackProbe.RunAsync());
        }
        finally
        {
            VbCableLoopbackProbe.EndVoicePlayback();
        }
    }
}
