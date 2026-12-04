#Requires -Version 5.1
<#
.SYNOPSIS
    MELTY BLOOD: TYPE LUMINA 称号 / 成就解锁向导（中文界面）

.DESCRIPTION
    双击 Unlock-Titles.cmd 打开菜单；也可以用参数直接执行：

      .\Unlock-Titles.cmd            # 菜单
      .\scripts\Unlock-Titles.ps1 -DryRun          # 只看会改什么，不写盘
      .\scripts\Unlock-Titles.ps1 -Save "D:\...\_savedata1.dat"
      .\scripts\Unlock-Titles.ps1 -Restore         # 还原最近一次备份
      .\scripts\Unlock-Titles.ps1 -ListBackups     # 列出备份

.NOTES
    只改单机存档，不联网、不碰游戏文件。改之前请完全退出游戏，并临时关闭 Steam Cloud。
#>
[CmdletBinding()]
param(
    [string]$Save,
    [string]$GameDir,
    [string]$BackupDir,
    [switch]$DryRun,
    [switch]$Restore,
    [switch]$ListBackups,
    [switch]$NoBackup,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'MbtlLocate.ps1')

$toolPath = $null
$tablePath = Join-Path $repoRoot 'data\achievement-slots.csv'

function Pause-IfInteractive {
    param([string]$Message = '按回车继续…')
    if (-not $NoPause) { Write-Host ''; Write-Host $Message -ForegroundColor DarkGray; Read-Host | Out-Null }
}

function Get-Tool {
    if (-not $script:toolPath) { $script:toolPath = Resolve-ToolPath -RepositoryRoot $repoRoot }
    return $script:toolPath
}

function Resolve-TargetSave {
    param([switch]$AllowMissing)

    if ($Save) {
        if (-not (Test-Path -LiteralPath $Save)) { throw "找不到这个存档：$Save" }
        return (Resolve-Path -LiteralPath $Save).Path
    }
    if ($GameDir) {
        return Find-MbtlSaveFile -GameDirectory $GameDir
    }

    $found = @(Find-AllMbtlSaves)
    if ($found.Count -eq 0) {
        if ($AllowMissing) { return $null }
        throw '没找到 MELTY BLOOD TYPE LUMINA 的存档。请用 -Save 指定 _savedata1.dat 的完整路径。'
    }
    if ($found.Count -gt 1) {
        Write-Host '检测到多份存档，使用时间最新的一份：' -ForegroundColor Yellow
        foreach ($item in $found) {
            Write-Host ('  {0:yyyy-MM-dd HH:mm}  {1}' -f $item.Modified, $item.Path)
        }
        Write-Host ''
    }
    return $found[0].Path
}

function Show-SaveSummary {
    param([string]$Path)
    $item = Get-Item -LiteralPath $Path
    Write-Host ('存档      : {0}' -f $item.FullName)
    Write-Host ('大小/时间 : {0:N0} 字节 / {1:yyyy-MM-dd HH:mm}' -f $item.Length, $item.LastWriteTime)
    Write-Host ('备份目录  : {0}' -f (Join-Path $env:LOCALAPPDATA 'MbtlTitleUnlocker\backups'))
}

function Invoke-Unlock {
    param([switch]$Preview)

    Write-Host ''
    if (Get-Process -Name 'MBTL' -ErrorAction SilentlyContinue) {
        throw '检测到 MBTL.exe 正在运行。请先完全退出游戏（它退出时会覆盖存档）。'
    }

    $target = Resolve-TargetSave
    Write-Host '================================================' -ForegroundColor Cyan
    Write-Host '  MBTL 称号 / 成就解锁' -ForegroundColor Cyan
    Write-Host '================================================' -ForegroundColor Cyan
    Show-SaveSummary -Path $target
    Write-Host ''
    Write-Host '提醒：先在 Steam 里临时关闭这个游戏的 Cloud，否则云端旧档可能覆盖修改。' -ForegroundColor Yellow
    Write-Host ''

    $arguments = @('unlock', $target, '--table', $tablePath)
    if ($Preview) { $arguments += '--dry-run' }
    if ($NoBackup) { $arguments += '--no-backup' }
    if ($BackupDir) { $arguments += @('--backup-dir', $BackupDir) }

    & (Get-Tool) @arguments | Out-Host
    $code = $LASTEXITCODE
    Write-Host ''
    if ($code -eq 0) {
        if ($Preview) { Write-Host '预览完成：上面列出会修改的数量，存档没有改动。' -ForegroundColor Green }
        else {
            Write-Host '完成。接下来：启动游戏 → 先进「单人游戏 / SINGLE PLAY」打一局（进模式即可），' -ForegroundColor Green
            Write-Host '      游戏会在这一步重新判定并发放称号 → 再去「收藏 / 称号」查看。' -ForegroundColor Green
            Write-Host '      直接在主菜单翻收藏是看不到的（称号是运行时发放，不是读档展开）。' -ForegroundColor DarkGray
            Write-Host '如果称号数量没变，用菜单 4) 还原备份，然后到 GitHub Issues 反馈。' -ForegroundColor DarkGray
        }
    }
    else {
        Write-Host ('执行失败（退出码 {0}）。存档未被修改或已自动回滚，详见上面的错误信息。' -f $code) -ForegroundColor Red
    }
    return $code
}

