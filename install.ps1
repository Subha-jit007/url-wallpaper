# One-click setup: installs deps if needed and drops a desktop shortcut.
# Run:  powershell -ExecutionPolicy Bypass -File install.ps1
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here

if (-not (Test-Path (Join-Path $here "node_modules\electron"))) {
    Write-Host "Installing dependencies (first run only)..." -ForegroundColor Cyan
    npm install
}

$desktop = [Environment]::GetFolderPath("Desktop")
$lnkPath = Join-Path $desktop "URL Wallpaper.lnk"
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($lnkPath)
$lnk.TargetPath = "wscript.exe"
$lnk.Arguments = "`"$here\start-hidden.vbs`""
$lnk.WorkingDirectory = $here
$icon = Join-Path $here "assets\tray.ico"
if (Test-Path $icon) { $lnk.IconLocation = $icon }
$lnk.Description = "Start the live URL desktop wallpaper"
$lnk.Save()

Write-Host "Done. Double-click 'URL Wallpaper' on your desktop to start it." -ForegroundColor Green
Write-Host "Change the URL any time from the tray icon (bottom-right, near the clock)." -ForegroundColor Green
