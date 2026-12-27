# Turns failed tests in .trx files into GitHub annotations, so the reason is visible on the run page.
param([Parameter(Mandatory)] [string] $Results)
foreach ($file in Get-ChildItem $Results -Recurse -Filter *.trx) {
    $run = [xml](Get-Content $file.FullName -Raw)
    foreach ($test in $run.TestRun.Results.UnitTestResult | Where-Object outcome -eq 'Failed') {
        $text = "$($test.Output.ErrorInfo.Message)`n$($test.Output.ErrorInfo.StackTrace)"
        $text = $text.Substring(0, [Math]::Min(3000, $text.Length)).Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A')
        "::error title=$($test.testName -replace '[,:%]', ' ')::$text"
    }
}
