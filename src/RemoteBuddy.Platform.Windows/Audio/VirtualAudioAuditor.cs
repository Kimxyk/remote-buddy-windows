// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Platform.Windows.Audio;

public enum DriverReadinessStatus
{
    Ready,
    NotInstalled,
    Disabled,
    RebootRequired,
    InitializationFailed
}

public enum CableOutputReadiness
{
    Unknown,
    Active,
    Disabled,
    Missing
}

public static class VirtualAudioAuditor
{
    private static DriverReadinessStatus _cachedStatus = DriverReadinessStatus.NotInstalled;
    private static CableOutputReadiness _cableOutputStatus = CableOutputReadiness.Unknown;
    private static DateTime _lastAuditTime = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private static readonly object _auditLock = new();
    private static string? _cachedCableInputId;
    private static MMDeviceEnumerator? _notificationEnumerator;
    private static EndpointNotificationClient? _notificationClient;

    public static DriverReadinessStatus? StatusOverride { get; set; }
    public static CableOutputReadiness? CableOutputOverride { get; set; }
    public static bool IsCableOutputActive => GetCableOutputStatus() == CableOutputReadiness.Active;
    public static bool IsCableOutputDisabled => GetCableOutputStatus() == CableOutputReadiness.Disabled;
    public static bool IsCableOutputMissing => GetCableOutputStatus() == CableOutputReadiness.Missing;

    public static CableOutputReadiness GetCableOutputStatus()
    {
        lock (_auditLock)
        {
            if (CableOutputOverride.HasValue)
            {
                return CableOutputOverride.Value;
            }
            if (StatusOverride.HasValue)
            {
                return StatusOverride.Value == DriverReadinessStatus.Ready
                    ? CableOutputReadiness.Active
                    : CableOutputReadiness.Unknown;
            }
            return _cableOutputStatus;
        }
    }

