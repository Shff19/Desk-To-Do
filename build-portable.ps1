$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location -LiteralPath $projectRoot
$appName = -join @([char]0x684C, [char]0x9762, [char]0x5F85, [char]0x529E, [char]0x52A9, [char]0x624B)

$validationRoot = Join-Path $projectRoot '.validation_output'
$stageRoot = Join-Path $projectRoot 'release-staging'
$releaseRoot = Join-Path $projectRoot 'release'
$backupRoot = Join-Path $projectRoot 'release-previous'
$stageApp = Join-Path $stageRoot $appName
$releaseApp = Join-Path $releaseRoot $appName
$backupApp = Join-Path $backupRoot ($appName + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))

New-Item -ItemType Directory -Force -Path $validationRoot | Out-Null
py -3 -m py_compile .\DeskTodoPortable.py
py -3 .\DeskTodoPortable.py --self-test (Join-Path $validationRoot 'source-data-selftest.json')
if ($LASTEXITCODE -ne 0) { throw 'Source data self-test failed.' }
py -3 .\DeskTodoPortable.py --ui-self-test (Join-Path $validationRoot 'source-ui-selftest.json') --test-report (Join-Path $validationRoot 'source-ui-report.json')
if ($LASTEXITCODE -ne 0) { throw 'Source UI self-test failed.' }

if (Test-Path -LiteralPath $stageRoot) {
    $resolvedStage = [IO.Path]::GetFullPath($stageRoot)
    if ($resolvedStage -ne ([IO.Path]::GetFullPath((Join-Path $projectRoot 'release-staging')))) { throw 'Invalid portable staging path.' }
    if ((Get-Item -LiteralPath $resolvedStage).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Staging is a reparse point.' }
    Remove-Item -LiteralPath $resolvedStage -Recurse -Force
}
py -3 -m PyInstaller --noconfirm --clean --windowed --onedir `
    --name $appName `
    --distpath $stageRoot `
    --workpath .\release-build `
    --specpath .\release-spec `
    .\DeskTodoPortable.py

$stageExe = Join-Path $stageApp "$appName.exe"
if (-not (Test-Path -LiteralPath $stageExe)) { throw 'PyInstaller did not produce the expected executable.' }

function Invoke-PackageTest([string[]] $TestArguments, [string] $FailureMessage) {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $stageExe
    $startInfo.UseShellExecute = $false
    $startInfo.Arguments = ($TestArguments | ForEach-Object { '"' + $_.Replace('"', '\"') + '"' }) -join ' '
    $testProcess = [System.Diagnostics.Process]::Start($startInfo)
    $testProcess.WaitForExit()
    if ($testProcess.ExitCode -ne 0) { throw $FailureMessage }
}

Invoke-PackageTest @('--self-test', (Join-Path $validationRoot 'package-data-selftest.json')) 'Packaged data self-test failed.'
Invoke-PackageTest @('--ui-self-test', (Join-Path $validationRoot 'package-ui-selftest.json'), '--test-report', (Join-Path $validationRoot 'package-ui-report.json')) 'Packaged UI self-test failed.'

$manifest = [ordered]@{
    appVersion = '2.5.3'
    builtAt = (Get-Date).ToString('o')
    sourceSha256 = (Get-FileHash -LiteralPath .\DeskTodoPortable.py -Algorithm SHA256).Hash
    python = (py -3 --version 2>&1 | Out-String).Trim()
    pyInstaller = (py -3 -m PyInstaller --version 2>&1 | Out-String).Trim()
    sourceUiChecks = 49
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stageApp 'build-manifest.json') -Encoding UTF8

New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
if (Test-Path -LiteralPath $releaseApp) { Move-Item -LiteralPath $releaseApp -Destination $backupApp }
try {
    New-Item -ItemType Directory -Force -Path $releaseRoot | Out-Null
    Move-Item -LiteralPath $stageApp -Destination $releaseApp
} catch {
    if ((-not (Test-Path -LiteralPath $releaseApp)) -and (Test-Path -LiteralPath $backupApp)) {
        Move-Item -LiteralPath $backupApp -Destination $releaseApp
    }
    throw
}

Write-Host "Validated and published: $releaseApp\$appName.exe"
