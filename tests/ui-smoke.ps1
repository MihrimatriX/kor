<#
  Kor'u --demo ile gerçekten açar, tüm sayfaları gezer, ekran görüntüsü alır, telefon panelini dener
  ve "--exit" ile düzgün kapandığını doğrular. Günlüğe hata düştüyse başarısız olur.
  Yerelde de çalışır, ama mevcut %AppData%\Kor ayarlarına dokunmamak için ayar varsa durur.
    ./tests/ui-smoke.ps1 -Exe bin/Release/net10.0-windows/win-x64/Kor.exe
#>
param([Parameter(Mandatory)][string]$Exe, [string]$Out = 'screenshots')

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$data = Join-Path $env:APPDATA 'Kor'
if (Test-Path (Join-Path $data 'settings.json')) { throw "$data içinde ayarların var; üzerlerine yazmamak için duruyorum." }
New-Item -ItemType Directory -Force $data | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SmokeNative {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
}
'@

$auto = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]

function Find-MainWindow([int]$ProcessId) {
    $cond = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($auto::ProcessIdProperty, $ProcessId),
        [System.Windows.Automation.PropertyCondition]::new($auto::NameProperty, 'Kor'))
    foreach ($i in 1..40) {
        $w = $auto::RootElement.FindFirst($tree::Children, $cond)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 500
    }
    throw 'Ana pencere açılmadı'
}

function Select-Radio($Window, [string]$Name) {
    $cond = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($auto::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new($auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))
    $e = $Window.FindFirst($tree::Descendants, $cond)
    if (-not $e) { throw "'$Name' düğmesi bulunamadı" }
    $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 1200
}

function Save-Window($Window, [string]$Name) {
    $h = [IntPtr]$Window.Current.NativeWindowHandle
    $r = New-Object SmokeNative+RECT
    [void][SmokeNative]::GetWindowRect($h, [ref]$r)
    $bmp = [System.Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    [void][SmokeNative]::PrintWindow($h, $dc, 2) # PW_RENDERFULLCONTENT
    $g.ReleaseHdc($dc)
    $bmp.Save((Join-Path $Out "$Name.png"))
    # Tek renk görüntü = sayfa çizilmemiş
    $colors = foreach ($x in 0..19) { foreach ($y in 0..19) { $bmp.GetPixel([int]($x * ($bmp.Width - 1) / 19), [int]($y * ($bmp.Height - 1) / 19)).ToArgb() } }
    $g.Dispose(); $bmp.Dispose()
    if (($colors | Select-Object -Unique).Count -lt 3) { throw "$Name boş çizildi" }
    "✓ $Name"
}

foreach ($theme in 'Dark', 'Light') {
    @{ Theme = $theme; RemoteEnabled = $true; RemoteToken = 'smoketest'; CheckUpdates = $false
       Widgets = @(@{ Name = 'Halka'; Mode = 'Rings' }, @{ Name = 'Serit'; Mode = 'Strip'; Placement = 'Topmost' }) } |
        ConvertTo-Json -Depth 5 | Set-Content (Join-Path $data 'settings.json')

    $app = Start-Process $Exe '--demo' -PassThru
    try {
        Start-Sleep 6
        Start-Process $Exe '--demo' -Wait # ikinci açılış: çalışan örneğin ana penceresini göstermeli
        $w = Find-MainWindow $app.Id
        $suffix = $theme.ToLower()

        Start-Sleep 3
        Save-Window $w "genel-bakis-$suffix"
        Select-Radio $w 'Sensörler';    Save-Window $w "sensorler-$suffix"
        Select-Radio $w 'Diskler';      Save-Window $w "diskler-$suffix"
        Select-Radio $w 'Fan kontrolü'; Save-Window $w "fanlar-$suffix"
        Select-Radio $w 'Ayarlar';      Save-Window $w "ayarlar-$suffix"

        $s = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = [System.Drawing.Bitmap]::new($s.Width, $s.Height)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($s.Location, [System.Drawing.Point]::Empty, $s.Size)
        $bmp.Save((Join-Path $Out "masaustu-$suffix.png")); $g.Dispose(); $bmp.Dispose()

        $d = Invoke-RestMethod 'http://127.0.0.1:8765/api/data?t=smoketest' -TimeoutSec 10
        if ($d.heroes.Count -lt 2 -or $d.rows.Count -lt 1) { throw 'Telefon paneli verisi eksik' }
        "✓ telefon paneli ($($d.heroes.Count) halka, $($d.rows.Count) satır)"

        Start-Process $Exe '--exit' -Wait
        if (-not $app.WaitForExit(5000)) { throw '--exit ile kapanmadı' }
        "✓ düzgün kapandı ($theme)"
    }
    finally {
        if (-not $app.HasExited) { $app.Kill() }
    }
}

$log = Join-Path $data 'kor.log'
if (Test-Path $log) {
    $text = Get-Content $log -Raw
    Copy-Item $log $Out
    throw "Günlükte hata var:`n$text"
}
'Arayüz duman testi geçti.'
