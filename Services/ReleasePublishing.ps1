function Move-ReleaseDirectory([string]$Source, [string]$Destination) {
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        try { [IO.Directory]::Move($Source, $Destination); return }
        catch [IO.IOException] {
            if ($attempt -eq 4) { throw }
            Start-Sleep -Milliseconds 350
        }
        catch [UnauthorizedAccessException] {
            if ($attempt -eq 4) { throw }
            Start-Sleep -Milliseconds 350
        }
    }
}

function Publish-ValidatedDirectory([string]$Stage, [string]$Release, [string]$Backup, [object[]]$Files) {
    $Stage = [IO.Path]::GetFullPath($Stage)
    $Release = [IO.Path]::GetFullPath($Release)
    $Backup = [IO.Path]::GetFullPath($Backup)
    if ($Stage -eq $Release -or $Backup -eq $Release -or (Test-Path -LiteralPath $Backup)) { throw 'Invalid release destinations.' }
    if (-not (Test-Path -LiteralPath $Stage -PathType Container)) { throw 'Validated staging directory is missing.' }
    $ready = Join-Path ([IO.Path]::GetDirectoryName($Release)) ('.ready-' + [guid]::NewGuid().ToString('N'))
    $movedPrevious = $false
    try {
        # The recently tested single-file EXE can leave its staging directory
        # temporarily locked. Promote a fresh copy, verified before touching the old app.
        Copy-Item -LiteralPath $Stage -Destination $ready -Recurse -ErrorAction Stop
        foreach ($file in $Files) {
            $target = [IO.Path]::GetFullPath((Join-Path $ready $file.path))
            if (-not $target.StartsWith($ready + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid release file path.' }
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $file.sha256) { throw "Release copy verification failed: $($file.path)" }
        }
        $active = @(Get-Process -Name 'DeskTodoWidget*' -ErrorAction SilentlyContinue | Where-Object {
            $_.Path -and ([IO.Path]::GetDirectoryName($_.Path) -eq $Release)
        })
        if ($active.Count) { throw 'Close the installed program from the tray before replacing it.' }
        if (Test-Path -LiteralPath (Join-Path $Release 'Data')) {
            Copy-Item -LiteralPath (Join-Path $Release 'Data') -Destination (Join-Path $ready 'Data') -Recurse -ErrorAction Stop
        }
        if (Test-Path -LiteralPath $Release) {
            Move-ReleaseDirectory $Release $Backup
            $movedPrevious = $true
        }
        try { Move-ReleaseDirectory $ready $Release }
        catch {
            if ($movedPrevious -and -not (Test-Path -LiteralPath $Release)) { Move-ReleaseDirectory $Backup $Release }
            throw
        }
    }
    finally {
        if (Test-Path -LiteralPath $ready) {
            try { Remove-Item -LiteralPath $ready -Recurse -Force -ErrorAction Stop }
            catch { Write-Verbose "Unpromoted copy retained at $ready" }
        }
    }
}
