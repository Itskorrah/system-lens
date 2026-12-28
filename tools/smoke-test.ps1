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
    # Three parts at once, because one after another takes two minutes.
    foreach ($group in @('light', 'dark', 'contrast'), @('small', 'large', 'highdpi')) {
        $running = foreach ($part in $group) {
            # The folder is quoted, because Start-Process joins arguments with spaces.
            $app = Start-Process (Join-Path $folder 'SystemLens/SystemLens.exe') -ArgumentList '--demo', '--capture', "`"$target`"", $part -PassThru
            $null = $app.Handle # Without it, Windows forgets the exit code.
            [pscustomobject]@{ Part = $part; App = $app }
        }
        $end = (Get-Date).AddMinutes(3)
        foreach ($one in $running) {
            if (-not $one.App.WaitForExit([Math]::Max(1, [int]($end - (Get-Date)).TotalMilliseconds))) {
                $running.App | Where-Object { -not $_.HasExited } | ForEach-Object { $_.Kill() }
                throw "Drawing '$($one.Part)' did not finish in three minutes."
            }
            if ($one.App.ExitCode -ne 0) {
                $running.App | Where-Object { -not $_.HasExited } | ForEach-Object { $_.Kill() }
                throw "Drawing '$($one.Part)' ended with code $($one.App.ExitCode)."
            }
        }
    }
    $drawn = (Get-ChildItem $target -Filter *.png | Where-Object Length -gt 5000).Count
    if ($drawn -lt 400) { throw "Only $drawn screens were drawn." }
    "$drawn screens drawn."
}
finally {
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
