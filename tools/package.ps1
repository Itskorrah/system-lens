# Builds the zip that people download, with a checksum file beside it.
param(
    [Parameter(Mandatory)] [string] $Output,
    [string] $Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
# The outer @() keeps a single argument a list. As plain text it would be passed on letter by letter.
$versionArguments = @(if ($Version) { "-p:Version=$Version" })
if (-not $Version) {
    $Version = (dotnet msbuild "$root/src/SystemLens.App/SystemLens.App.csproj" -getProperty:Version).Trim()
}

New-Item -ItemType Directory -Force $Output | Out-Null
$staging = Join-Path ([IO.Path]::GetTempPath()) "systemlens-package-$([guid]::NewGuid().ToString('n'))"
$folder = Join-Path $staging 'SystemLens'
try {
    # One file for the managed code. The few native libraries stay beside it, so nothing is unpacked to a temporary folder at start.
    dotnet publish "$root/src/SystemLens.App/SystemLens.App.csproj" -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none @versionArguments -o $folder
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }
    foreach ($name in 'Microsoft.Management.Deployment.dll', 'Microsoft.Management.Deployment.winmd') {
        if (-not (Test-Path (Join-Path $folder $name))) { throw "$name is missing, so app updates would not work." }
    }
    # The licence of the fonts and the sources of the app icons have to come with them. The files themselves are inside SystemLens.exe.
    Copy-Item "$root/LICENSE", "$root/THIRD_PARTY_NOTICES.md", "$root/src/SystemLens.App/Theme/Fonts/*-LICENSE.txt", "$root/src/SystemLens.App/Assets/Apps/ICON_SOURCES.md" $folder
    $zip = Join-Path (Resolve-Path $Output) "SystemLens-$Version-win-x64.zip"
    Compress-Archive -Path $folder -DestinationPath $zip -Force
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $zip -Leaf)" | Set-Content (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii
    Get-ChildItem $folder | Format-Table Name, Length
    "{0:N1} MB  {1}" -f ((Get-Item $zip).Length / 1MB), $hash
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}