    private sealed class EndpointNotificationClient : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => ResetDeviceCache();
        public void OnDeviceAdded(string pwstrDeviceId) => ResetDeviceCache();
        public void OnDeviceRemoved(string deviceId) => ResetDeviceCache();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
            string? cachedId;
            lock (_auditLock)
            {
                cachedId = _cachedCableInputId;
            }
            if (!string.IsNullOrEmpty(cachedId) &&
                string.Equals(pwstrDeviceId, cachedId, StringComparison.OrdinalIgnoreCase))
            {
                ResetDeviceCache();
            }
        }
    }

    private static void EnsureEndpointNotificationRegistered()
    {
        if (_notificationEnumerator != null) return;
        try
        {
            var enumerator = new MMDeviceEnumerator();
            var client = new EndpointNotificationClient();
            if (enumerator.RegisterEndpointNotificationCallback(client) == 0)
            {
                _notificationEnumerator = enumerator;
                _notificationClient = client;
            }
            else
            {
                enumerator.Dispose();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Debug($"Endpoint notification callback registration skipped: {ex.Message}", "VirtualAudioAuditor");
        }
    }

    public static void Shutdown()
    {
        lock (_auditLock)
        {
            if (_notificationEnumerator != null)
            {
                try
                {
                    if (_notificationClient != null)
                    {
                        _notificationEnumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                    }
                }
                catch { }
                try { _notificationEnumerator.Dispose(); } catch { }
                _notificationEnumerator = null;
                _notificationClient = null;
            }
            _cachedCableInputId = null;
            _cableOutputStatus = CableOutputReadiness.Unknown;
            _lastAuditTime = DateTime.MinValue;
        }
    }

    public static void ResetDeviceCache()
    {
        lock (_auditLock)
        {
            _cachedCableInputId = null;
            _cableOutputStatus = CableOutputReadiness.Unknown;
            _lastAuditTime = DateTime.MinValue;
        }
    }

    public static DriverReadinessStatus AuditCableInputDevice(bool forceRefresh = false)
    {
        lock (_auditLock)
        {
            EnsureEndpointNotificationRegistered();
            if (StatusOverride.HasValue)
            {
                return StatusOverride.Value;
            }

            if (!forceRefresh && DateTime.UtcNow - _lastAuditTime < CacheTtl)
            {
                return _cachedStatus;
            }

            _cachedStatus = RunAudit();
            _lastAuditTime = DateTime.UtcNow;
            return _cachedStatus;
        }
    }

    public static DriverReadinessStatus GetCachedStatus()
    {
        lock (_auditLock)
        {
            EnsureEndpointNotificationRegistered();
            if (StatusOverride.HasValue)
            {
                return StatusOverride.Value;
            }

            return _lastAuditTime == DateTime.MinValue ? AuditCableInputDevice(forceRefresh: false) : _cachedStatus;
        }
    }

    internal static string DescribeMixFormat(WaveFormat? mixFormat) => mixFormat == null
        ? "unknown"
        : $"{mixFormat.SampleRate}Hz {mixFormat.BitsPerSample}-bit {mixFormat.Channels}ch {mixFormat.Encoding}";

    private static DriverReadinessStatus RunAudit()
    {
        WaveFormat? mixFormat = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var cableInput = GetCableInputDeviceInternal(enumerator);

            if (cableInput == null)
            {
                _cableOutputStatus = CableOutputReadiness.Unknown;
                bool hasDisabled = false;
                bool hasPendingReboot = false;
                string statesSummary = string.Empty;
                var allDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All);
                foreach (var dev in allDevices)
                {
                    try
                    {
                        if (!dev.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase)) continue;
                        statesSummary = string.IsNullOrEmpty(statesSummary) ? dev.State.ToString() : $"{statesSummary}, {dev.State}";
                        if (dev.State == DeviceState.Disabled) hasDisabled = true;
                        else if (dev.State is DeviceState.NotPresent or DeviceState.Unplugged) hasPendingReboot = true;
                    }
                    catch { }
                    finally
                    {
                        dev.Dispose();
                    }
                }

                var status = hasDisabled
                    ? DriverReadinessStatus.Disabled
                    : (hasPendingReboot ? DriverReadinessStatus.RebootRequired : DriverReadinessStatus.NotInstalled);
                AppLogger.Warn($"VB-CABLE audit result: {status} (Active endpoint not found, states=[{statesSummary}])", "VirtualAudioAuditor");
                return status;
            }

            bool foundActiveOutput = false;
            bool foundDisabledOutput = false;
            try
            {
                var captureDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.All);
                foreach (var dev in captureDevices)
                {
                    try
                    {
                        if (!dev.FriendlyName.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase)) continue;
                        if (dev.State == DeviceState.Active)
                        {
                            foundActiveOutput = true;
                        }
                        else if (dev.State == DeviceState.Disabled)
                        {
                            foundDisabledOutput = true;
                        }
                    }
                    catch { }
                    finally
                    {
                        dev.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Debug($"Failed to check CABLE Output status/volume: {ex.Message}", "VirtualAudioAuditor");
            }

            _cableOutputStatus = foundActiveOutput
                ? CableOutputReadiness.Active
                : (foundDisabledOutput ? CableOutputReadiness.Disabled : CableOutputReadiness.Missing);
            if (!foundActiveOutput)
            {
                AppLogger.Warn(
                    foundDisabledOutput
                        ? "VB-CABLE CABLE Output (virtual microphone) is Disabled; speech input tools may receive no audio."
                        : "VB-CABLE CABLE Output (virtual microphone) was not found as an active capture endpoint.",
                    "VirtualAudioAuditor");
            }

            try { mixFormat = cableInput.AudioClient.MixFormat; } catch { }
            if (mixFormat != null && (mixFormat.SampleRate != 16000 || mixFormat.Channels != 1 || mixFormat.BitsPerSample != 16))
            {
                AppLogger.Debug($"VB-CABLE native MixFormat ({DescribeMixFormat(mixFormat)}) differs from 16kHz 16-bit Mono; relying on WASAPI shared-mode resampler", "VirtualAudioAuditor");
            }

            // Real WASAPI test open
            using var testOut = new WasapiOut(cableInput, AudioClientShareMode.Shared, useEventSync: true, latency: 20);
            IWaveProvider dummyProvider = new BufferedWaveProvider(new WaveFormat(16000, 16, 1));
            testOut.Init(dummyProvider);
            AppLogger.Info($"VB-CABLE audit result: Ready (WASAPI test open succeeded, CableOutputActive={foundActiveOutput}, MixFormat: {DescribeMixFormat(mixFormat)})", "VirtualAudioAuditor");
            return DriverReadinessStatus.Ready;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"VB-CABLE audit failed (HResult=0x{ex.HResult:X8}, MixFormat={DescribeMixFormat(mixFormat)}): {ex.Message}", "VirtualAudioAuditor");
            return DriverReadinessStatus.InitializationFailed;
        }
    }

    public static MMDevice? GetCableInputDevice()
    {
        try
        {
            EnsureEndpointNotificationRegistered();
            using var enumerator = new MMDeviceEnumerator();
            return GetCableInputDeviceInternal(enumerator);
        }
        catch
        {
            return null;
        }
    }

    internal static MMDevice? GetCableOutputDevice(MMDevice cableInput)
    {
        string adapterName;
        try
        {
            adapterName = cableInput.DeviceFriendlyName;
        }
        catch (COMException ex)
        {
            AppLogger.Debug($"CABLE Input unavailable during output lookup (HResult=0x{ex.HResult:X8})", "VirtualAudioAuditor");
            return null;
        }
        if (!adapterName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)) return null;

        using var enumerator = new MMDeviceEnumerator();
        MMDevice? output = null;
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            try
            {
                if (output == null &&
                    device.DeviceFriendlyName.Equals(adapterName, StringComparison.OrdinalIgnoreCase) &&
                    device.FriendlyName.StartsWith("CABLE Output", StringComparison.OrdinalIgnoreCase))
                {
                    output = device;
                    continue;
                }
            }
            catch (COMException) { }
            device.Dispose();
        }
        return output;
    }

    private static MMDevice? GetCableInputDeviceInternal(MMDeviceEnumerator enumerator)
    {
        if (!string.IsNullOrEmpty(_cachedCableInputId))
        {
            try
            {
                var dev = enumerator.GetDevice(_cachedCableInputId);
                if (dev != null && dev.State == DeviceState.Active)
                {
                    return dev;
                }
                dev?.Dispose();
            }
            catch
            {
                _cachedCableInputId = null;
            }
        }

        var renderDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        MMDevice? cableInput = null;
        foreach (var dev in renderDevices)
        {
            try
            {
                if (cableInput == null && dev.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))
                {
                    cableInput = dev;
                    _cachedCableInputId = dev.ID;
                    continue;
                }
            }
            catch { }
            dev.Dispose();
        }
        return cableInput;
    }
}

