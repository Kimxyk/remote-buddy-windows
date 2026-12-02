// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RemoteBuddy.App.Views;

public partial class ActionFeedbackWindow : Window
{
    private readonly DispatcherTimer _dismissTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private nint _targetWindow;

    public ActionFeedbackWindow()
    {
        InitializeComponent();
        _dismissTimer.Tick += OnDismiss;
    }

    public void ShowMessage(string title, string message, bool isFailure)
    {
        if (IsVisible && ActionTitle.Text == title && FeedbackMessage.Text == message) return;

        _targetWindow = GetForegroundWindow();
        ActionTitle.Text = title;
        FeedbackMessage.Text = message;
        FeedbackCard.BorderBrush = isFailure ? Brushes.Peru : Brushes.SteelBlue;
        Opacity = 0;
        if (!IsVisible) Show();
        UpdateLayout();
        PositionOnTargetMonitor();
        Opacity = 1;
        _dismissTimer.Stop();
        _dismissTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int extendedStyle = -20;
        const int noActivate = 0x08000000;
        const int toolWindow = 0x00000080;
        const int transparent = 0x00000020;
        nint window = new WindowInteropHelper(this).Handle;
        SetWindowLongW(window, extendedStyle, GetWindowLongW(window, extendedStyle) | noActivate | toolWindow | transparent);
    }

    protected override void OnClosed(EventArgs e)
    {
        _dismissTimer.Stop();
        _dismissTimer.Tick -= OnDismiss;
        base.OnClosed(e);
    }

    private void OnDismiss(object? sender, EventArgs e) => Close();

    private void PositionOnTargetMonitor()
    {
        const uint nearestMonitor = 2;
        const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
        const int bottomGap = 24;
        nint window = new WindowInteropHelper(this).Handle;
        nint monitor = MonitorFromWindow(_targetWindow != 0 ? _targetWindow : window, nearestMonitor);
        var info = new MonitorInformation { Size = Marshal.SizeOf<MonitorInformation>() };
        if (!GetMonitorInfoW(monitor, ref info) || !GetWindowRect(window, out var bounds)) return;

        var work = info.WorkArea;
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        int x = work.Left + Math.Max(0, (work.Right - work.Left - width) / 2);
        int y = Math.Max(work.Top, work.Bottom - height - bottomGap);
        SetWindowPos(window, 0, x, y, 0, 0, keepSizeOrderAndFocus);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInformation
    {
        public int Size;
        public NativeRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowLongW(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInformation information);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
