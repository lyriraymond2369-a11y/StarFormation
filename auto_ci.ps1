<#
.SYNOPSIS
    StarFormation 自动化 CI 流水线：Git 检查 -> 代码编译检查 -> Unity EditMode 测试 -> Git Commit / Push
.DESCRIPTION
    1. 检查 Git 工作区是否有改动，无改动则提示并正常退出（exit 0）。
    2. 代码检查（支持 -SkipLint 跳过）：查找 StarGrid.Core*.csproj，若存在且本地有 dotnet CLI，则执行 dotnet build --no-restore -v quiet。
    3. 自动扫描 E:\Unity 定位 Unity.exe（优先匹配 ProjectSettings\ProjectVersion.txt 中的 m_EditorVersion，找不到精确匹配时回退首个扫描结果，支持 -UnityPath 手动覆盖）。
    4. 运行 Unity BatchMode EditMode 测试，日志输出到 Logs\editmode_test.log，报告输出到 TestResults_EditMode.xml。
    5. 解析 NUnit XML 报告并输出总计/通过/失败数；若存在失败或结果不是 Passed，终止并返回非 0 退出码。
    6. 全部通过后执行 git add -A（排除临时测试报告）并 git commit -m $Message；支持可选 -Push 参数执行 git push。
    7. 脚本结束后自动清理临时生成的 TestResults_EditMode.xml。
.EXAMPLE
    .\auto_ci.ps1 -Message "feat: 新增风系连携逻辑"
.EXAMPLE
    .\auto_ci.ps1 -Message "fix: 修复3x3阵型边界判定" -Push
.EXAMPLE
    .\auto_ci.ps1 -Message "chore: 跳过前置编译检查" -SkipLint -UnityPath "E:\Unity\6000.3.18f1\Editor\Unity.exe"
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Message,

    [string]$UnityPath = "",

    [string]$UnitySearchRoot = "E:\Unity",

    [string]$ProjectPath = "",

    [string]$TestResultsPath = "",

    [switch]$SkipLint,

    [switch]$Push
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ProjectPath)) {
    $ProjectPath = if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) { $PSScriptRoot } else { (Get-Location).Path }
}

if ([string]::IsNullOrWhiteSpace($TestResultsPath)) {
    $TestResultsPath = Join-Path $ProjectPath "TestResults_EditMode.xml"
}

$script:ExitCode = 0

function Write-Step {
    param([string]$Text)
    Write-Host "`n=== $Text ===" -ForegroundColor Cyan
}

function Get-ProjectUnityVersion {
    param([string]$RootPath)

    $versionFile = Join-Path $RootPath "ProjectSettings\ProjectVersion.txt"
    if (-not (Test-Path -Path $versionFile -PathType Leaf)) {
        return $null
    }

    $lines = Get-Content -Path $versionFile -Encoding UTF8
    foreach ($line in $lines) {
        if ($line -match '^\s*m_EditorVersion:\s*(\S+)') {
            return $Matches[1].Trim()
        }
    }
    return $null
}

function Resolve-UnityExecutable {
    param(
        [string]$ManualPath,
        [string]$SearchRoot,
        [string]$RootPath
    )

    if (-not [string]::IsNullOrWhiteSpace($ManualPath)) {
        if (Test-Path -Path $ManualPath -PathType Leaf) {
            Write-Host "使用手动指定的 Unity.exe: $ManualPath" -ForegroundColor Gray
            return $ManualPath
        }
        Write-Host "手动指定的 Unity 编辑器不存在: $ManualPath" -ForegroundColor Red
        return $null
    }

    if (-not (Test-Path -Path $SearchRoot -PathType Container)) {
        Write-Host "扫描目录不存在: $SearchRoot，请通过 -UnityPath 参数手动指定 Unity.exe 路径。" -ForegroundColor Red
        return $null
    }

    Write-Host "正在扫描 $SearchRoot 查找 Unity.exe..."
    $candidates = @(Get-ChildItem -Path $SearchRoot -Filter "Unity.exe" -Recurse -File -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) {
        Write-Host "在 $SearchRoot 下未找到任何 Unity.exe，请通过 -UnityPath 参数手动指定路径。" -ForegroundColor Red
        return $null
    }

    $targetVersion = Get-ProjectUnityVersion -RootPath $RootPath
    if (-not [string]::IsNullOrWhiteSpace($targetVersion)) {
        Write-Host "读取到项目 Unity 版本 (m_EditorVersion): $targetVersion"
        $escapedVersion = [regex]::Escape($targetVersion)
        $exactMatch = $candidates | Where-Object { $_.FullName -match $escapedVersion } | Select-Object -First 1
        if ($exactMatch) {
            Write-Host "匹配到精确版本 Unity.exe: $($exactMatch.FullName)" -ForegroundColor Green
            return $exactMatch.FullName
        }
        Write-Host "未找到版本 $targetVersion 的精确匹配，回退到扫描到的第一个 Unity.exe。" -ForegroundColor Yellow
    } else {
        Write-Host "未读取到 ProjectSettings\ProjectVersion.txt 中的 m_EditorVersion，使用扫描到的第一个 Unity.exe。" -ForegroundColor Yellow
    }

    $fallback = $candidates[0].FullName
    Write-Host "使用回退 Unity.exe: $fallback" -ForegroundColor Yellow
    return $fallback
}

