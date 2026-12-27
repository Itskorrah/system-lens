# Unpacks a release zip, starts the app on the demo PC and checks that every screen is drawn.
param(
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [string] $Screens
)
$ErrorActionPreference = 'Stop'
$folder = Join-Path ([IO.Path]::GetTempPath()) "systemlens-smoke-$([guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory -Force $Screens | Out-Null
$target = (Resolve-Path $Screens).Path
try {
    Expand-Archive $Zip $folder
    # Quoted, because Start-Process joins arguments with spaces.
    $app = Start-Process (Join-Path $folder 'SystemLens/SystemLens.exe') -ArgumentList '--demo', '--capture', "`"$target`"" -PassThru
    if (-not $app.WaitForExit(120000)) { $app.Kill(); throw 'The app did not finish in two minutes.' }
    if ($app.ExitCode -ne 0) { throw "The app ended with code $($app.ExitCode)." }
    $drawn = (Get-ChildItem $target -Filter *.png | Where-Object Length -gt 5000).Count
    if ($drawn -lt 40) { throw "Only $drawn screens were drawn." }
    "$drawn screens drawn."
}
finally {
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
