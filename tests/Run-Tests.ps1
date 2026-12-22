#Requires -Version 5.1
<#
.SYNOPSIS
    Runs the offline test suite (no game and no save file needed).

.DESCRIPTION
    Builds the tool, runs its built in self test, exercises the CLI surface and
    syntax checks every PowerShell file that ships with the repo.

.EXAMPLE
    .\tests\Run-Tests.ps1
    .\tests\Run-Tests.ps1 -SkipBuild
#>
[CmdletBinding()]
param(
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

# PowerShell 7.4+ turns any native stderr output into a terminating error while
# ErrorActionPreference is Stop. csc and MBTLSave.exe write diagnostics to stderr on
# purpose, so keep native stderr as plain data (no-op on Windows PowerShell 5.1).
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'bin\MBTLSave.exe'
$failures = 0
$checks = 0

function Assert-True {
    param([string]$Name, [bool]$Condition, [string]$Detail)
    $script:checks++
    if ($Condition) {
        Write-Host "PASS  $Name" -ForegroundColor Green
    }
    else {
        $script:failures++
        Write-Host "FAIL  $Name" -ForegroundColor Red
        if ($Detail) { Write-Host "      $Detail" -ForegroundColor DarkGray }
    }
}

<#
    Runs the tool and returns its exit code plus merged output. Native stderr becomes a
    PowerShell error record when $ErrorActionPreference is Stop, so it is relaxed here.
#>
function Invoke-Tool {
    param([string[]]$Arguments)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $text = (& $exe @Arguments 2>&1 | Out-String)
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }
    return [pscustomobject]@{ ExitCode = $code; Output = $text }
}

Write-Host '=== build ===' -ForegroundColor Cyan
if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1')
}

Assert-True 'binary exists' (Test-Path -LiteralPath $exe)
Assert-True 'gui binary exists' (Test-Path -LiteralPath (Join-Path $root 'bin\\MBTLSaveGui.exe'))

Write-Host ''
Write-Host '=== selftest ===' -ForegroundColor Cyan
$result = Invoke-Tool @('selftest')
Write-Host $result.Output
Assert-True 'selftest exits 0' ($result.ExitCode -eq 0) "exit code $($result.ExitCode)"
Assert-True 'selftest reports no failures' ($result.Output -notmatch 'FAIL ') 'see output above'
Assert-True 'selftest reports a check count' ($result.Output -match '\d+ checks, 0 failed')

Write-Host ''
Write-Host '=== command line surface ===' -ForegroundColor Cyan

$result = Invoke-Tool @('--help')
Assert-True '--help exits 0' ($result.ExitCode -eq 0) "exit code $($result.ExitCode)"
Assert-True '--help documents unlock' ($result.Output -match 'unlock <save>')
Assert-True '--help documents selftest' ($result.Output -match 'selftest')

$result = Invoke-Tool @('version')
Assert-True 'version prints a version' ($result.Output -match 'MBTLSave \d+\.\d+\.\d+')

$result = Invoke-Tool @('nonsense')
Assert-True 'unknown command exits 2' ($result.ExitCode -eq 2) "exit code $($result.ExitCode)"

$result = Invoke-Tool @('info', 'Z:\definitely-not-a-save.dat')
Assert-True 'info on missing save exits 1' ($result.ExitCode -eq 1) "exit code $($result.ExitCode)"

$result = Invoke-Tool @('unlock', 'Z:\definitely-not-a-save.dat')
Assert-True 'unlock on missing save exits 1' ($result.ExitCode -eq 1) "exit code $($result.ExitCode)"

$result = Invoke-Tool @('unlock')
Assert-True 'unlock without arguments exits 2' ($result.ExitCode -eq 2) "exit code $($result.ExitCode)"

Write-Host ''
Write-Host '=== shipped data ===' -ForegroundColor Cyan
$table = Join-Path $root 'data\achievement-slots.csv'
Assert-True 'counter table exists' (Test-Path -LiteralPath $table)
if (Test-Path -LiteralPath $table) {
    $rows = @(Get-Content -LiteralPath $table | Where-Object { $_ -and $_ -notmatch '^\s*#' -and $_ -notmatch '^character,' })
    Assert-True 'counter table has 683 rows' ($rows.Count -eq 683) "found $($rows.Count)"
    $badRows = @($rows | Where-Object { $_ -notmatch '^\d+,\d+,\d+$' })
    Assert-True 'counter table rows are well formed' ($badRows.Count -eq 0) ($badRows -join ' | ')
    $characters = @($rows | ForEach-Object { ($_ -split ',')[0] } | Select-Object -Unique)
    Assert-True 'counter table covers 22 characters' ($characters.Count -eq 22) "found $($characters.Count): $($characters -join ',')"
    $slots = @($rows | ForEach-Object { [int](($_ -split ',')[2]) })
    Assert-True 'all counts are positive' (@($slots | Where-Object { $_ -le 0 }).Count -eq 0)
}

Write-Host ''
Write-Host '=== PowerShell syntax ===' -ForegroundColor Cyan
$psFiles = @(
    (Join-Path $root 'build.ps1'),
    (Join-Path $root 'scripts\MbtlLocate.ps1'),
    (Join-Path $root 'scripts\Unlock-Titles.ps1'),
    (Join-Path $root 'tools\Import-GameData.ps1'),
    (Join-Path $PSScriptRoot 'Run-Tests.ps1')
)
foreach ($file in $psFiles) {
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($file, [ref]$tokens, [ref]$errors)
    Assert-True ("parses: " + (Split-Path -Leaf $file)) ($errors.Count -eq 0) (($errors | ForEach-Object { $_.Message }) -join '; ')
}

Write-Host ''
if ($failures -eq 0) {
    Write-Host ("=== {0} checks, 0 failed ===" -f $checks) -ForegroundColor Green
    # Explicit: without this the process exit code is whatever the last native command left
    # behind (several checks deliberately run the exe with a non-zero exit code).
    exit 0
}
else {
    Write-Host ("=== {0} checks, {1} failed ===" -f $checks, $failures) -ForegroundColor Red
    exit 1
}