function Invoke-ShowProgress {
    $target = Resolve-TargetSave
    Write-Host ''
    & (Get-Tool) info $target --table $tablePath | Out-Host
    return $LASTEXITCODE
}

function Invoke-ListBackups {
    $target = Resolve-TargetSave
    Write-Host ''
    $arguments = @('backups', $target)
    if ($BackupDir) { $arguments += @('--dir', $BackupDir) }
    & (Get-Tool) @arguments | Out-Host
    return $LASTEXITCODE
}

function Invoke-Restore {
    if (Get-Process -Name 'MBTL' -ErrorAction SilentlyContinue) {
        throw '检测到 MBTL.exe 正在运行。请先完全退出游戏。'
    }
    $target = Resolve-TargetSave
    Write-Host ''
    $arguments = @('restore', $target)
    if ($BackupDir) { $arguments += @('--dir', $BackupDir) }
    & (Get-Tool) @arguments | Out-Host
    return $LASTEXITCODE
}

# ---------------------------------------------------------------- 直接命令行模式
if ($Restore -or $ListBackups -or $Save -or $GameDir -or $DryRun -or $NoBackup) {
    try {
        $code = 0
        if ($ListBackups) { $code = Invoke-ListBackups }
        elseif ($Restore) { $code = Invoke-Restore }
        else { $code = Invoke-Unlock -Preview:$DryRun }
        if (-not $NoPause) { Pause-IfInteractive }
        exit $code
    }
    catch {
        Write-Host ('错误：' + $_.Exception.Message) -ForegroundColor Red
        if (-not $NoPause) { Pause-IfInteractive }
        exit 1
    }
}

# ---------------------------------------------------------------- 双击菜单模式
while ($true) {
    Clear-Host
    Write-Host '================================================' -ForegroundColor Cyan
    Write-Host '  MELTY BLOOD: TYPE LUMINA  称号 / 成就解锁' -ForegroundColor Cyan
    Write-Host '================================================' -ForegroundColor Cyan
    Write-Host ''
    Write-Host '  1) 一键解锁称号 / 成就   （会先自动备份存档）'
    Write-Host '  2) 只看会改什么（预览，不写盘）'
    Write-Host '  3) 查看当前成就进度'
    Write-Host '  4) 还原最近一次备份'
    Write-Host '  5) 列出所有备份'
    Write-Host '  0) 退出'
    Write-Host ''
    $choice = (Read-Host '输入数字后回车').Trim()

    try {
        switch ($choice) {
            '1' {
                if ((Read-Host '确认修改存档？输入 y 继续').Trim().ToLower() -ne 'y') { continue }
                Invoke-Unlock | Out-Null
                Pause-IfInteractive
            }
            '2' {
                Invoke-Unlock -Preview | Out-Null
                Pause-IfInteractive
            }
            '3' {
                Invoke-ShowProgress | Out-Null
                Pause-IfInteractive
            }
            '4' {
                if ((Read-Host '确认还原最近一次备份？输入 y 继续').Trim().ToLower() -ne 'y') { continue }
                Invoke-Restore | Out-Null
                Pause-IfInteractive
            }
            '5' {
                Invoke-ListBackups | Out-Null
                Pause-IfInteractive
            }
            '0' { return }
            default { }
        }
    }
    catch {
        Write-Host ''
        Write-Host ('错误：' + $_.Exception.Message) -ForegroundColor Red
        Pause-IfInteractive
    }
}
