$ErrorActionPreference = 'Stop'
$targetExe = "C:\github-projects\antivity-manager\src\AntigravityAccountManager.App\bin\Release\net10.0-windows\AntigravityAccountManager.App.exe"
$workDir = Split-Path $targetExe -Parent

if (-not (Test-Path $targetExe)) {
    throw "Release executable not found: $targetExe"
}

$wsh = New-Object -ComObject WScript.Shell

$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) "Antigravity Account Manager.lnk"
$sc1 = $wsh.CreateShortcut($desktopLink)
$sc1.TargetPath = $targetExe
$sc1.WorkingDirectory = $workDir
$sc1.IconLocation = "$targetExe,0"
$sc1.Description = "Antigravity Account Manager (Local Windows Profile Switcher)"
$sc1.Save()
Write-Host "Created Desktop shortcut: $desktopLink"

$startMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) "Antigravity Account Manager.lnk"
$sc2 = $wsh.CreateShortcut($startMenuLink)
$sc2.TargetPath = $targetExe
$sc2.WorkingDirectory = $workDir
$sc2.IconLocation = "$targetExe,0"
$sc2.Description = "Antigravity Account Manager (Local Windows Profile Switcher)"
$sc2.Save()
Write-Host "Created Start Menu shortcut: $startMenuLink"
