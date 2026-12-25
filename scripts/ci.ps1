#requires -Version 7.0
[CmdletBinding()]
param(
    # All（預設，pipeline 用）：.NET 建置／測試／migration ＋ 前端建置。
    # E2E：impeccable detect ＋ Playwright，很花時間，只在本機跑。Full：All ＋ E2E ＋ 對齊工具單元測試（本機的完整檢查）。
    # Aligner：對齊工具（tools/aligner）的單元測試＋需要語音模型的整合測試（可選，要先裝好工具的 Python 環境）。
    [ValidateSet('All', 'Dotnet', 'Frontend', 'E2E', 'Full', 'Aligner', 'Publish')]
    [string] $Job = 'All',
    [string] $PublishDirectory = 'TestResults/site-publish'
)

$ErrorActionPreference = 'Stop'
$env:CI = 'true'
$repoRoot = Split-Path $PSScriptRoot -Parent
$npmCommand = if ($IsWindows) { 'npm.cmd' } else { 'npm' }
$npxCommand = if ($IsWindows) { 'npx.cmd' } else { 'npx' }

function Invoke-Check {
    param([string] $Command, [string[]] $Arguments)
    Write-Host "`n> $Command $($Arguments -join ' ')"
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "檢查失敗（結束碼 $LASTEXITCODE）：$Command $($Arguments -join ' ')"
    }
}

