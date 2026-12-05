// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Diagnostics;
using Windows.Devices.Bluetooth;

namespace RemoteBuddy.Platform.Windows.Bluetooth;

/// <summary>
/// Reads whether Windows holds a pairing for a remote. Remote Buddy can reach an unpaired
/// remote over GATT (voice and battery work), but Windows only loads the HID-over-GATT driver,
/// and so only delivers ordinary button reports, for a paired remote.
/// </summary>
public static class BluetoothPairingProbe
{
    /// <returns>true or false when Windows reports the pairing state; null when it cannot be read.</returns>
    public static async Task<bool?> IsPairedAsync(ulong bluetoothAddress)
    {
        if (bluetoothAddress == 0) return null;
        try
        {
            using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(bluetoothAddress);
            return device?.DeviceInformation?.Pairing?.IsPaired;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Pairing state unavailable for 0x{bluetoothAddress:X12}: {ex.Message}", nameof(BluetoothPairingProbe));
            return null;
        }
    }
}
