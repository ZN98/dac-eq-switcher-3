# Checks the real window and what the program uses in the background, with a simulated DAC.
#   test/window.ps1 <Tests.exe> <folder for screenshots>
param([string]$Program, [string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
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

function Check([bool]$Ok, [string]$What) { if (-not $Ok) { Write-Host "FAIL  $What"; $script:failed = $true } }

Start-Sleep 15
Check (-not $app.HasExited) 'it is running'
$tray = Measure-App 'In the tray, window never opened' 20
[void]$show.Set()
Start-Sleep 12
Shot 'window'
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
