# Copies Disc Copy Helper onto this computer and makes shortcuts. No admin rights needed.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$step = 'starting'
try {
    $step = 'checking Windows'
    $net = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue).Release
    if ($net -lt 528040) { throw 'This computer needs .NET Framework 4.8. Run Windows Update, then try again.' }

    $step = 'closing check'
    if (Get-Process DiscCopyHelper -ErrorAction SilentlyContinue) { throw 'Disc Copy Helper is open. Close it, then run the installer again.' }

    $step = 'copying the program'
    $folder = Join-Path $env:LOCALAPPDATA 'Programs\DiscCopyHelper'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $exe = Join-Path $folder 'DiscCopyHelper.exe'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DiscCopyHelper.exe') -Destination $exe -Force
    Unblock-File -LiteralPath $exe

    # Where reports go, if whoever prepared this installer filled that in.
    $step = 'setting up reports'
    $config = Join-Path $PSScriptRoot 'report.config'
    if (Test-Path -LiteralPath $config) {
        $data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DiscCopyHelper'
        New-Item -ItemType Directory -Force -Path $data | Out-Null
        Copy-Item -LiteralPath $config -Destination (Join-Path $data 'report.config') -Force
    }

    $step = 'making shortcuts'
    $shell = New-Object -ComObject WScript.Shell
    foreach ($place in 'Desktop', 'Programs') {
        $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath($place)) 'Disc Copy Helper.lnk'))
        $link.TargetPath = $exe
        $link.WorkingDirectory = $folder
        $link.Save()
    }

    [System.Windows.Forms.MessageBox]::Show("Installed. Look for 'Disc Copy Helper' on your Desktop.`n`nIt will open now.", 'Disc Copy Helper') | Out-Null
    $step = 'opening the program'
    Start-Process -FilePath $exe
}
catch {
    $details = "DCH-901 while $step`r`n$(Get-Date -Format o)`r`n$([Environment]::OSVersion.VersionString)`r`n$($_ | Out-String)"
    try { Set-Clipboard -Value $details } catch { $details += "`r`n(Could not copy to the clipboard: $_)" }
    [System.Windows.Forms.MessageBox]::Show("DCH-901: The program could not be installed.`n`nThe details below have been copied. Paste them into a message to the person who helps you.`n`n$details", 'Disc Copy Helper') | Out-Null
    exit 0
}
