# Builds the standalone release: runs the tests, publishes a self-contained exe and zips it.
#   powershell -ExecutionPolicy Bypass -File build\publish.ps1
param(
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# Microsoft's Windows MIDI Services SDK (MIT). Pinned; downloaded from Microsoft's GitHub release.
$midiVersion = '0.99.107-preview.15'
$midiUrl = "https://github.com/microsoft/MIDI/releases/download/inbox-preview-15/Windows.Devices.Midi2.$midiVersion.nupkg"
$feed = Join-Path $root 'packages-local'
$pkg = Join-Path $feed "Windows.Devices.Midi2.$midiVersion.nupkg"
if (-not (Test-Path $pkg)) {
    Write-Host "Downloading Windows MIDI Services SDK $midiVersion..."
    New-Item -ItemType Directory -Force $feed | Out-Null
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest $midiUrl -OutFile $pkg
}

Push-Location $root
try {
    if (-not $SkipTests) {
        dotnet test tests/StageTourDrumMapper.Tests -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }

    $out = Join-Path $root 'artifacts\publish'
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    dotnet publish src/StageTourDrumMapper -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -o $out
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

    Copy-Item README.md, LICENSE, THIRD-PARTY-NOTICES.md $out

    [xml]$proj = Get-Content src/StageTourDrumMapper/StageTourDrumMapper.csproj
    $version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    $zip = Join-Path $root "artifacts\StageTourDrumMapper-$version-win-x64.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path "$out\*" -DestinationPath $zip
    Write-Host "Done: $zip"
}
finally { Pop-Location }

