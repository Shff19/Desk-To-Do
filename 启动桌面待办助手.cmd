@echo off
setlocal
set "WIDGET_ROOT=%~dp0"
set "NATIVE_DIR=%WIDGET_ROOT%release\native"
set "TARGET_EXE="
if exist "%NATIVE_DIR%" (
    for /f "usebackq delims=" %%F in (`powershell -NoProfile -Command "$f = Get-ChildItem -LiteralPath $env:NATIVE_DIR -Filter 'DeskTodoWidget-*.exe' -File -ErrorAction SilentlyContinue | Sort-Object { if ($_.BaseName -match '(\d+(?:\.\d+)+)') { [version]$Matches[1] } else { [version]'0.0' } } -Descending | Select-Object -First 1; if ($f) { $f.FullName }"`) do set "TARGET_EXE=%%F"
)
if defined TARGET_EXE if exist "%TARGET_EXE%" (
    start "" "%TARGET_EXE%"
    exit /b 0
)
if exist "%NATIVE_DIR%\DeskTodoWidget.exe" (
    start "" "%NATIVE_DIR%\DeskTodoWidget.exe"
    exit /b 0
)
echo Native DeskTodoWidget was not found in release\native.
echo Build it with build-native.ps1 or restore a previous native release.
echo Legacy Python/Tk data is separate and will not be opened automatically.
pause
exit /b 1
