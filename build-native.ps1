param([switch]$Portable, [switch]$FrameworkDependent, [string]$SourceRevision = '', [switch]$SourceDirty)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$packageName = if ($Portable) { 'portable' } elseif ($FrameworkDependent) { 'native-lite' } else { 'native' }
$stageApp = Join-Path $projectRoot ("release-native-staging\" + $packageName + "-" + [guid]::NewGuid().ToString('N'))
$releaseApp = Join-Path $projectRoot ("release\" + $packageName)
$backupApp = Join-Path $projectRoot ("release-previous\" + $packageName + "-" + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$validationRoot = Join-Path $projectRoot '.validation_output'
$version = ([xml](Get-Content -LiteralPath (Join-Path $projectRoot 'DeskTodoWidget.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$executableName = "DeskTodoWidget-$version.exe"
. (Join-Path $projectRoot 'Services\ReleasePublishing.ps1')
function Assert-Child([string]$Path) {
    $resolved = [IO.Path]::GetFullPath($Path)
    if (-not $resolved.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes project: $resolved" }
    if (Test-Path -LiteralPath $resolved) {
        if ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing reparse target: $resolved" }
    }
}
@($stageApp,$releaseApp,$backupApp,$validationRoot) | ForEach-Object { Assert-Child $_ }
New-Item -ItemType Directory -Path $validationRoot -Force | Out-Null
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$arguments = @(
    'publish',(Join-Path $projectRoot 'DeskTodoWidget.csproj'),
    '-c','Release','-r','win-x64','--self-contained',$selfContained,'-o',$stageApp,
    '-p:DebugType=None','-p:DebugSymbols=false','-p:NuGetAudit=false',
    '-p:SatelliteResourceLanguages=zh-Hans',
    '-p:PublishSingleFile=true',
    '-p:DebuggerSupport=false',
    '-p:EventSourceSupport=false',
    '-p:MetadataUpdaterSupport=false',
    '-p:HttpActivityPropagationSupport=false',
    '-p:EnableUnsafeBinaryFormatterSerialization=false'
)
if (-not $FrameworkDependent) { $arguments += @('-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true') }
if ($Portable) { $arguments += @('-p:PortableBuild=true') }
& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; installed version was not changed.' }
Get-ChildItem -LiteralPath $stageApp -Filter 'createdump.exe' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Get-ChildItem -LiteralPath $stageApp -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
$stageExe = Join-Path $stageApp 'DeskTodoWidget.exe'
if (-not (Test-Path -LiteralPath $stageExe)) { throw 'Missing executable.' }
Rename-Item -LiteralPath $stageExe -NewName $executableName
$stageExe = Join-Path $stageApp $executableName
$report = Join-Path $validationRoot ($packageName + '-regression.json')
$test = Start-Process -FilePath $stageExe -ArgumentList "--self-test --test-report ""$report""" -WindowStyle Hidden -PassThru
if (-not $test.WaitForExit(120000)) { Stop-Process -Id $test.Id -Force; throw 'Isolated regression timed out.' }
$test.Refresh()
$reportText = ''
if (Test-Path -LiteralPath $report) { $reportText = Get-Content -LiteralPath $report -Raw }
$reportStatus = ''
if ($reportText) {
    try { $reportStatus = ($reportText | ConvertFrom-Json).status } catch { $reportStatus = '' }
}
if ($test.ExitCode -ne 0 -or $reportStatus -ne 'passed') {
    $visibleReport = Join-Path $projectRoot 'ci-regression-report.json'
    if ($reportText) { Set-Content -LiteralPath $visibleReport -Value $reportText -Encoding utf8 }
    Write-Host "SELF_TEST_EXIT=$($test.ExitCode) STATUS=$reportStatus"
    Write-Host $reportText
    throw "Regression failed: $report"
}

# Smoke uses only a copied test fixture, never the personal Data directory.
$smokeData = Join-Path $validationRoot ($packageName + '-smoke.json')
Copy-Item -LiteralPath (Join-Path $projectRoot 'TestData\workspace-visual.json') -Destination $smokeData -Force
$smoke = Start-Process -FilePath $stageExe -ArgumentList "--allow-multiple --show-management --data-path ""$smokeData""" -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Milliseconds 1800
    $smoke.Refresh()
    if ($smoke.HasExited -or -not $smoke.Responding) { throw 'Published program did not respond.' }
} finally {
    if (-not $smoke.HasExited) { Stop-Process -Id $smoke.Id -Force; $smoke.WaitForExit() }
}
$sourceFiles = @(Get-ChildItem -LiteralPath $projectRoot -File | Where-Object { $_.Extension -in '.cs','.xaml','.csproj','.ps1','.cmd','.md' })
foreach ($folder in @('JobKernel','JobKernel.Tests','Models','Services','Views','Properties','TestData','Assets','docs')) {
    $folderPath = Join-Path $projectRoot $folder
    if (Test-Path -LiteralPath $folderPath) {
        # Nested .NET projects generate binaries and machine-specific restore files during publish.
        $sourceFiles += Get-ChildItem -LiteralPath $folderPath -File -Recurse | Where-Object {
            $_.FullName.Substring($folderPath.Length + 1) -notmatch '^(bin|obj)[\\/]'
        }
    }
}
$sourceHashes = @($sourceFiles | Sort-Object FullName | ForEach-Object { [ordered]@{ path=$_.FullName.Substring($projectRoot.Length + 1); sha256=(Get-FileHash -LiteralPath $_.FullName).Hash } })
$files = @(Get-ChildItem -LiteralPath $stageApp -File -Recurse | ForEach-Object { [ordered]@{ path=$_.FullName.Substring($stageApp.Length + 1); sha256=(Get-FileHash -LiteralPath $_.FullName).Hash } })
$manifest = [ordered]@{
    appVersion=$version; builtAt=(Get-Date).ToString('o'); runtime='win-x64'; selfContained=(-not [bool]$FrameworkDependent); portable=[bool]$Portable
    executableName=$executableName
    sourceRevision=$SourceRevision; sourceDirty=[bool]$SourceDirty; sourceFiles=$sourceHashes
    executableSha256=(Get-FileHash -LiteralPath $stageExe).Hash; dotnetSdk=(& dotnet --version)
    regression=(Get-Content -LiteralPath $report -Raw | ConvertFrom-Json); files=$files
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $stageApp 'build-manifest.json') -Encoding utf8
$active = @(Get-Process -Name 'DeskTodoWidget*' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ([IO.Path]::GetDirectoryName($_.Path) -eq $releaseApp) })
if ($active.Count) { throw 'The installed program is running. Close it from the tray, then rerun. Validated build is retained in staging.' }
New-Item -ItemType Directory -Force -Path (Join-Path $projectRoot 'release'),(Join-Path $projectRoot 'release-previous') | Out-Null
Publish-ValidatedDirectory -Stage $stageApp -Release $releaseApp -Backup $backupApp -Files $files
try { Remove-Item -LiteralPath $stageApp -Recurse -Force -ErrorAction Stop }
catch { Write-Verbose "Validated staging copy retained at $stageApp" }
Write-Host "Validated $version release: $releaseApp\$executableName"