function Invoke-AutoCIPipeline {
    Push-Location -Path $ProjectPath
    try {
        # 1. 检查 Git 工作区
        Write-Step "1. 检查 Git 工作区"
        $gitStatus = @(git status --porcelain)
        if ($LASTEXITCODE -ne 0) {
            Write-Host "执行 git status 失败，请确认当前目录是有效的 Git 仓库。" -ForegroundColor Red
            $script:ExitCode = $LASTEXITCODE
            return
        }
        if ([string]::IsNullOrWhiteSpace(($gitStatus -join "`n"))) {
            Write-Host "工作区没有需要提交的改动，流程正常退出。" -ForegroundColor Yellow
            $script:ExitCode = 0
            return
        }
        Write-Host ($gitStatus -join "`n")

        # 2. 代码检查（支持 -SkipLint 跳过）
        if (-not $SkipLint) {
            Write-Step "2. 执行代码检查"
            $coreCsproj = Get-ChildItem -Path $ProjectPath -Filter "StarGrid.Core*.csproj" -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
            $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
            if ($coreCsproj -and $dotnetCmd) {
                $assetsJson = Join-Path $ProjectPath ("Temp\obj\{0}\project.assets.json" -f $coreCsproj.BaseName)
                if (Test-Path -Path $assetsJson -PathType Leaf) {
                    Write-Host "发现 $($coreCsproj.Name)，运行 dotnet build --no-restore -v quiet..."
                    & dotnet build $coreCsproj.FullName --no-restore -v quiet
                } else {
                    Write-Host "发现 $($coreCsproj.Name)（未检测到 project.assets.json），运行 dotnet build -v quiet..."
                    & dotnet build $coreCsproj.FullName -v quiet
                }
                if ($LASTEXITCODE -ne 0) {
                    Write-Host "代码检查/编译失败，已终止流水线。" -ForegroundColor Red
                    $script:ExitCode = $LASTEXITCODE
                    return
                }
                Write-Host "StarGrid.Core 编译检查通过。" -ForegroundColor Green
            } else {
                Write-Host "未找到 StarGrid.Core*.csproj 或未安装 dotnet CLI，跳过前置编译检查。" -ForegroundColor Yellow
            }
        } else {
            Write-Step "2. 跳过代码检查 (-SkipLint)"
        }

        # 3. 定位 Unity.exe
        Write-Step "3. 定位 Unity 编辑器"
        $resolvedUnityPath = Resolve-UnityExecutable -ManualPath $UnityPath -SearchRoot $UnitySearchRoot -RootPath $ProjectPath
        if ([string]::IsNullOrWhiteSpace($resolvedUnityPath)) {
            $script:ExitCode = 1
            return
        }

        # 4. 运行 Unity BatchMode EditMode 测试
        Write-Step "4. 运行 Unity BatchMode EditMode 测试"
        $logsDir = Join-Path $ProjectPath "Logs"
        if (-not (Test-Path -Path $logsDir -PathType Container)) {
            New-Item -ItemType Directory -Path $logsDir -Force | Out-Null
        }
        $logFilePath = Join-Path $logsDir "editmode_test.log"

        if (Test-Path -Path $TestResultsPath -PathType Leaf) {
            Remove-Item -Path $TestResultsPath -Force
        }

        $unityArgs = @(
            "-batchmode",
            "-nographics",
            "-projectPath", "`"$ProjectPath`"",
            "-runTests",
            "-testPlatform", "EditMode",
            "-testResults", "`"$TestResultsPath`"",
            "-logFile", "`"$logFilePath`""
        )

        Write-Host "正在启动 Unity BatchMode 测试（请确保当前没有用 Unity 编辑器打开此项目）..."
        Write-Host "日志输出: $logFilePath" -ForegroundColor Gray
        $process = Start-Process -FilePath $resolvedUnityPath -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow

        # 5. 解析 NUnit XML 测试报告
        Write-Step "5. 解析 NUnit XML 测试报告"
        if (-not (Test-Path -Path $TestResultsPath -PathType Leaf)) {
            Write-Host "未生成测试报告 $TestResultsPath (Unity ExitCode: $($process.ExitCode))，请查看 $logFilePath" -ForegroundColor Red
            $script:ExitCode = if ($process.ExitCode -ne 0) { $process.ExitCode } else { 1 }
            return
        }

        [xml]$xml = Get-Content -Path $TestResultsPath -Encoding UTF8
        $testRun = $xml.'test-run'
        if ($null -eq $testRun) {
            Write-Host "测试报告格式异常（缺少 test-run 节点），请查看 $logFilePath" -ForegroundColor Red
            $script:ExitCode = 1
            return
        }

        $total = [int]$testRun.total
        $passed = [int]$testRun.passed
        $failed = [int]$testRun.failed
        $result = [string]$testRun.result

        Write-Host "测试结果: $result | 总计: $total | 通过: $passed | 失败: $failed"

        if ($failed -gt 0 -or $result -ne "Passed") {
            $failedCases = $xml.SelectNodes("//test-case[@result='Failed']")
            if ($failedCases -and $failedCases.Count -gt 0) {
                Write-Host "失败用例:" -ForegroundColor Red
                foreach ($tc in $failedCases) {
                    Write-Host "  - $($tc.fullname)" -ForegroundColor Red
                }
            }
            Write-Host "EditMode 测试未全部通过，已终止提交！" -ForegroundColor Red
            $script:ExitCode = if ($process.ExitCode -ne 0) { $process.ExitCode } else { 1 }
            return
        }

        if ($process.ExitCode -ne 0) {
            Write-Host "Unity 进程异常退出 (ExitCode: $($process.ExitCode))，请查看 $logFilePath" -ForegroundColor Red
            $script:ExitCode = $process.ExitCode
            return
        }

        Write-Host "所有 EditMode 测试通过！" -ForegroundColor Green

        # 6. Git Commit（可选 Push）
        Write-Step "6. 执行 Git Commit"
        # 在 git add -A 前先移除临时测试报告，避免误提交
        if (Test-Path -Path $TestResultsPath -PathType Leaf) {
            Remove-Item -Path $TestResultsPath -Force -ErrorAction SilentlyContinue
        }

        git add -A
        if ($LASTEXITCODE -ne 0) {
            Write-Host "git add 失败。" -ForegroundColor Red
            $script:ExitCode = $LASTEXITCODE
            return
        }

        git commit -m $Message
        if ($LASTEXITCODE -ne 0) {
            Write-Host "git commit 失败。" -ForegroundColor Red
            $script:ExitCode = $LASTEXITCODE
            return
        }
        Write-Host "提交成功: $Message" -ForegroundColor Green

        if ($Push) {
            Write-Step "7. 推送到远程仓库"
            git push
            if ($LASTEXITCODE -ne 0) {
                Write-Host "git push 失败。" -ForegroundColor Red
                $script:ExitCode = $LASTEXITCODE
                return
            }
            Write-Host "推送成功！" -ForegroundColor Green
        }

        Write-Host "`n自动化 CI 流水线全部完成！" -ForegroundColor Green
    }
    finally {
        # 7. 兜底清理临时测试报告（无论成功或失败均确保清理）
        if (Test-Path -Path $TestResultsPath -PathType Leaf) {
            Remove-Item -Path $TestResultsPath -Force -ErrorAction SilentlyContinue
        }
        Pop-Location
    }
}

Invoke-AutoCIPipeline
exit $script:ExitCode
