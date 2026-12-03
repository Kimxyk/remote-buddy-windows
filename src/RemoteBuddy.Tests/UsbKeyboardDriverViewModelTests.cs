// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Platform.Windows.Input;
using Xunit;

namespace RemoteBuddy.Tests;

public class UsbKeyboardDriverViewModelTests
{
    [Fact]
    public async Task SwitchingAwayAfterPreparationFailureClearsPreviousStatus()
    {
        using var driver = new UsbKeyboardDriverViewModel(
            isAdministrator: () => true, finishVoiceSession: () => { }, prepare: _ => null)
        {
            IsRequired = true
        };
        string idleStatus = driver.StatusMessage;

        await driver.PrepareCommand.ExecuteAsync(null);
        Assert.Contains("准备失败", driver.StatusMessage);

        driver.IsRequired = false;
        driver.IsRequired = true;
        Assert.Equal(idleStatus, driver.StatusMessage);
        Assert.True(driver.PrepareCommand.CanExecute(null));
    }

    [Fact]
    public async Task Prepare_IsExplicitAndLimitedToTheConfiguredTool()
    {
        var keyboard = new TestKeyboard();
        var calls = new List<string>();
        using var driver = new UsbKeyboardDriverViewModel(
            () => true,
            () => calls.Add("end voice"),
            _ => { calls.Add("prepare"); return keyboard; });

        Assert.False(driver.PrepareCommand.CanExecute(null));
        await driver.PrepareCommand.ExecuteAsync(null);
        Assert.Empty(calls);
        Assert.Null(driver.ReadyKeyboard);

        driver.IsRequired = true;
        Assert.True(driver.PrepareCommand.CanExecute(null));
        Assert.Empty(calls);
        Assert.Null(driver.ReadyKeyboard);

        await driver.PrepareCommand.ExecuteAsync(null);
        Assert.Same(keyboard, driver.ReadyKeyboard);
        Assert.False(driver.PrepareCommand.CanExecute(null));

        await driver.DisableCommand.ExecuteAsync(null);
        Assert.Equal(["prepare", "end voice"], calls);
        Assert.Null(driver.ReadyKeyboard);
        Assert.True(keyboard.Disposed);
    }

    [Fact]
    public async Task Prepare_DetachesALateKeyboardAfterChangingTools()
    {
        var keyboard = new TestKeyboard();
        using var canFinishPrepare = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var driver = new UsbKeyboardDriverViewModel(
            () => true, () => { },
            _ =>
            {
                entered.SetResult();
                Assert.True(canFinishPrepare.Wait(TimeSpan.FromSeconds(10)));
                return keyboard;
            }) { IsRequired = true };

        Task preparation = driver.PrepareCommand.ExecuteAsync(null);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(driver.ReadyKeyboard);
            driver.IsRequired = false;
        }
        finally
        {
            canFinishPrepare.Set();
        }

        await preparation;
        Assert.Null(driver.ReadyKeyboard);
        Assert.True(keyboard.Disposed);
    }

    [Fact]
    public async Task Prepare_RequiresElevationForDoubaoAndUsesExplicitRestart()
    {
        bool restarted = false;
        using var driver = new UsbKeyboardDriverViewModel(
            () => false, () => { }, _ => throw new InvalidOperationException("Unexpected driver preparation."),
            () => restarted = true) { IsRequired = true };

        Assert.True(driver.NeedsElevation);
        Assert.Contains("普通用户权限", driver.StatusMessage);
        Assert.False(driver.PrepareCommand.CanExecute(null));
        await driver.PrepareCommand.ExecuteAsync(null);
        Assert.Null(driver.ReadyKeyboard);

        driver.RestartAsAdministratorCommand.Execute(null);
        Assert.True(restarted);
        Assert.False(driver.IsPreparing);
    }

    private sealed class TestKeyboard : IUsbKeyboardSender
    {
        public bool Disposed { get; private set; }
        public bool IsReady => !Disposed;
        public bool SendDown(string shortcut) => throw new NotSupportedException();
        public bool Release() => throw new NotSupportedException();
        public bool SendClick(string shortcut) => throw new NotSupportedException();
        public void Dispose() => Disposed = true;
    }
}
