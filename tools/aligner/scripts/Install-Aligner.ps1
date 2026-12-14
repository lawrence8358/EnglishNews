#requires -Version 5.1
<#
.SYNOPSIS
  在家裡的電腦安裝 EnglishNews 對齊工具：建立 Python 環境、安裝模型套件、設定網址與權杖、建立 Windows 工作排程。

.DESCRIPTION
  - Python 環境、模型、記錄檔都放在 %LOCALAPPDATA%\EnglishNewsAligner，不會放進 repo。
  - 網址與權杖存在 %APPDATA%\EnglishNewsAligner\config.json；權杖以 Windows DPAPI 加密，只有目前的使用者帳號解得開。
  - 工作排程「EnglishNewsAligner」：每天 07:00 執行一次，登入後也會補跑；錯過的排程（例如關機）在開機登入後補跑；
    同時只允許一個實例。

.EXAMPLE
  pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -SiteUrl https://english.example.com
  第一次安裝：會問權杖（輸入時不顯示）。

.EXAMPLE
  pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -ConfigureOnly
  只重新輸入網址與權杖（例如在管理頁重新產生權杖之後）。

.EXAMPLE
  pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -Unregister
  移除工作排程（Python 環境與模型保留，要完全移除請刪 %LOCALAPPDATA%\EnglishNewsAligner）。
#>
[CmdletBinding()]
param(
    [string] $SiteUrl,
    # 每天執行的時間
    [string] $At = '07:00',
    # 指定 Python（3.11 以上）；預設用 py 啟動器找 3.12，再找 PATH 上的 python
    [string] $Python,
    # 不用顯示卡（安裝 CPU 版 PyTorch）
    [switch] $Cpu,
    [switch] $ConfigureOnly,
    [switch] $SkipSchedule,
    [switch] $SkipPrefetch,
    [switch] $Unregister,
    # 工作排程名稱（測試時可改用別的名稱）
    [string] $TaskName = 'EnglishNewsAligner'
)

$ErrorActionPreference = 'Stop'
$toolRoot = Split-Path $PSScriptRoot -Parent
$homeDir = Join-Path $env:LOCALAPPDATA 'EnglishNewsAligner'
$venv = Join-Path $homeDir 'venv'
$venvPython = Join-Path $venv 'Scripts\python.exe'
$venvPythonw = Join-Path $venv 'Scripts\pythonw.exe'

function Invoke-Step([string] $Command, [string[]] $Arguments) {
    Write-Host "> $Command $($Arguments -join ' ')"
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "失敗（結束碼 $LASTEXITCODE）：$Command" }
}

if ($Unregister) {
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
        Write-Host "已移除工作排程 $TaskName。"
    }
    else { Write-Host "沒有找到工作排程 $TaskName。" }
    return
}

New-Item -ItemType Directory -Force -Path $homeDir | Out-Null

if (-not $ConfigureOnly) {
    # 1. Python 環境
    if (-not (Test-Path $venvPython)) {
        if (-not $Python) {
            if (Get-Command py -ErrorAction SilentlyContinue) { $Python = 'py'; $pyArgs = @('-3.12') }
            else { $Python = 'python'; $pyArgs = @() }
        }
        else { $pyArgs = @() }
        Invoke-Step $Python ($pyArgs + @('-m', 'venv', $venv))
    }
    Invoke-Step $venvPython @('-m', 'ensurepip', '--upgrade')
    Invoke-Step $venvPython @('-m', 'pip', 'install', '--upgrade', 'pip')

    # 2. PyTorch：有 NVIDIA 顯示卡就裝 CUDA 版（cu128 支援 RTX 50 系列），否則裝 CPU 版
    $hasNvidia = -not $Cpu -and [bool](Get-Command nvidia-smi -ErrorAction SilentlyContinue)
    $torchIndex = if ($hasNvidia) { 'https://download.pytorch.org/whl/cu128' } else { 'https://download.pytorch.org/whl/cpu' }
    Write-Host "安裝 PyTorch（$(if ($hasNvidia) { 'CUDA' } else { 'CPU' })）"
    Invoke-Step $venvPython @('-m', 'pip', 'install', 'torch', '--index-url', $torchIndex)

    # 3. 對齊工具與模型套件（editable：repo 更新後不必重裝）
    Invoke-Step $venvPython @('-m', 'pip', 'install', '-e', "$toolRoot[models]")

    Invoke-Step $venvPython @('-m', 'englishnews_aligner', 'detect')
}

# 4. 網址與權杖
if (-not $SiteUrl) { $SiteUrl = Read-Host '網站網址（例如 https://english.example.com）' }
# 權杖不放在命令列參數（會留在歷史紀錄）；自動化時可先設環境變數 ENGLISHNEWS_ALIGNER_NEW_TOKEN
if ($env:ENGLISHNEWS_ALIGNER_NEW_TOKEN) { $plain = $env:ENGLISHNEWS_ALIGNER_NEW_TOKEN }
else {
    $secure = Read-Host '對齊工具權杖（在網站管理頁建立；輸入時不會顯示）' -AsSecureString
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
}
try {
    $env:ENGLISHNEWS_ALIGNER_NEW_TOKEN = $plain
    Invoke-Step $venvPython @('-m', 'englishnews_aligner', 'configure', '--site', $SiteUrl)
}
finally {
    Remove-Item Env:ENGLISHNEWS_ALIGNER_NEW_TOKEN -ErrorAction SilentlyContinue
    $plain = $null
}
if ($ConfigureOnly) { return }

# 5. 先下載模型（第一次約 3–4 GB），排程執行時就不必等
if (-not $SkipPrefetch) { Invoke-Step $venvPython @('-m', 'englishnews_aligner', 'prefetch') }

# 6. 工作排程：每天一次＋登入後補跑；錯過的排程開機登入後補跑；同時只允許一個實例
if (-not $SkipSchedule) {
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $action = New-ScheduledTaskAction -Execute $venvPythonw -Argument '-m englishnews_aligner run' -WorkingDirectory $homeDir
    $triggers = @(
        (New-ScheduledTaskTrigger -Daily -At $At),
        (New-ScheduledTaskTrigger -AtLogOn -User $user)
    )
    # 登入後延遲 5 分鐘，避開開機時最忙的時候
    $triggers[1].Delay = 'PT5M'
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew `
        -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 3) `
        -RestartCount 2 -RestartInterval (New-TimeSpan -Minutes 30)
    # 以目前使用者身分、只在登入時執行（權杖用 DPAPI 加密，需要使用者的登入工作階段才解得開）
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $triggers -Settings $settings -Principal $principal `
        -Description 'EnglishNews 逐句時間軸對齊工具（tools/aligner）' -Force | Out-Null
    Write-Host "已建立工作排程 $TaskName：每天 $At，登入後 5 分鐘補跑。"
}

Write-Host ''
Write-Host '完成。'
Write-Host "  手動跑一次：  Start-ScheduledTask -TaskName $TaskName   或   & '$venvPython' -m englishnews_aligner run"
Write-Host "  執行紀錄：    Get-ScheduledTaskInfo -TaskName $TaskName（LastRunTime、LastTaskResult）"
Write-Host "  記錄檔：      $(Join-Path $homeDir 'logs\aligner.log')"
Write-Host "  停用排程：    Disable-ScheduledTask -TaskName $TaskName"
