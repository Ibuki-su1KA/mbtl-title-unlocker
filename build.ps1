#Requires -Version 5.1
<#
.SYNOPSIS
    Builds bin\MBTLSave.exe with the C# compiler that ships with Windows.

.DESCRIPTION
    No .NET SDK or Visual Studio is needed: this script uses the legacy
    %WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe (falling back to the
    32-bit compiler and then to dotnet / csc on PATH).

.EXAMPLE
    .\build.ps1
    .\build.ps1 -Test
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',

    [switch]$Test,

    [string]$Output = 'bin\MBTLSave.exe'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-CSharpCompiler {
    $candidates = @(
        (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
        (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'),
        (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v3.5\csc.exe')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    $onPath = Get-Command 'csc.exe' -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    throw 'No C# compiler found. Windows should provide %WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe.'
}

$compiler = Find-CSharpCompiler
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File | Sort-Object Name)
if ($sources.Count -eq 0) { throw 'No source files found in src\.' }

$outputPath = Join-Path $root $Output
$outputDirectory = Split-Path -Parent $outputPath
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
}

$arguments = @(
    '/nologo',
    '/target:exe',
    '/platform:anycpu',
    "/out:$outputPath"
)
if ($Configuration -eq 'Release') { $arguments += '/optimize+' } else { $arguments += '/define:DEBUG /debug+' }
$arguments += $sources.FullName

Write-Host "compiler : $compiler"
Write-Host "sources  : $($sources.Count) file(s)"
Write-Host "output   : $outputPath"

& $compiler @arguments
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) { throw "csc.exe failed with exit code $exitCode" }

$artifact = Get-Item -LiteralPath $outputPath
Write-Host ("built    : {0} ({1:N0} bytes, {2})" -f $artifact.Name, $artifact.Length, $Configuration)

if ($Test) {
    Write-Host ''
    & $outputPath selftest
    if ($LASTEXITCODE -ne 0) { throw "selftest failed with exit code $LASTEXITCODE" }
}