Push-Location $repoRoot
try {
    if ($Job -in 'All', 'Dotnet', 'Full') {
        Invoke-Check dotnet @('build', 'EnglishNews.slnx', '-c', 'Release', '-p:SkipFrontendBuild=true')
        Invoke-Check dotnet @('tool', 'restore')
        Invoke-Check dotnet @('ef', 'migrations', 'has-pending-model-changes', '--project', 'src/EnglishNews.Core', '--no-build', '--configuration', 'Release')
        # global.json 使用 Microsoft.Testing.Platform；採 xUnit 內建的 TRX 報告，不用 VSTest logger。
        Invoke-Check dotnet @('test', '--solution', 'EnglishNews.slnx', '-c', 'Release', '--no-build', '-p:SkipFrontendBuild=true', '--report-xunit-trx', '--results-directory', (Join-Path $repoRoot 'TestResults/dotnet'))
    }

    # 對齊工具（tools/aligner）：單元測試只用標準函式庫，不跑模型；需要模型的整合測試只在 -Job Aligner 跑。
    if ($Job -in 'Full', 'Aligner') {
        $alignerDir = Join-Path $repoRoot 'tools/aligner'
        $alignerPython = if ($env:ALIGNER_PYTHON) { $env:ALIGNER_PYTHON } elseif ($IsWindows) { 'python' } else { 'python3' }
        if ($Job -eq 'Aligner' -and -not $env:ALIGNER_PYTHON) {
            $venvPython = if ($IsWindows) { Join-Path $env:LOCALAPPDATA 'EnglishNewsAligner/venv/Scripts/python.exe' } else { Join-Path $HOME '.local/share/englishnews-aligner/venv/bin/python' }
            if (-not (Test-Path $venvPython)) { throw "找不到對齊工具的 Python 環境（$venvPython）：先執行 tools/aligner/scripts/Install-Aligner.ps1，或設定 ALIGNER_PYTHON。" }
            $alignerPython = $venvPython
        }
        $previousPythonPath = $env:PYTHONPATH
        $env:PYTHONPATH = "$(Join-Path $alignerDir 'src')$([IO.Path]::PathSeparator)$(Join-Path $alignerDir 'tests')"
        $env:PYTHONIOENCODING = 'utf-8'
        if ($Job -eq 'Aligner') { $env:ENGLISHNEWS_ALIGNER_MODELS = '1' }
        try { Invoke-Check $alignerPython @('-m', 'unittest', 'discover', '-s', (Join-Path $alignerDir 'tests'), '-t', (Join-Path $alignerDir 'tests')) }
        finally {
            $env:PYTHONPATH = $previousPythonPath
            Remove-Item Env:ENGLISHNEWS_ALIGNER_MODELS -ErrorAction SilentlyContinue
        }
    }

    # 前端：安裝套件與建置（型別檢查含在建置內）。E2E 需要建置好的前端，所以也會先做。
    if ($Job -in 'All', 'Frontend', 'Full', 'E2E') {
        Push-Location (Join-Path $repoRoot 'web')
        try {
            Invoke-Check $npmCommand @('ci')
            Invoke-Check $npmCommand @('run', 'build')
        }
        finally { Pop-Location }
    }

    # 前端 E2E：impeccable detect 與 Playwright。pipeline 不跑（太花時間），開發者在本機以 -Job E2E 或 -Job Full 執行。
    if ($Job -in 'Full', 'E2E') {
        $ports = [ordered]@{
            E2E_SITE_PORT = 5081
            E2E_SYNC_SITE_PORT = 5082
            E2E_ADMIN_SITE_PORT = 5084
            E2E_FAKE_ORIGIN_PORT = 5083
            E2E_FIXTURE_ORIGIN_PORT = 5098
            E2E_DEV_PORT = 5174
            E2E_DETECT_PORT = 5090
        }
        foreach ($name in @($ports.Keys)) {
            $configured = [Environment]::GetEnvironmentVariable($name)
            if ($configured) { $ports[$name] = $configured }
            Write-Host "$name=$($ports[$name])"
        }
        $detectUrl = "http://127.0.0.1:$($ports.E2E_DETECT_PORT)"

        Push-Location (Join-Path $repoRoot 'web')
        try { Invoke-Check $npxCommand @('playwright', 'install', '--with-deps', 'chromium') }
        finally { Pop-Location }

        # detect、E2E 與部署共用同一份 Release 建置；E2E 的三個站台不再各自重建。
        Invoke-Check dotnet @('build', 'src/EnglishNews.Web', '-c', 'Release', '-p:SkipFrontendBuild=true')
        $env:E2E_CONFIGURATION = 'Release'
        $env:E2E_NO_BUILD = 'true'

        # detect 用獨立的暫存資料，不會碰到使用者的開發資料庫。
        # 站台從只讀 repo 樣本的假原站（e2e/fixture-origin.mjs）同步兩課，課程清單與課程頁才有內容可掃；
        # 假原站借用 E2E 的連接埠，detect 結束就關掉，E2E 再自己啟動。
        $detectDir = Join-Path ([IO.Path]::GetTempPath()) "englishnews-detect-$([Guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Path $detectDir | Out-Null
        $originUrl = "http://127.0.0.1:$($ports.E2E_FIXTURE_ORIGIN_PORT)"
        $previousOriginPort = $env:E2E_FIXTURE_ORIGIN_PORT
        $env:E2E_FIXTURE_ORIGIN_PORT = "$($ports.E2E_FIXTURE_ORIGIN_PORT)"
        $env:ASPNETCORE_URLS = $detectUrl
        $env:EnglishNews__DataRoot = $detectDir
        $env:EnglishNews__OriginBaseUrl = "$originUrl/"
        $env:EnglishNews__Sync__RssUrl = "$originUrl/rss"
        $env:EnglishNews__Fetch__RequestInterval = '00:00:00'
        $server = $null
        $origin = $null
        try {
            $originOptions = @{
                ArgumentList = @('web/e2e/fixture-origin.mjs')
                PassThru = $true
                RedirectStandardOutput = Join-Path $detectDir 'origin.log'
                RedirectStandardError = Join-Path $detectDir 'origin-error.log'
            }
            if ($IsWindows) { $originOptions.WindowStyle = 'Hidden' }
            $origin = Start-Process node @originOptions
            $startOptions = @{
                ArgumentList = @('run', '--project', 'src/EnglishNews.Web', '--configuration', 'Release', '--no-build', '--no-launch-profile')
                PassThru = $true
                RedirectStandardOutput = Join-Path $detectDir 'server.log'
                RedirectStandardError = Join-Path $detectDir 'server-error.log'
            }
            if ($IsWindows) { $startOptions.WindowStyle = 'Hidden' }
            $server = Start-Process dotnet @startOptions
            $ready = $false
            for ($attempt = 0; $attempt -lt 60; $attempt++) {
                if ($server.HasExited) { throw 'detect 站台啟動失敗。' }
                try {
                    $response = Invoke-WebRequest "$detectUrl/api/health" -TimeoutSec 2
                    if ($response.StatusCode -eq 200) { $ready = $true; break }
                }
                catch { Start-Sleep -Seconds 1 }
            }
            if (-not $ready -or $server.HasExited) { throw 'detect 站台未能在期限內就緒。' }
            $impeccable = if ($IsWindows) { @{ Command = (Join-Path $repoRoot '.claude/skills/impeccable/scripts/impeccable.cmd'); Prefix = @() } }
                          else { @{ Command = 'sh'; Prefix = @('.claude/skills/impeccable/scripts/impeccable') } }
            function Invoke-Detect([string[]] $Targets) {
                Invoke-Check $impeccable.Command ($impeccable.Prefix + @('detect', '--json') + $Targets)
            }
            # 系統還沒有管理員時所有頁面都導向首次設定，所以先檢查首次設定頁，再建好管理員檢查其他頁面。
            # 首次設定成功會自動以管理員登入：留著這個工作階段（$adminSession）觸發同步。
            Invoke-Detect @("$detectUrl/setup")
            Invoke-RestMethod -Method Post -Uri "$detectUrl/api/admin/setup" -ContentType 'application/json' `
                -Body (@{ username = 'ci-admin'; password = 'ci-admin-password' } | ConvertTo-Json) -SessionVariable adminSession | Out-Null
            Invoke-Detect @("$detectUrl/members", "$detectUrl/admin/login")
            # 管理頁（排程管理、成員管理、管理員帳號）要登入才看得到，改掃前端原始碼（含課程清單頁）。
            Invoke-Detect @('web/src')

            # 以管理員同步樣本課程（同步 API 只有管理員能用），等同步跑完，再取課程頁的網址
            $runId = (Invoke-RestMethod -Method Post "$detectUrl/api/sync" -WebSession $adminSession).runId
            $synced = $false
            for ($attempt = 0; $attempt -lt 60; $attempt++) {
                $run = Invoke-RestMethod "$detectUrl/api/sync/runs/$runId" -WebSession $adminSession
                if ($run.status -ne 'Running') { $synced = $true; break }
                Start-Sleep -Seconds 1
            }
            Write-Host "detect 站台樣本同步：$($run.status)"
            if (-not $synced) { throw 'detect 站台的樣本同步未能在期限內完成。' }
            # Invoke-RestMethod 回傳的 JSON 陣列不要再包 @()，否則會變成只有一個元素（整個陣列）的陣列
            $lessons = Invoke-RestMethod "$detectUrl/api/lessons" -WebSession $adminSession
            $lessonPaths = foreach ($slug in 'cloudberry-garden', 'clockwork-fox') {
                $lesson = $lessons | Where-Object slug -eq $slug
                if (-not $lesson) { throw "detect 站台同步後找不到 $slug 這一課。" }
                "/lessons/$($lesson.id)"
            }
            # 聽力分頁（播放器、語速與口音切換）要先切到該分頁才掃得到
            $lessonPaths += "$($lessonPaths[0])@聽力"
            # 文法分頁（動詞時態填空）：作答前與對答案後各掃一次（對答案由 detect-signed-in.mjs 操作）
            $lessonPaths += "$($lessonPaths[0])@文法"
            $lessonPaths += "$($lessonPaths[1])@文法"
            $lessonPaths += "$($lessonPaths[0])@選詞"
            # 拼字與聽寫分頁（聽寫、聽音拼字、去掉字母還原）：作答前與對答案後各掃一次
            $lessonPaths += "$($lessonPaths[0])@拼字與聽寫"
            $lessonPaths += "$($lessonPaths[1])@拼字與聽寫"
            $lessonPaths += "$($lessonPaths[0])@討論題"
            $lessonPaths += "$($lessonPaths[1])@討論題"
            # 課程清單、統計、系統狀態與課程頁需要登入：以成員進入後掃跑起來的畫面
            # 「錯題與單字卡」（/review）要先有單字卡才有畫面，由 detect-signed-in.mjs 加卡後依序掃空狀態、翻面前後、作答後與完成
            Invoke-Check node (@('web/e2e/detect-signed-in.mjs', $detectUrl, '/lessons', '/stats', '/status', '/review') + $lessonPaths)
        }
        catch {
            Get-Content (Join-Path $detectDir '*.log') -ErrorAction SilentlyContinue
            throw
        }
        finally {
            foreach ($process in $server, $origin) {
                if ($null -ne $process -and -not $process.HasExited) {
                    # 結束整棵行程樹，避免 dotnet run 留下子行程占用連接埠。
                    $process.Kill($true)
                    $process.WaitForExit()
                }
            }
            Remove-Item Env:ASPNETCORE_URLS, Env:EnglishNews__DataRoot, Env:EnglishNews__OriginBaseUrl, Env:EnglishNews__Sync__RssUrl, Env:EnglishNews__Fetch__RequestInterval
            $env:E2E_FIXTURE_ORIGIN_PORT = $previousOriginPort
        }

        Push-Location (Join-Path $repoRoot 'web')
        try {
            Invoke-Check $npxCommand @('playwright', 'test', '--config', 'playwright.ci.config.ts')
        }
        finally { Pop-Location }
    }

    if ($Job -eq 'Publish') {
        # main 在同一個 agent 完成全部檢查後才執行；PR 只跑檢查，不發布。
        Invoke-Check dotnet @('publish', 'src/EnglishNews.Web', '-c', 'Release', '--no-build', '--no-restore', '-o', $PublishDirectory, '-p:SkipFrontendBuild=true', '-p:UseAppHost=false')
        # 部署環境是 Linux 容器：只留 Linux（glibc）的 x64 與 ARM64 原生程式庫，其他平台的用不到，刪掉以縮小發布檔。
        # linux、unix 是不分 CPU 的共用目錄，目前沒有內容，套件日後若用到要保留。
        $runtimesDir = Join-Path $PublishDirectory 'runtimes'
        $keptRuntimes = 'linux-x64', 'linux-arm64'
        if (Test-Path $runtimesDir) {
            Get-ChildItem $runtimesDir -Directory | Where-Object Name -NotIn (@('linux', 'unix') + $keptRuntimes) | Remove-Item -Recurse -Force
        }
        foreach ($runtime in $keptRuntimes) {
            foreach ($library in 'libe_sqlite3.so', 'libquestpdf_skia.so', 'libquestpdf_qpdf.so') {
                if (-not (Test-Path (Join-Path $runtimesDir "$runtime/native/$library") -PathType Leaf)) { throw "發布檔缺少 $runtime 的原生程式庫 $library。" }
            }
        }
        foreach ($required in 'EnglishNews.Web.dll', 'wwwroot/index.html') {
            if (-not (Test-Path (Join-Path $PublishDirectory $required) -PathType Leaf)) {
                throw "發布檔缺少 $required。"
            }
        }
    }
    Write-Host "`n全部檢查通過（$Job）。"
}
finally { Pop-Location }