/// <summary>
/// Holds output in silence until enough PCM bytes accumulate (~50ms) so WASAPI shared-mode
/// playback starts with a jitter cushion instead of underrunning on initial BLE intervals.
/// </summary>
internal sealed class PreRollWaveProvider : IWaveProvider
{
    private readonly BufferedWaveProvider _inner;
    private readonly int _preRollBytes;
    private readonly object _gateLock = new();
    private bool _released;
    private bool _dispatchAllowed;

    public PreRollWaveProvider(BufferedWaveProvider inner, int preRollBytes = 1600, bool dispatchAllowed = true)
    {
        _inner = inner;
        _preRollBytes = Math.Max(0, preRollBytes);
        _released = _preRollBytes == 0;
        _dispatchAllowed = dispatchAllowed;
    }

    public WaveFormat WaveFormat => _inner.WaveFormat;

    public bool IsReleased
    {
        get { lock (_gateLock) return _released; }
    }

    public void AllowDispatch()
    {
        lock (_gateLock) _dispatchAllowed = true;
    }

    public void ReleasePreRoll()
    {
        lock (_gateLock) _released = true;
    }

    public void Reset(bool dispatchAllowed = true)
    {
        lock (_gateLock)
        {
            _dispatchAllowed = dispatchAllowed;
            _inner.ClearBuffer();
            _released = _preRollBytes == 0;
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        bool allowRead;
        lock (_gateLock)
        {
            if (!_released && _inner.BufferedBytes >= _preRollBytes)
            {
                _released = true;
            }
            allowRead = _dispatchAllowed && _released;
        }

        if (!allowRead)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        return _inner.Read(buffer, offset, count);
    }
}

public sealed class WasapiAudioPlayer : IDisposable
{
    private const int DefaultPreRollBytes = 1600; // 50ms at 16kHz 16-bit mono (32,000 bytes/sec)
    private const int MaxRecoveryAttempts = 2;

