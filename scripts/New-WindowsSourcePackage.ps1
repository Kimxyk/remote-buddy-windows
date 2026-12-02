# Copyright (C) 2026 Remote Buddy Contributors
# SPDX-License-Identifier: GPL-3.0-only

param(
    [Parameter(Mandatory)] [string]$ReleaseTag,
    [Parameter(Mandatory)] [string]$BinaryPackage,
    [Parameter(Mandatory)] [string]$Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repository = Split-Path -Parent $PSScriptRoot
$binary = Get-Item -LiteralPath $BinaryPackage
if ($binary.Name -ne ('Remote_Buddy_Windows_{0}_x64.zip' -f $ReleaseTag)) {
    throw "Binary package $($binary.Name) does not match release $ReleaseTag."
}

$commit = git -C $repository rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Unable to resolve the release commit.' }
$inputs = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'windows-source-dependencies.json') -Raw | ConvertFrom-Json
[xml]$platformProject = Get-Content -LiteralPath (Join-Path $repository 'src/RemoteBuddy.Platform.Windows/RemoteBuddy.Platform.Windows.csproj') -Raw
$sdkVersion = $platformProject.Project.PropertyGroup.HidMaestroVersion
if (($inputs | Where-Object name -eq 'HIDMaestro').version -ne $sdkVersion) {
    throw 'The pinned HIDMaestro source must match the SDK used by the app.'
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$stage = Join-Path $tempRoot ("remote-buddy-source-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $appName = 'RemoteBuddy-Windows.tar.gz'
    $appArchive = Join-Path $stage $appName
    git -C $repository archive --format=tar.gz --prefix=RemoteBuddy-Windows/ --output=$appArchive $commit
    if ($LASTEXITCODE -ne 0) { throw 'Unable to archive the Windows application source.' }

    $sources = @([ordered]@{
        name = 'Remote Buddy Windows'
        version = $ReleaseTag
        commit = $commit
        archive = $appName
        sha256 = (Get-FileHash -LiteralPath $appArchive).Hash.ToLowerInvariant()
    })
    foreach ($source in $inputs) {
        $name = "$($source.name).tar.gz"
        $archive = Join-Path $stage $name
        $url = "https://codeload.github.com/$($source.repository)/tar.gz/$($source.commit)"
        Invoke-WebRequest -Uri $url -OutFile $archive -TimeoutSec 60 -MaximumRetryCount 2 -RetryIntervalSec 2
        $digest = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
        if ($digest -cne $source.sha256) {
            throw "SHA-256 mismatch for $($source.name) at $($source.commit)."
        }
        $sources += [ordered]@{
            name = $source.name
            version = $source.version
            commit = $source.commit
            source = $url
            archive = $name
            sha256 = $digest
        }
    }

    [ordered]@{
        tag = $ReleaseTag
        binary = $binary.Name
        binarySha256 = (Get-FileHash -LiteralPath $binary.FullName).Hash.ToLowerInvariant()
        sources = $sources
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stage 'source-manifest.json') -Encoding utf8

    $files = @($sources | ForEach-Object { $_.archive }) + 'source-manifest.json'
    $zip = [IO.Compression.ZipFile]::Open($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination), 'Create')
    try {
        foreach ($name in $files) {
            $entry = $zip.CreateEntry($name, 'NoCompression')
            $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $stream = $entry.Open()
            $sourceStream = [IO.File]::OpenRead((Join-Path $stage $name))
            try { $sourceStream.CopyTo($stream) }
            finally {
                $sourceStream.Dispose()
                $stream.Dispose()
            }
        }
    }
    finally { $zip.Dispose() }
}
finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ([string]::Equals([IO.Path]::GetDirectoryName($resolvedStage), $tempRoot.TrimEnd('\', '/'), [StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path -Leaf $resolvedStage) -like 'remote-buddy-source-*') {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
