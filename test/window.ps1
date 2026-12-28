# Checks the real window and what the program uses in the background, with a simulated DAC.
#   test/window.ps1 <Tests.exe> <folder for screenshots>
param([string]$Program, [string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct Box { public int Left, Top, Right, Bottom; }
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Box box);
[DllImport("user32.dll")] public static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Box box, int points);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
'@
[void][Native.Window]::SetProcessDPIAware()
New-Item -ItemType Directory -Force $Shots | Out-Null
$folder = Join-Path $env:TEMP ([guid]::NewGuid())
$show = New-Object System.Threading.EventWaitHandle($false, 'AutoReset', 'Local\DacEqSwitcherTest.Show')
$app = Start-Process $Program -ArgumentList '--window', $folder -PassThru
$failed = $false

function Web { @(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*DAC EQ Switcher 3*' }) }

function Measure-App([string]$When, [int]$Seconds) {
    $app.Refresh()
    $before = $app.TotalProcessorTime.TotalMilliseconds
    Start-Sleep $Seconds
    $app.Refresh()
    $cpu = ($app.TotalProcessorTime.TotalMilliseconds - $before) / ($Seconds * 10)
    $result = [pscustomobject]@{ When = $When; CpuPercent = [math]::Round($cpu, 3); PrivateMB = [math]::Round($app.PrivateMemorySize64 / 1MB, 1); WorkingSetMB = [math]::Round($app.WorkingSet64 / 1MB, 1); Threads = $app.Threads.Count; Handles = $app.HandleCount; WebProcesses = (Web).Count }
    Write-Host ($result | Format-Table | Out-String)
    $result
}

function Shot([string]$Name) {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
    $g = [System.Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save((Join-Path $Shots "$Name.png"))
}

# The colour at a place on the page, which is 1300 x 770 at any scale
function Color-At([int]$X, [int]$Y) {
    $app.Refresh()
    $box = New-Object Native.Window+Box
    [void][Native.Window]::GetClientRect($app.MainWindowHandle, [ref]$box)
    [void][Native.Window]::MapWindowPoints($app.MainWindowHandle, [IntPtr]::Zero, [ref]$box, 2)
    $scale = ($box.Right - $box.Left) / 1300
    $picture = New-Object System.Drawing.Bitmap (Join-Path $Shots 'window.png')
    $c = $picture.GetPixel([int]($box.Left + $X * $scale), [int]($box.Top + $Y * $scale))
    $picture.Dispose()
    '#{0:x2}{1:x2}{2:x2}' -f $c.R, $c.G, $c.B
}

# Puts a picture in the log, small, so that it can be seen without downloading anything
function Print-Picture([string]$Name) {
    $picture = New-Object System.Drawing.Bitmap (Join-Path $Shots "$Name.png")
    $small = New-Object System.Drawing.Bitmap $picture, 900, ([int](900 * $picture.Height / $picture.Width))
    $data = New-Object System.IO.MemoryStream
    $small.Save($data, [System.Drawing.Imaging.ImageFormat]::Jpeg)
    $picture.Dispose()
    $text = [Convert]::ToBase64String($data.ToArray())
    Write-Host "PICTURE $Name"
    for ($i = 0; $i -lt $text.Length; $i += 1000) { Write-Host ('| ' + $text.Substring($i, [math]::Min(1000, $text.Length - $i))) }
}

# A slow PC can take a minute to show the page, or to take it down
function Wait-For([scriptblock]$What, [int]$Seconds = 90) {
    $end = (Get-Date).AddSeconds($Seconds)
    while (-not (& $What) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 }
}

function Has-Window { $app.Refresh(); $app.MainWindowHandle -ne 0 }

function Check([bool]$Ok, [string]$What) { if (-not $Ok) { Write-Host "FAIL  $What"; $script:failed = $true } }

Start-Sleep 15
Check (-not $app.HasExited) 'it is running'
$tray = Measure-App 'In the tray, window never opened' 20
[void]$show.Set()
Wait-For { Has-Window }
Wait-For { Shot 'window'; (Color-At 508 118) -eq '#3a1b13' }
Start-Sleep 1
Shot 'window'
$places = @(
    @(508, 118, '#3a1b13', 'that the DAC is on'), @(10, 300, '#110e0e', 'the side'), @(200, 30, '#110e0e', 'the controls'),
    @(226, 250, '#3a1b13', 'the input in use'), @(100, 600, '#0d0b0b', 'the page'), @(1290, 764, '#0d0b0b', 'its lower right corner'))
$wrong = $false
foreach ($place in $places) {
    $color = Color-At $place[0] $place[1]
    if ($color -ne $place[2]) { $wrong = $true }
    Check ($color -eq $place[2]) "the window shows $($place[3]): $color"
}
if ($wrong) { Print-Picture 'window' }
$open = Measure-App 'Window open' 10
Check ($open.WebProcesses -gt 0) 'the window shows its page'
$app.Refresh()
[void][Native.Window]::SetWindowPos($app.MainWindowHandle, [IntPtr]::Zero, 0, 3, 0, 0, 5)   # moved, same size
[void]$app.CloseMainWindow()
Wait-For { (Web).Count -eq 0 }
Start-Sleep 8   # it frees memory a few seconds after closing, which isn't what is measured here
$closed = Measure-App 'Window closed again' 30
Check ($closed.WebProcesses -eq 0) 'nothing of the page is left after closing the window'
Check ($closed.CpuPercent -lt 0.1) 'next to nothing is used in the background'
[void]$show.Set()
Wait-For { (Web).Count -gt 0 }
Start-Sleep 6
$app.Refresh()
Check ((Web).Count -gt 0) 'the window opens again'
$box = New-Object Native.Window+Box
[void][Native.Window]::GetWindowRect($app.MainWindowHandle, [ref]$box)
Check ($box.Top -eq 3) "where it was: $($box.Top)"
[void][Native.Window]::ShowWindow($app.MainWindowHandle, 6)
Start-Sleep 2
$app.Refresh()
Check ($app.MainWindowHandle -eq 0) 'minimising it leaves only the icon in the notification area'
[void]$show.Set()
Start-Sleep 3
$app.Refresh()
Check ($app.MainWindowHandle -ne 0) 'from where it comes back'
Shot 'restored'
[void]$app.CloseMainWindow()
Wait-For { (Web).Count -eq 0 }
[void]$show.Set()
Wait-For { Has-Window } 20
[void]$app.CloseMainWindow()   # while it is still starting
Start-Sleep 5
Wait-For { (Web).Count -eq 0 }
Check ((Web).Count -eq 0) 'nothing is left either after closing it while it opens'
Check (-not (Has-Window)) 'and there is no message'
Stop-Process $app
if (Test-Path "$folder\data\log.txt") {
    $log = Get-Content "$folder\data\log.txt"
    $log
    Check (-not ($log -match 'Window:')) 'nothing went wrong with the window'
}
if ($failed) { exit 1 }
