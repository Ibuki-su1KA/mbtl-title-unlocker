#Requires -Version 5.1
<#
    Shared helpers for the double click launcher: find the game, find the save,
    check that the game is closed.

    Dot source it:  . "$PSScriptRoot\scripts\MbtlLocate.ps1"
#>

$script:GameFolderName = 'MELTY BLOOD TYPE LUMINA'
$script:GameExecutable = 'MBTL.exe'

function Get-SteamRoots {
    $roots = New-Object System.Collections.Generic.List[string]

    foreach ($key in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
        try {
            $item = Get-ItemProperty -Path $key -ErrorAction Stop
            foreach ($name in @('SteamPath', 'InstallPath')) {
                $value = $item.$name
                if ($value -and (Test-Path -LiteralPath $value)) { $roots.Add($value) }
            }
        }
        catch { }
    }

    foreach ($guess in @(
            'C:\Program Files (x86)\Steam',
            'C:\Program Files\Steam',
            'D:\Steam', 'D:\SteamLibrary', 'E:\Steam', 'E:\SteamLibrary',
            'F:\Steam', 'F:\SteamLibrary', 'G:\SteamLibrary')) {
        if (Test-Path -LiteralPath $guess) { $roots.Add($guess) }
    }

    return $roots | Select-Object -Unique
}

function Get-SteamLibraries {
    $libraries = New-Object System.Collections.Generic.List[string]
    foreach ($root in Get-SteamRoots) {
        $libraries.Add($root)
        foreach ($vdfName in @('steamapps\libraryfolders.vdf', 'config\libraryfolders.vdf')) {
            $vdf = Join-Path $root $vdfName
            if (-not (Test-Path -LiteralPath $vdf)) { continue }
            foreach ($line in Get-Content -LiteralPath $vdf) {
                if ($line -match '"path"\s+"([^"]+)"') {
                    $libraries.Add(($matches[1] -replace '\\\\', '\'))
                }
            }
        }
    }
    return $libraries | Select-Object -Unique
}

function Find-MbtlInstall {
    $fallback = $null
    foreach ($library in Get-SteamLibraries) {
        $game = Join-Path $library "steamapps\common\$script:GameFolderName"
        if (-not (Test-Path -LiteralPath $game)) { continue }
        if (Test-Path -LiteralPath (Join-Path $game $script:GameExecutable)) { return $game }
        # The game may be uninstalled while its save folder is still there; keep it as a
        # fallback so the tool can still work on the save when pointed at the folder.
        if (-not $fallback -and (Test-Path -LiteralPath (Join-Path $game 'winsave'))) { $fallback = $game }
    }
    return $fallback
}

function Find-AllMbtlSaves {
    <#
        Every _savedata1.dat that belongs to a MELTY BLOOD TYPE LUMINA folder, newest
        first. A machine can hold several copies (old install folder, second Steam
        library); the one with the newest timestamp is the one the game last used.
    #>
    $saves = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($library in Get-SteamLibraries) {
        $game = Join-Path $library "steamapps\common\$script:GameFolderName"
        if (-not (Test-Path -LiteralPath $game)) { continue }
        if ($seen.ContainsKey($game.ToLowerInvariant())) { continue }
        $seen[$game.ToLowerInvariant()] = $true

        $saveRoot = Join-Path $game 'winsave'
        if (-not (Test-Path -LiteralPath $saveRoot)) { continue }

        # Steam stores one numeric folder per account; ignore hand made backup copies.
        foreach ($folder in Get-ChildItem -LiteralPath $saveRoot -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^\d+$' }) {
            $file = Join-Path $folder.FullName '_savedata1.dat'
            if (Test-Path -LiteralPath $file) {
                $saves.Add([pscustomobject]@{
                        Path     = $file
                        GameDir  = $game
                        Modified = (Get-Item -LiteralPath $file).LastWriteTime
                    })
            }
        }
    }
    return $saves | Sort-Object Modified -Descending
}

function Find-MbtlSaveFile {
    param([Parameter(Mandatory)][string]$GameDirectory)

    $saveRoot = Join-Path $GameDirectory 'winsave'
    if (-not (Test-Path -LiteralPath $saveRoot)) { throw "No winsave folder in $GameDirectory" }

    $candidates = Get-ChildItem -LiteralPath $saveRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName '_savedata1.dat')) } |
        Sort-Object LastWriteTime -Descending

    $candidate = $candidates | Select-Object -First 1
    if (-not $candidate) { throw "No player save found under $saveRoot (start the game once first)." }
    return (Join-Path $candidate.FullName '_savedata1.dat')
}

function Assert-MbtlClosed {
    $running = Get-Process -Name 'MBTL' -ErrorAction SilentlyContinue
    if ($running) { throw 'MBTL.exe is running. Close the game completely, then run this again.' }
}

function Resolve-ToolPath {
    param([Parameter(Mandatory)][string]$RepositoryRoot)

    $tool = Join-Path $RepositoryRoot 'bin\MBTLSave.exe'
    if (-not (Test-Path -LiteralPath $tool)) {
        throw "bin\MBTLSave.exe is missing. Run build.ps1 first (it only needs the compiler that ships with Windows)."
    }
    return $tool
}