    private WasapiOut? _wasapiOut;
    private MMDevice? _ownedDevice;
    private Timer? _muteGuard;
    private bool _reportedSessionUnmute;
    private bool _reportedMuteGuardFailure;
    private BufferedWaveProvider? _waveProvider;
    private PreRollWaveProvider? _preRollProvider;
    private readonly WaveFormat _format = new(16000, 16, 1);
    private byte[] _sampleByteBuffer = new byte[4096];
    private readonly object _lock = new();
    private volatile bool _stopRequested;
    private volatile bool _disposed;
    private int _recoveryAttempts;
    private long _playbackGeneration;
    private bool _dispatchAllowed = true;
    internal long PlaybackGeneration => Volatile.Read(ref _playbackGeneration);

    internal Func<MMDevice?> ResolveDeviceForTest { get; set; } = VirtualAudioAuditor.GetCableInputDevice;

    public event Action<long, string>? PlaybackRecoveryFailed;

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _wasapiOut != null && _wasapiOut.PlaybackState == PlaybackState.Playing;
            }
        }
    }

    public bool Start(MMDevice? device = null, bool waitForShortcut = false)
    {
        return StartInternal(device, resetRecoveryCount: true, waitForShortcut);
    }

    internal void AllowDispatch(long generation)
    {
        lock (_lock)
        {
            if (generation != PlaybackGeneration || _stopRequested || _disposed) return;
            _dispatchAllowed = true;
            _preRollProvider?.AllowDispatch();
        }
    }

    private bool StartInternal(MMDevice? device, bool resetRecoveryCount, bool waitForShortcut = false)
    {
        lock (_lock)
        {
            if (_disposed) return false;
            if (resetRecoveryCount)
            {
                Interlocked.Increment(ref _playbackGeneration);
                _stopRequested = false;
                _dispatchAllowed = !waitForShortcut;
                _recoveryAttempts = 0;
            }
            else if (_stopRequested)
            {
                return false;
            }

            bool ownsDevice = device == null;
            device ??= ResolveDeviceForTest();
            if (device == null)
            {
                AppLogger.Warn("WasapiAudioPlayer.Start failed: CABLE Input device not found", "WasapiAudioPlayer");
                CleanupStreamLocked();
                return false;
            }

            if (_wasapiOut != null && _waveProvider != null && _wasapiOut.PlaybackState == PlaybackState.Playing)
            {
                if (ownsDevice) device.Dispose();
                _preRollProvider?.Reset(_dispatchAllowed);
                return true;
            }

            CleanupStreamLocked();
            if (ownsDevice) _ownedDevice = device;

            WaveFormat? mixFormat = null;
            try { mixFormat = device.AudioClient.MixFormat; } catch { }

            try
            {
                var wasapiOut = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 20);
                var waveProvider = new BufferedWaveProvider(_format)
                {
                    BufferDuration = TimeSpan.FromMilliseconds(500),
                    DiscardOnBufferOverflow = true
                };
                var preRollProvider = new PreRollWaveProvider(waveProvider, DefaultPreRollBytes, _dispatchAllowed);

                VbCableLoopbackProbe.BeginVoicePlayback();
                _wasapiOut = wasapiOut;
                wasapiOut.PlaybackStopped += OnPlaybackStopped;
                wasapiOut.Init(preRollProvider);
                wasapiOut.Play();

                _waveProvider = waveProvider;
                _preRollProvider = preRollProvider;
                _muteGuard = new Timer(_ => CheckPlaybackSessionMute(wasapiOut, device), null, 0, 50);
                AppLogger.Info($"WasapiAudioPlayer started playback to CABLE Input (Source: 16kHz 16-bit Mono, Native: {VirtualAudioAuditor.DescribeMixFormat(mixFormat)})", "WasapiAudioPlayer");
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"WasapiAudioPlayer failed to initialize WASAPI stream (HResult=0x{ex.HResult:X8}, MixFormat={VirtualAudioAuditor.DescribeMixFormat(mixFormat)})", ex, "WasapiAudioPlayer");
                CleanupStreamLocked();
                return false;
            }
        }
    }

    private void CheckPlaybackSessionMute(WasapiOut playback, MMDevice device)
    {
        lock (_lock)
        {
            if (_stopRequested || _disposed || !ReferenceEquals(playback, _wasapiOut) ||
                playback.PlaybackState != PlaybackState.Playing)
            {
                return;
            }

            try
            {
                // WasapiOut uses the process-specific default session on this render endpoint.
                var volume = device.AudioSessionManager.SimpleAudioVolume;
                if (!volume.Mute) return;
                volume.Mute = false;
                if (!_reportedSessionUnmute)
                {
                    _reportedSessionUnmute = true;
                    AppLogger.Info("Unmuted Remote Buddy's CABLE Input playback session", "WasapiAudioPlayer");
                }
            }
            catch (Exception ex)
            {
                if (!_reportedMuteGuardFailure)
                {
                    _reportedMuteGuardFailure = true;
                    AppLogger.Debug($"CABLE Input session mute check failed (HResult=0x{ex.HResult:X8}): {ex.Message}", "WasapiAudioPlayer");
                }
            }
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_stopRequested || _disposed) return;

        bool shouldRecover;
        long generation;
        lock (_lock)
        {
            if (_stopRequested || _disposed || !ReferenceEquals(sender, _wasapiOut)) return;
            generation = PlaybackGeneration;
            if (_recoveryAttempts >= MaxRecoveryAttempts)
            {
                shouldRecover = false;
            }
            else
            {
                _recoveryAttempts++;
                shouldRecover = true;
            }
        }

        if (e.Exception != null)
        {
            AppLogger.Warn($"WASAPI playback stopped unexpectedly (HResult=0x{e.Exception.HResult:X8}): {e.Exception.Message}", "WasapiAudioPlayer");
        }
        else
        {
            AppLogger.Warn("WASAPI playback stopped unexpectedly without exception", "WasapiAudioPlayer");
        }

        // Recover off the playback callback thread to avoid Dispose() self-join deadlocks.
        _ = Task.Run(() => RunRecoveryAttempt(generation, sender, shouldRecover));
    }

    internal void RunRecoveryAttempt(long generation, object? stoppedPlayback, bool shouldRecover = true)
    {
        string reason;
        lock (_lock)
        {
            if (_disposed || _stopRequested || generation != PlaybackGeneration ||
                !ReferenceEquals(stoppedPlayback, _wasapiOut)) return;

            if (shouldRecover)
            {
                VirtualAudioAuditor.ResetDeviceCache();
                AppLogger.Info("Attempting automatic WASAPI stream recovery...", "WasapiAudioPlayer");
                if (StartInternal(device: null, resetRecoveryCount: false)) return;
                reason = "虚拟音频输出流自动恢复失败，请检查 VB-CABLE 设备状态";
            }
            else
            {
                reason = "虚拟音频输出流连续中断且恢复次数已耗尽";
            }
        }

        // The caller also validates the generation against its current voice session.
        if (!_disposed && !_stopRequested && generation == PlaybackGeneration)
            PlaybackRecoveryFailed?.Invoke(generation, reason);
    }

    public void WriteSamples(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return;

        lock (_lock)
        {
            if (_waveProvider == null) return;

            int byteCount = samples.Length * 2;
            if (_sampleByteBuffer.Length < byteCount)
            {
                Array.Resize(ref _sampleByteBuffer, Math.Max(byteCount, _sampleByteBuffer.Length * 2));
            }

            MemoryMarshal.AsBytes(samples).CopyTo(_sampleByteBuffer);
            _waveProvider.AddSamples(_sampleByteBuffer, 0, byteCount);
        }
    }

    public async Task DrainAsync(int maxTimeoutMs = 450, CancellationToken ct = default)
    {
        PreRollWaveProvider? preRoll;
        lock (_lock)
        {
            if (!_dispatchAllowed) return;
            preRoll = _preRollProvider;
        }
        preRoll?.ReleasePreRoll();

        int timeoutMs = Math.Max(maxTimeoutMs, 20);
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
        {
            int bytesLeft;
            bool playing;
            lock (_lock)
            {
                playing = _wasapiOut != null && _wasapiOut.PlaybackState == PlaybackState.Playing;
                bytesLeft = _waveProvider?.BufferedBytes ?? 0;
            }

            if (!playing) return;
            if (bytesLeft == 0) break;

            int remaining = timeoutMs - (int)sw.ElapsedMilliseconds;
            if (remaining <= 0) break;

            try
            {
                await Task.Delay(Math.Min(12, remaining), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        bool stillPlaying;
        lock (_lock)
        {
            stillPlaying = _wasapiOut != null && _wasapiOut.PlaybackState == PlaybackState.Playing;
        }
        if (stillPlaying && !ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(45, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }
    }

    public void Drain(int maxTimeoutMs = 450)
    {
        PreRollWaveProvider? preRoll;
        lock (_lock)
        {
            preRoll = _preRollProvider;
        }
        preRoll?.ReleasePreRoll();

        int timeoutMs = Math.Max(maxTimeoutMs, 20);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            int bytesLeft;
            bool playing;
            lock (_lock)
            {
                playing = _wasapiOut != null && _wasapiOut.PlaybackState == PlaybackState.Playing;
                bytesLeft = _waveProvider?.BufferedBytes ?? 0;
            }
            if (!playing) return;
            if (bytesLeft == 0) break;
            Thread.Sleep(Math.Min(12, Math.Max(1, timeoutMs - (int)sw.ElapsedMilliseconds)));
        }
        bool stillPlaying;
        lock (_lock)
        {
            stillPlaying = _wasapiOut != null && _wasapiOut.PlaybackState == PlaybackState.Playing;
        }
        if (stillPlaying)
        {
            Thread.Sleep(45);
        }
    }

    public void Stop() => StopInternal(resetRecoveryCount: true);

    private void StopInternal(bool resetRecoveryCount)
    {
        _stopRequested = true;
        lock (_lock)
        {
            Interlocked.Increment(ref _playbackGeneration);
            _stopRequested = true;
            if (resetRecoveryCount)
            {
                _recoveryAttempts = 0;
            }
            CleanupStreamLocked();
        }
    }

    private void CleanupStreamLocked()
    {
        _muteGuard?.Dispose();
        _muteGuard = null;
        _reportedSessionUnmute = false;
        _reportedMuteGuardFailure = false;
        if (_wasapiOut != null)
        {
            var playback = _wasapiOut;
            _wasapiOut = null;
            playback.PlaybackStopped -= OnPlaybackStopped;
            try { playback.Stop(); }
            catch { }
            try { playback.Dispose(); }
            finally { VbCableLoopbackProbe.EndVoicePlayback(); }
        }
        _ownedDevice?.Dispose();
        _ownedDevice = null;
        _waveProvider = null;
        _preRollProvider = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
