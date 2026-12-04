#Requires -Version 5.1
<#
.SYNOPSIS
    Regenerates data\achievement-slots.csv from the game's own Achievement.csv.

.DESCRIPTION
    data\achievement-slots.csv only contains numbers (character, savedata slot,
    required count). It is derived from System/str_jp/Achievement.csv inside
    data014.bin of your own installation. This script rebuilds it, for example
    after a game update changed the table.

    How to get Achievement.csv (one time, from your own copy of the game):
      1. Install and run MBTL.BIN.Tool (https://github.com/Ekey/MBTL.BIN.Tool),
         or any tool that can open MELTY BLOOD TYPE LUMINA *.bin archives.
      2. Extract the "System" archive (data014.bin).
      3. Grab <extract>\System\str_jp\Achievement.csv
         (or System\str_en\Achievement.csv for the English build).
      4. Run:
           .\tools\Import-GameData.ps1 -AchievementCsv C:\path\to\Achievement.csv

.EXAMPLE
    .\tools\Import-GameData.ps1 -AchievementCsv .\tmp\Achievement.csv -Out .\data\achievement-slots.csv
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AchievementCsv,
    [string]$Out = (Join-Path (Split-Path -Parent $PSScriptRoot) 'data\achievement-slots.csv'),
    [int]$MaxCharacter = 22,
    [int]$MaxSlot = 1023
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $AchievementCsv)) { throw "not found: $AchievementCsv" }
Add-Type -AssemblyName Microsoft.VisualBasic

$parser = New-Object Microsoft.VisualBasic.FileIO.TextFieldParser(
    (Resolve-Path -LiteralPath $AchievementCsv).Path, [System.Text.Encoding]::UTF8)
$parser.TextFieldType = 'Delimited'
$parser.SetDelimiters(',')
$parser.HasFieldsEnclosedInQuotes = $true

# Column layout (see the header rows in the file):
#   0 chara | 1 uniqueID | 2 savedataSlot | 3 count | ... | 7 item1 type | 9 id1 | 10 item2 type | 12 id2
$counters = @{}
$rows = 0

try {
    while (-not $parser.EndOfData) {
        $fields = $parser.ReadFields()
        if ($null -eq $fields -or $fields.Count -lt 4) { continue }

        $characterText = $fields[0].Trim()
        $slotText = $fields[2].Trim()
        $countText = $fields[3].Trim()

        # Skips the two header rows and every "-1: headline" / disabled entry.
        if ($characterText -notmatch '^\d+$') { continue }
        if ($slotText -notmatch '^\d+$') { continue }
        if ($countText -notmatch '^\d+$') { continue }

        $character = [int]$characterText
        $slot = [int]$slotText
        $count = [int]$countText

        if ($character -lt 0 -or $character -gt $MaxCharacter) { continue }
        if ($slot -lt 1 -or $slot -gt $MaxSlot) { continue }
        if ($count -le 0) { continue }

        $rows++
        $key = '{0}|{1}' -f $character, $slot
        if (-not $counters.ContainsKey($key) -or $counters[$key] -lt $count) { $counters[$key] = $count }
    }
}
finally {
    $parser.Close()
}

if ($counters.Count -eq 0) { throw "no usable rows in $AchievementCsv - is this really Achievement.csv?" }

$builder = New-Object System.Text.StringBuilder
[void]$builder.AppendLine('# MBTL achievement counter table')
[void]$builder.AppendLine('# character,slot,count  -- raise savedata slot N of character C to COUNT')
[void]$builder.AppendLine('# slot -> plaintext offset = (44 + 4*character) * 512 + 0x108 + 2*(slot-1), big endian u16')
[void]$builder.AppendLine('character,slot,count')

$ordered = $counters.Keys | Sort-Object { [int]($_ -split '\|')[0] }, { [int]($_ -split '\|')[1] }
foreach ($key in $ordered) {
    $parts = $key -split '\|'
    [void]$builder.AppendLine(('{0},{1},{2}' -f $parts[0], $parts[1], $counters[$key]))
}

$outFull = [System.IO.Path]::GetFullPath($Out)
$outDirectory = Split-Path -Parent $outFull
if (-not (Test-Path -LiteralPath $outDirectory)) { New-Item -ItemType Directory -Force -Path $outDirectory | Out-Null }
[System.IO.File]::WriteAllText($outFull, $builder.ToString(), (New-Object System.Text.UTF8Encoding($false)))

Write-Host ("rows read   : {0}" -f $rows)
Write-Host ("counters    : {0} (deduplicated, highest requirement kept)" -f $counters.Count)
Write-Host ("characters  : {0}" -f (($counters.Keys | ForEach-Object { ($_ -split '\|')[0] } | Select-Object -Unique).Count))
Write-Host ("written     : {0}" -f $outFull)
