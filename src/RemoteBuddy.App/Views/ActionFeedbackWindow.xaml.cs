// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RemoteBuddy.App.Services;

namespace RemoteBuddy.App.Views;

public partial class ActionFeedbackWindow : Window
{
    private static readonly SolidColorBrush SuccessBorderBrush = CreateBrush(0x2D, 0x6A, 0x42);
    private static readonly SolidColorBrush SuccessGlyphBrush = CreateBrush(0x44, 0xFF, 0x88);
    private static readonly SolidColorBrush StatusGlyphBrush = CreateBrush(0x4D, 0xA6, 0xFF);
    private static readonly SolidColorBrush FailureGlyphBrush = CreateBrush(0xFF, 0xB3, 0x47);

    private readonly DispatcherTimer _dismissTimer = new();
    private readonly Action? _onDismiss;
    private readonly Action? _onRecoveryAction;
    private readonly Func<bool, TimeSpan?>? _onHoverChanged;

    private nint _targetWindow;
    private ActionFeedbackKind _currentKind = ActionFeedbackKind.Status;
    private Guid _currentPresentationId;
    private bool _isHovering;

    public ActionFeedbackWindow()
        : this(null, null, null)
    {
    }

    internal ActionFeedbackWindow(
        Action? onDismiss,
        Action? onRecoveryAction,
        Func<bool, TimeSpan?>? onHoverChanged)
    {
        _onDismiss = onDismiss;
        _onRecoveryAction = onRecoveryAction;
        _onHoverChanged = onHoverChanged;
        InitializeComponent();
        _dismissTimer.Tick += OnDismissTick;
    }

    internal void ShowPresentation(ActionFeedbackPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        if (IsVisible && _currentPresentationId == presentation.Id) return;

        _currentPresentationId = presentation.Id;
        _currentKind = presentation.Kind;
        _targetWindow = GetForegroundWindow();

        ActionTitle.Text = presentation.Title;
        bool hasMessage = !string.IsNullOrWhiteSpace(presentation.Message);
        FeedbackMessage.Text = presentation.Message ?? string.Empty;
        FeedbackMessage.Visibility = hasMessage ? Visibility.Visible : Visibility.Collapsed;

        bool hasRecovery = !string.IsNullOrWhiteSpace(presentation.RecoveryActionText) &&
                           presentation.RecoveryAction != null;
        RecoveryActionButton.Content = presentation.RecoveryActionText ?? string.Empty;
        RecoveryActionPanel.Visibility = hasRecovery ? Visibility.Visible : Visibility.Collapsed;

        switch (presentation.Kind)
        {
            case ActionFeedbackKind.Success:
                FeedbackCard.BorderBrush = SuccessBorderBrush;
                FeedbackCard.Padding = new Thickness(14, 10, 14, 10);
                StatusGlyph.Text = "✓";
                StatusGlyph.Foreground = SuccessGlyphBrush;
                CloseButton.Visibility = Visibility.Collapsed;
                break;

            case ActionFeedbackKind.Status:
                FeedbackCard.BorderBrush = Brushes.SteelBlue;
                FeedbackCard.Padding = new Thickness(16, 12, 16, 12);
                StatusGlyph.Text = "ℹ";
                StatusGlyph.Foreground = StatusGlyphBrush;
                CloseButton.Visibility = Visibility.Collapsed;
                break;

            case ActionFeedbackKind.Failure:
                FeedbackCard.BorderBrush = Brushes.Peru;
                FeedbackCard.Padding = new Thickness(16, 12, 16, 12);
                StatusGlyph.Text = "⚠";
                StatusGlyph.Foreground = FailureGlyphBrush;
                CloseButton.Visibility = Visibility.Visible;
                break;
        }

        UpdateClickThrough(clickThrough: presentation.Kind != ActionFeedbackKind.Failure);

        Opacity = 0;
        if (!IsVisible) Show();
        UpdateLayout();
        PositionOnTargetMonitor();
        Opacity = 1;

        _dismissTimer.Stop();
        if (!(_isHovering && presentation.Kind == ActionFeedbackKind.Failure))
        {
            _isHovering = false;
            _dismissTimer.Interval = presentation.Duration;
            _dismissTimer.Start();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        UpdateClickThrough(clickThrough: _currentKind != ActionFeedbackKind.Failure);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (_currentKind != ActionFeedbackKind.Failure) return;

        _isHovering = true;
        _dismissTimer.Stop();
        _onHoverChanged?.Invoke(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_currentKind != ActionFeedbackKind.Failure) return;

        _isHovering = false;
        TimeSpan? remaining = _onHoverChanged?.Invoke(false);
        if (remaining is { } delay)
        {
            if (delay <= TimeSpan.Zero)
            {
                RequestDismiss();
            }
            else
            {
                _dismissTimer.Stop();
                _dismissTimer.Interval = delay;
                _dismissTimer.Start();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _dismissTimer.Stop();
        _dismissTimer.Tick -= OnDismissTick;
        base.OnClosed(e);
    }

    private void OnDismissTick(object? sender, EventArgs e) => RequestDismiss();

    private void OnCloseClicked(object sender, RoutedEventArgs e) => RequestDismiss();

    private void OnRecoveryActionClicked(object sender, RoutedEventArgs e)
    {
        if (_onRecoveryAction != null)
        {
            _onRecoveryAction();
        }
        else
        {
            Close();
        }
    }

    private void RequestDismiss()
    {
        if (_onDismiss != null)
        {
            _onDismiss();
        }
        else
        {
            Close();
        }
    }

    private void UpdateClickThrough(bool clickThrough)
    {
        IsHitTestVisible = !clickThrough;
        nint window = new WindowInteropHelper(this).Handle;
        if (window == 0) return;

        const int extendedStyle = -20;
        const int noActivate = 0x08000000;
        const int toolWindow = 0x00000080;
        const int transparent = 0x00000020;

        int style = GetWindowLongW(window, extendedStyle) | noActivate | toolWindow;
        style = clickThrough ? style | transparent : style & ~transparent;
        SetWindowLongW(window, extendedStyle, style);
    }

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

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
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
