# Turns .trx files into GitHub annotations, so the counts and the reason for a failure are visible on the run page.
param([Parameter(Mandatory)] [string] $Results)
foreach ($file in Get-ChildItem $Results -Recurse -Filter *.trx) {
    $run = [xml](Get-Content $file.FullName -Raw)
    $tests = @($run.TestRun.Results.UnitTestResult)
    $name = $run.TestRun.TestDefinitions.UnitTest | Select-Object -First 1 | ForEach-Object { Split-Path $_.storage -Leaf }
    $counts = $tests | Group-Object outcome | ForEach-Object { "$($_.Count) $($_.Name)" }
    "::notice title=$name::$($counts -join ', ')"
    foreach ($test in $tests | Where-Object outcome -eq 'Failed') {
        $text = "$($test.Output.ErrorInfo.Message)`n$($test.Output.ErrorInfo.StackTrace)"
        $text = $text.Substring(0, [Math]::Min(3000, $text.Length)).Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A')
        "::error title=$($test.testName -replace '[,:%]', ' ')::$text"
    }
}
