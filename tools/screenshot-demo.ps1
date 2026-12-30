# Takes README screenshots on Windows: sets up made-up pictures and virtual discs, drives
# Disc Copy Helper by itself, saves many more screenshots than needed, then puts everything back.
#   powershell -ExecutionPolicy Bypass -File tools\screenshot-demo.ps1
# Don't touch the mouse or keyboard while it runs. Your own Disc Copy Helper settings are
# moved aside and brought back afterwards. If it was cut off, run it again with -Restore.
param([switch]$Restore, [string]$Exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes, WindowsBase

function Wait-Seconds($s) { Start-Sleep -Milliseconds ([int]($s * 1000)) }
$app = $null

$appData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DiscCopyHelper'
$saved = "$appData.before-demo"
$demo = 'C:\DiscCopyDemo'
$iso = Join-Path $demo 'disc1.iso'
$iso2 = Join-Path $demo 'disc2.iso'
$flag = 'screenshot-demo.flag'     # marks folders this script made, so it only deletes those

function Restore-Everything {
    foreach ($image in $iso, $iso2) {
        try { if (Test-Path $image) { Dismount-DiskImage -ImagePath $image | Out-Null } }
        catch { Write-Warning "Could not eject the virtual disc $image. Right-click its drive and choose Eject." }
    }
    if (Test-Path (Join-Path $appData $flag)) { Remove-Item -Recurse -Force $appData }
    if ((Test-Path $saved) -and -not (Test-Path $appData)) { Rename-Item $saved (Split-Path $appData -Leaf) }
    if (Test-Path (Join-Path $demo $flag)) { Remove-Item -Recurse -Force $demo }
    Write-Host 'Your settings are back the way they were.'
}

if (Get-Process DiscCopyHelper -ErrorAction SilentlyContinue) { throw 'Close Disc Copy Helper first.' }
if ($Restore) { Restore-Everything; return }
if ((Test-Path $demo) -or (Test-Path $saved)) { throw 'An earlier run was not finished. Run again with -Restore first.' }
if (Get-CimInstance Win32_CDROMDrive | Where-Object MediaLoaded) { throw 'Take any real disc out of the computer first.' }

# On the USB stick the program sits beside this script; in the repository it is the build output.
$beside = Join-Path $PSScriptRoot 'DiscCopyHelper.exe'
if (Test-Path $beside) { $output = Join-Path $PSScriptRoot 'spares'; if (-not $Exe) { $Exe = $beside } }
else {
    $output = Join-Path $PSScriptRoot '..\docs\screenshots\spares'
    if (-not $Exe) { $Exe = Join-Path $PSScriptRoot '..\src\bin\Release\net48\DiscCopyHelper.exe' }
}
if (-not (Test-Path $Exe)) { throw "Program not found: $Exe  (build it, or give -Exe)" }
$output = Join-Path $output (Get-Date -Format 'yyyy-MM-dd HHmmss')

$random = New-Object Random 7
function Color($r, $g, $b) { [Drawing.Color]::FromArgb($r, $g, $b) }
function Brush($c) { New-Object Drawing.SolidBrush $c }
function Points($list) { , [Drawing.Point[]]($list | ForEach-Object { New-Object Drawing.Point $_[0], $_[1] }) }

# A simple made-up landscape with a camera date.
function New-Picture($path, $taken) {
    $image = New-Object Drawing.Bitmap 1200, 900
    $g = [Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'AntiAlias'
    $skies = @(
        @((Color 90 160 235), (Color 200 230 255)), @((Color 250 140 90), (Color 255 220 150)),
        @((Color 60 80 150), (Color 230 150 160)), @((Color 130 190 240), (Color 240 248 255)))
    $sky = $skies[$random.Next($skies.Count)]
    $horizon = $random.Next(500, 600)
    $area = New-Object Drawing.Rectangle 0, 0, 1200, $horizon
    $fade = New-Object Drawing.Drawing2D.LinearGradientBrush $area, $sky[0], $sky[1], 90
    $g.FillRectangle($fade, $area)
    $size = $random.Next(100, 170)
    $g.FillEllipse((Brush (Color 255 236 150)), $random.Next(100, 950), $random.Next(60, 240), $size, $size)
    $layer = 0
    foreach ($c in (Color 110 130 160), (Color 70 120 90), (Color 50 100 60)) {
        $hill = @(, @(0, 900))
        for ($x = 0; $x -le 1400; $x += 200) { $hill += , @($x, ($horizon - $random.Next(0, 220) + $layer * 80)) }
        $hill += , @(1200, 900)
        $g.FillPolygon((Brush $c), (Points $hill))
        $layer++
    }
    $grounds = (Color 60 120 180), (Color 105 160 70), (Color 225 200 140)
    $g.FillRectangle((Brush $grounds[$random.Next(3)]), 0, ($horizon + 90), 1200, 900)
    for ($i = $random.Next(2, 8); $i -gt 0; $i--) {
        $x = $random.Next(0, 1200); $y = $random.Next(($horizon + 90), 840); $h = $random.Next(90, 200); $w = [int]($h / 3)
        $g.FillRectangle((Brush (Color 90 60 40)), ($x - 8), ($y - 20), 16, 45)
        $g.FillPolygon((Brush (Color 30 85 50)), (Points @(@(($x - $w), $y), @($x, ($y - $h)), @(($x + $w), $y))))
    }
    $date = [Runtime.Serialization.FormatterServices]::GetUninitializedObject([Drawing.Imaging.PropertyItem])
    $date.Id = 0x0132; $date.Type = 2
    $date.Value = [Text.Encoding]::ASCII.GetBytes($taken + [char]0)
    $date.Len = $date.Value.Length
    $image.SetPropertyItem($date)
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $image.Save($path, [Drawing.Imaging.ImageFormat]::Jpeg)
    $g.Dispose(); $image.Dispose()
}

try {
New-Item -ItemType Directory $demo | Out-Null
Set-Content (Join-Path $demo $flag) 'made by screenshot-demo.ps1'
Write-Host 'Drawing pictures...'

$number = 100
$albums = [ordered]@{ '2008-07-04 Lake trip' = 14; '2008-12-25 Christmas morning' = 9; '2009-05-16 Garden' = 11
                      '2009-08-02 Seaside' = 12; '2010-03-20 Spring walk' = 8 }
foreach ($name in $albums.Keys) {
    $day = $name.Substring(0, 10).Replace('-', ':')
    for ($i = 0; $i -lt $albums[$name]; $i++) {
        $number++
        New-Picture "$demo\Pictures\$name\IMG_0$number.jpg" ('{0} 10:{1:00}:00' -f $day, $i)
    }
}
for ($i = 0; $i -lt 4; $i++) { $number++; New-Picture "$demo\Pictures\Deleted pictures\2009-05-16 Garden\IMG_0$number.jpg" '2009:05:16 12:00:00' }
for ($i = 0; $i -lt 18; $i++) { $number++; New-Picture "$demo\Disc1\DCIM\IMG_0$number.jpg" ('2011:06:11 10:{0:00}:00' -f $i) }
for ($i = 0; $i -lt 10; $i++) { $number++; New-Picture "$demo\Disc2\DCIM\IMG_0$number.jpg" ('2011:09:03 14:{0:00}:00' -f $i) }
# The second disc repeats some of the first, so there are duplicates to show.
Get-ChildItem "$demo\Disc1\DCIM" | Select-Object -First 5 | Copy-Item -Destination "$demo\Disc2\DCIM"

# Turn each disc folder into an ISO with Windows' own disc-burning component, then mount it.
Write-Host 'Making a virtual disc...'
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
public static class DemoIso
{
    public static void Save(object source, string path)
    {
        var stream = (IStream)source;
        var buffer = new byte[65536];
        var count = Marshal.AllocHGlobal(4);
        try
        {
            using (var file = File.Create(path))
                while (true)
                {
                    stream.Read(buffer, buffer.Length, count);
                    int read = Marshal.ReadInt32(count);
                    if (read == 0) break;
                    file.Write(buffer, 0, read);
                }
        }
        finally { Marshal.FreeHGlobal(count); }
    }
}
'@
foreach ($disc in @(@("$demo\Disc1", $iso), @("$demo\Disc2", $iso2))) {
    $builder = New-Object -ComObject IMAPI2FS.MsftFileSystemImage
    $builder.FileSystemsToCreate = 3     # ISO 9660 and Joliet (long names)
    $builder.VolumeName = 'PHOTOS'
    $builder.Root.AddTree($disc[0], $false)
    [DemoIso]::Save($builder.CreateResultImage().ImageStream, $disc[1])
}

# Settings for the program: demo folders only, tutorial already seen.
if (Test-Path $appData) { Rename-Item $appData (Split-Path $saved -Leaf) }
New-Item -ItemType Directory $appData | Out-Null
Set-Content (Join-Path $appData $flag) 'made by screenshot-demo.ps1'
Set-Content (Join-Path $appData 'tutorial-shown.txt') 'yes'
# So the screens look set up for reports. This address goes nowhere.
Set-Content (Join-Path $appData 'report.config') 'url=http://127.0.0.1:9/hook'
New-Item -ItemType Directory "$demo\Backup" | Out-Null
Set-Content "$demo\Pictures\.disccopyhelper-id" 'demo-pictures'
Set-Content "$demo\Backup\.disccopyhelper-id" 'demo-backup'
Set-Content (Join-Path $appData 'settings.txt') -Encoding UTF8 -Value @(
    "folder`tdemo-pictures`t$demo\Pictures",
    "backup`tdemo-backup`t$demo\Backup")
# ---- driving the program ---------------------------------------------------
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DemoWindows
{
    public struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool Each(IntPtr window, IntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr extra);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int what, out Rect rect, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);

    public static int ProcessOf(IntPtr window) { uint id; GetWindowThreadProcessId(window, out id); return (int)id; }

    public static string Title(IntPtr window) { var text = new StringBuilder(256); GetWindowText(window, text, 256); return text.ToString(); }

    // The window as seen on screen, without the invisible resize border.
    public static Rect Bounds(IntPtr window)
    {
        Rect r;
        if (DwmGetWindowAttribute(window, 9, out r, 16) != 0) GetWindowRect(window, out r);
        return r;
    }

    // The program's visible windows, front first.
    public static IntPtr[] Of(int process)
    {
        var found = new List<IntPtr>();
        EnumWindows((w, x) =>
        {
            if (IsWindowVisible(w) && ProcessOf(w) == process)
            {
                var r = Bounds(w);
                if (r.Right - r.Left > 40 && r.Bottom - r.Top > 20) found.Add(w);
            }
            return true;
        }, IntPtr.Zero);
        return found.ToArray();
    }
}
'@
[DemoWindows]::SetProcessDPIAware() | Out-Null
$count = 0

# Never type or click unless the program is in front, so nothing else can be affected.
function Assert-Front {
    for ($try = 0; $try -lt 10; $try++) {
        if ([DemoWindows]::ProcessOf([DemoWindows]::GetForegroundWindow()) -eq $app.Id) { return }
        $front = [DemoWindows]::Of($app.Id) | Select-Object -First 1
        if ($front) { [DemoWindows]::SetForegroundWindow($front) | Out-Null }
        (New-Object -ComObject WScript.Shell).AppActivate($app.Id) | Out-Null
        if ($try -ge 3 -and $front) {       # Windows sometimes refuses; this it allows
            [DemoWindows]::ShowWindow($main, 6) | Out-Null
            [DemoWindows]::ShowWindow($main, 9) | Out-Null
        }
        Wait-Seconds 0.5
    }
    throw 'Disc Copy Helper is not in front.'
}

function Send-Keys($keys, $wait = 1) { Close-Problem; Assert-Front; [System.Windows.Forms.SendKeys]::SendWait($keys); Wait-Seconds $wait }

function Find-Control($name) {
    foreach ($window in [DemoWindows]::Of($app.Id)) {
        $all = [System.Windows.Automation.AutomationElement]::FromHandle($window).FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($item in $all) { if ($item.Current.Name -like $name -and -not $item.Current.IsOffscreen) { return $item } }
    }
}

function Wait-Control($name, $seconds = 40) {
    for ($end = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $end; Wait-Seconds 0.5) {
        Close-Problem
        $item = Find-Control $name
        if ($item -and $item.Current.IsEnabled) { return $item }
    }
    throw "Did not appear: $name"
}

function Click($name, [switch]$Right, $wait = 1.5) {
    $box = (Wait-Control $name 15).Current.BoundingRectangle
    Assert-Front
    [DemoWindows]::SetCursorPos([int]($box.X + $box.Width / 2), [int]($box.Y + $box.Height / 2)) | Out-Null
    $down, $up = if ($Right) { 8, 16 } else { 2, 4 }
    [DemoWindows]::mouse_event($down, 0, 0, 0, [IntPtr]::Zero)
    [DemoWindows]::mouse_event($up, 0, 0, 0, [IntPtr]::Zero)
    Wait-Seconds $wait
}

# A picture of the program's windows (including open menus) and nothing else around them.
function Shot($name) {
    Close-Problem
    Assert-Front
    $boxes = [DemoWindows]::Of($app.Id) | ForEach-Object { [DemoWindows]::Bounds($_) }
    $left = ($boxes | ForEach-Object { $_.Left } | Measure-Object -Minimum).Minimum
    $top = ($boxes | ForEach-Object { $_.Top } | Measure-Object -Minimum).Minimum
    $right = ($boxes | ForEach-Object { $_.Right } | Measure-Object -Maximum).Maximum
    $bottom = ($boxes | ForEach-Object { $_.Bottom } | Measure-Object -Maximum).Maximum
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $left = [Math]::Max($left, $screen.Left); $top = [Math]::Max($top, $screen.Top)
    $right = [Math]::Min($right, $screen.Right); $bottom = [Math]::Min($bottom, $screen.Bottom)
    $image = New-Object Drawing.Bitmap ([int]($right - $left)), ([int]($bottom - $top))
    $g = [Drawing.Graphics]::FromImage($image)
    $g.CopyFromScreen([int]$left, [int]$top, 0, 0, $image.Size)
    $script:count++
    $image.Save((Join-Path $output ('{0:000}-{1}.png' -f $script:count, $name)), [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $image.Dispose()
}

# The program's own error popup can appear at any time (a virtual drive may not answer every
# question a real one does). Photograph it, close it and carry on.
$closing = $false
function Close-Problem {
    if ($script:closing) { return }
    $popup = [DemoWindows]::Of($app.Id) | Where-Object { [DemoWindows]::Title($_) -eq 'Disc Copy Helper - Problem' }
    if (-not $popup) { return }
    $script:closing = $true
    try {
        Wait-Seconds 1
        Shot 'problem-window'
        Click 'Close'
    }
    finally { $script:closing = $false }
}

# Close whatever is open on top of the main window.
function Close-Extras {
    for ($i = 0; $i -lt 6; $i++) {
        if (@([DemoWindows]::Of($app.Id)).Count -le 1) { return }
        Send-Keys '{ESC}' 0.7
        if (@([DemoWindows]::Of($app.Id)).Count -le 1) { return }
        Assert-Front
        if ([DemoWindows]::GetForegroundWindow() -ne $main) { Send-Keys '%{F4}' 0.7 }
    }
}

# One group of screenshots. If it fails, say so and carry on with the next.
function Section($title, [scriptblock]$steps) {
    Write-Host "  $title"
    try { Close-Extras; & $steps }
    catch { Write-Warning "$title was skipped: $($_.Exception.Message)"; $script:missed += $title }
}

function Set-Size($width, $height) {
    [DemoWindows]::ShowWindow($main, 9) | Out-Null     # not maximized
    $scale = [Drawing.Graphics]::FromHwnd([IntPtr]::Zero).DpiX / 96
    $area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $w = [int][Math]::Min($width * $scale, $area.Width); $h = [int][Math]::Min($height * $scale, $area.Height)
    [DemoWindows]::MoveWindow($main, $area.X + ($area.Width - $w) / 2, $area.Y + ($area.Height - $h) / 2, $w, $h, $true) | Out-Null
    Wait-Seconds 1
}

function Show-Disc($image) {
    foreach ($other in $iso, $iso2) { try { Dismount-DiskImage -ImagePath $other | Out-Null } catch { } }   # it may not be mounted
    Wait-Seconds 4
    Mount-DiskImage -ImagePath $image | Out-Null
    Wait-Seconds 6     # AutoPlay may pop up; the next step brings the program back to the front
    Assert-Front
}

function Copy-Disc($label, $name) {
    Send-Keys '^1' 1
    Wait-Control 'Copy this disc' | Out-Null
    Shot "$label-disc-ready"
    Send-Keys '^d' 2
    Wait-Control 'Copy' | Out-Null
    Wait-Seconds 4
    Shot "$label-naming-empty"
    Send-Keys $name 1
    Shot "$label-naming-typed"
    if (Find-Control 'Show other pictures') { Click 'Show other pictures' -wait 4; Shot "$label-naming-more" }
    Click 'Copy' -wait 0
    foreach ($i in 1..6) { Shot "$label-copying"; Wait-Seconds 0.3 }
    Wait-Control 'Review these pictures...' 90 | Out-Null
    Wait-Seconds 2
    Shot "$label-finished"
}

New-Item -ItemType Directory -Force $output | Out-Null
$missed = @()
Mount-DiskImage -ImagePath $iso | Out-Null
Wait-Seconds 6
Write-Host 'Taking screenshots. Please leave the mouse and keyboard alone.'
$app = Start-Process -FilePath $Exe -PassThru
for ($i = 0; $i -lt 60 -and $app.MainWindowHandle -eq [IntPtr]::Zero; $i++) { Wait-Seconds 0.5; $app.Refresh() }
$main = $app.MainWindowHandle
Wait-Seconds 3
Set-Size 980 700

Section 'First disc' { Copy-Disc 'first' 'Picnic' }

Section 'Reviewing' {
    Click 'Review these pictures...' -wait 6
    Shot 'review-start'
    foreach ($i in 2..5) { Send-Keys '{RIGHT}' 2; Shot "review-picture-$i" }
    Send-Keys 'd' 2; Send-Keys 'd' 2; Shot 'review-two-marked'
    Send-Keys '{LEFT}' 2; Shot 'review-marked-picture'
    Click 'Finish*' -wait 2
    Shot 'review-confirm'
    Send-Keys 'n' 2          # "No": keep everything
}

Section 'Second disc and duplicates' {
    Show-Disc $iso2
    Copy-Disc 'second' 'Birthday'
    Click 'See duplicates*' -wait 6
    Shot 'duplicates'
    foreach ($i in 2..4) { Send-Keys '{DOWN}' 2; Shot "duplicates-$i" }
}

Section 'A disc copied before' {
    Show-Disc $iso
    Send-Keys '^1' 4
    Shot 'copied-before'
}

foreach ($size in @(@('normal', 980, 700), @('small', 800, 600), @('large', 1280, 860), @('max', 0, 0))) {
    Section "Tabs, $($size[0]) window" {
        if ($size[1]) { Set-Size $size[1] $size[2] } else { [DemoWindows]::ShowWindow($main, 3) | Out-Null; Wait-Seconds 1 }
        $n = 1
        foreach ($tab in 'copy', 'my-pictures', 'where-to-save', 'deleted') { Send-Keys "^$n" 5; Shot "tab-$tab-$($size[0])"; $n++ }
    }
}
Set-Size 980 700

Section 'Each folder' {
    Send-Keys '^2' 3
    $n = 0
    foreach ($album in '*Lake trip', '*Christmas morning', '*Garden', '*Seaside', '*Spring walk', '*Picnic') {
        Click $album -wait 4; $n++; Shot "folder-$n"
    }
    Click 'IMG_*.jpg' ; Shot 'picture-selected'
    Click 'IMG_*.jpg' -Right; Shot 'picture-menu'
    Send-Keys '{ESC}'
    Click '*Lake trip' -Right; Shot 'folder-menu'
}

Section 'Deleted pictures' {
    Send-Keys '^4' 4
    Click 'IMG_*.jpg'; Shot 'deleted-selected'
    Click 'IMG_*.jpg' -Right; Shot 'deleted-menu'
}

Section 'Menus' {
    Send-Keys '^1' 2
    foreach ($menu in @(@('f', 'file'), @('e', 'edit'), @('v', 'view'), @('h', 'help'))) {
        Send-Keys "%$($menu[0])" 1; Shot "menu-$($menu[1])"; Send-Keys '{ESC}{ESC}' 1
    }
}

Section 'Tutorial' {
    Send-Keys '{F1}' 3
    foreach ($page in 1..6) { Shot "tutorial-$page"; if ($page -lt 6) { Click 'Next >' -wait 2 } }
}

Section 'Error codes' { Send-Keys '%h' 1; Send-Keys 'e' 2; Shot 'error-codes' }
Section 'About' { Send-Keys '%h' 1; Send-Keys 'a' 2; Shot 'about' }

Section 'Report a problem' {
    # Only photographed. It is closed without sending.
    Send-Keys '%h' 1; Send-Keys 'r' 2
    Shot 'report-empty'
    Send-Keys '%{DOWN}' 1; Shot 'report-kinds'; Send-Keys '{ESC}' 1
    Send-Keys '{TAB}The second disc took a while. Is that normal?' 1
    Shot 'report-typed'
}

Close-Extras
Write-Host ''
Write-Host "$count screenshots are in: $output"
if ($missed) { Write-Warning ('Skipped: ' + ($missed -join ', ')) }
}
finally {
    if ($app -and -not $app.HasExited) { Stop-Process -Id $app.Id -Force; Wait-Seconds 2 }
    Restore-Everything
}
