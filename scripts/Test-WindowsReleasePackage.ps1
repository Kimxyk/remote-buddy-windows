# Copyright (C) 2026 Remote Buddy Contributors
# SPDX-License-Identifier: GPL-3.0-only

param(
    [Parameter(Mandatory)] [string]$Package,
    [Parameter(Mandatory)] [string]$ExtractTo
)

$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $ExtractTo) {
    throw "Smoke tests require a fresh extraction directory: $ExtractTo"
}

Expand-Archive -LiteralPath $Package -DestinationPath $ExtractTo
$exe = Join-Path $ExtractTo 'RemoteBuddy.App.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'The final Windows ZIP does not contain RemoteBuddy.App.exe.'
}

$requiredNotices = @(
    'LICENSE'
    'THIRD_PARTY_NOTICES.md'
    'licenses/HIDMaestro-LICENSE.txt'
    'licenses/HIDMaestro-THIRD-PARTY-NOTICES.txt'
    'licenses/dotnet/NETCore-LICENSE.TXT'
    'licenses/dotnet/NETCore-THIRD-PARTY-NOTICES.TXT'
    'licenses/dotnet/WindowsDesktop-LICENSE.TXT'
    'licenses/dotnet/WPF-THIRD-PARTY-NOTICES.TXT'
)
foreach ($notice in $requiredNotices) {
    $path = Join-Path $ExtractTo $notice
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing or empty notice in published Windows ZIP: $notice"
    }
}

$process = Start-Process -FilePath $exe -ArgumentList '--release-smoke-test' -WorkingDirectory $ExtractTo -WindowStyle Hidden -PassThru
try {
    if (!$process.WaitForExit(30000)) {
        $process.Kill()
        throw 'The published Windows executable did not exit within 30 seconds.'
    }
    if ($process.ExitCode -ne 0) {
        throw ('The published Windows executable failed to start or shut down. Exit code: 0x{0:X8}' -f $process.ExitCode)
    }
    Write-Host 'Published Windows executable loaded its main window and exited successfully.'
}
finally { $process.Dispose() }
