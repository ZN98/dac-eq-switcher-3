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

function Check([bool]$Ok, [string]$What) { if (-not $Ok) { Write-Host "FAIL  $What"; $script:failed = $true } }

Start-Sleep 15
Check (-not $app.HasExited) 'it is running'
$tray = Measure-App 'In the tray, window never opened' 20
[void]$show.Set()
Start-Sleep 12
Shot 'window'
$places = @(
    @(162, 86, '#2c4a73', 'the page that is open'), @(174, 86, '#0c0d0f', 'the side'), @(1030, 580, '#2c4a73', 'the input in use'),
    @(1268, 700, '#17191c', 'the card up to the right edge'), @(1286, 400, '#101113', 'the space beside it'),
    @(700, 740, '#17191c', 'the card down to the lower edge'), @(700, 760, '#101113', 'the space below it'))
foreach ($place in $places) {
    $color = Color-At $place[0] $place[1]
    Check ($color -eq $place[2]) "the window shows $($place[3]): $color"
}
$open = Measure-App 'Window open' 10
Check ($open.WebProcesses -gt 0) 'the window shows its page'
$app.Refresh()
[void]$app.CloseMainWindow()
Start-Sleep 8
$closed = Measure-App 'Window closed again' 30
Check ($closed.WebProcesses -eq 0) 'nothing of the page is left after closing the window'
Check ($closed.CpuPercent -lt 0.1) 'next to nothing is used in the background'
[void]$show.Set()
Start-Sleep 6
$app.Refresh()
Check ((Web).Count -gt 0) 'the window opens again'
[void]$app.CloseMainWindow()
Start-Sleep 3
Stop-Process $app
if (Test-Path "$folder\data\log.txt") { Get-Content "$folder\data\log.txt" }
if ($failed) { exit 1 }
