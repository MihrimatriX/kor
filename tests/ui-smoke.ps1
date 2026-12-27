<#
  Kor'u --demo ile gerçekten açar, tüm sayfaları gezer, ekran görüntüsü alır, telefon panelini dener
  ve "--exit" ile düzgün kapandığını doğrular. Günlüğe hata düştüyse başarısız olur.
  Yerelde de çalışır, ama mevcut %AppData%\Kor ayarlarına dokunmamak için ayar varsa durur.
    ./tests/ui-smoke.ps1 -Exe bin/Release/net10.0-windows/win-x64/Kor.exe
#>
param([Parameter(Mandatory)][string]$Exe, [string]$Out = 'screenshots', [ValidateSet('Dark', 'Light')][string[]]$Themes = @('Dark', 'Light'))

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$data = Join-Path $env:APPDATA 'Kor'
if (Test-Path (Join-Path $data 'settings.json')) { throw "$data içinde ayarların var; üzerlerine yazmamak için duruyorum." }
New-Item -ItemType Directory -Force $data | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common, System.Windows.Forms
Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class SmokeNative {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  public static List<IntPtr> Find(string title) {
    var list = new List<IntPtr>();
    EnumWindows((h, p) => { var s = new StringBuilder(256); GetWindowText(h, s, 256); if (IsWindowVisible(h) && s.ToString() == title) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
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

function Select-Sensor($Window, [string]$Name) {
    # Şablon içindeki yazılar denetim görünümünde yer almaz: ham ağaçta ara, gerçek fareyle tıkla
    $cache = [System.Windows.Automation.CacheRequest]::new()
    $cache.TreeFilter = [System.Windows.Automation.Automation]::RawViewCondition
    $scope = $cache.Activate()
    try { $e = $Window.FindFirst($tree::Descendants, [System.Windows.Automation.PropertyCondition]::new($auto::NameProperty, $Name)) }
    finally { $scope.Dispose() }
    if (-not $e) { throw "'$Name' sensörü bulunamadı" }
    $b = $e.Current.BoundingRectangle
    [void][SmokeNative]::SetCursorPos([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2))
    [SmokeNative]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [SmokeNative]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 1200
}

# Görünen sayfayı ekran ekran kaydırıp her adımın görüntüsünü alır
function Save-Scrolled($Window, [string]$Name) {
    $cond = [System.Windows.Automation.PropertyCondition]::new($auto::IsScrollPatternAvailableProperty, $true)
    $pane = $Window.FindAll($tree::Descendants, $cond) | Where-Object {
        -not $_.Current.IsOffscreen -and $_.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).Current.VerticallyScrollable
    } | Select-Object -First 1
    if (-not $pane) { Save-Window $Window "$Name-1"; return }
    $scroll = $pane.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    foreach ($i in 1..12) {
        Save-Window $Window "$Name-$i"
        if ($scroll.Current.VerticalScrollPercent -ge 99.9) { return }
        $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::LargeIncrement)
        Start-Sleep -Milliseconds 500
    }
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

foreach ($theme in $Themes) {
    @{ Theme = $theme; RemoteEnabled = $true; RemoteToken = 'smoketest'; CheckUpdates = $false
       # Fan sayfasında eğri düzenleyici de görünsün (demo oyunu açıkken Oyun profili geçerli)
       FanProfiles = @(@{ Name = 'Oyun'; Curves = @{ '/lpc/nct6793d/0/control/0' = @{ Mode = 'Curve'; SourceId = '/intelcpu/0/temperature/4' } } })
       Widgets = @(@{ Name = 'Halka'; Mode = 'Rings'; Left = 20; Top = 20 },
                     @{ Name = 'Liste'; Mode = 'List'; Left = 340; Top = 20 },
                     @{ Name = 'Serit'; Mode = 'Strip'; Left = 20; Top = 560 }) } |
        ConvertTo-Json -Depth 8 | Set-Content (Join-Path $data 'settings.json')

    $app = Start-Process $Exe '--demo' -PassThru
    try {
        Start-Sleep 6
        Start-Process $Exe '--demo' -Wait # ikinci açılış: çalışan örneğin ana penceresini göstermeli
        $w = Find-MainWindow $app.Id
        $suffix = $theme.ToLower()

        Start-Sleep 3
        Save-Window $w "genel-bakis-$suffix"
        Select-Radio $w 'Sensörler';    Save-Window $w "sensorler-$suffix"
        Select-Sensor $w 'CPU Package'; Save-Window $w "sensor-detay-$suffix"
        Select-Radio $w 'Diskler';      Save-Window $w "diskler-$suffix"
        Select-Radio $w 'Fan kontrolü'; Save-Scrolled $w "fanlar-$suffix"
        Select-Radio $w 'Ayarlar';      Save-Scrolled $w "ayarlar-$suffix"

        # Masaüstü modunda widget'ın sahibi Progman'dır; UI Automation üst düzeyde listelemez, Win32 ile bul
        $widgets = [SmokeNative]::Find('Kor Widget') | ForEach-Object { $auto::FromHandle($_) }
        if ($widgets.Count -ne 3) { throw "3 widget bekleniyordu, $($widgets.Count) bulundu" }
        foreach ($x in $widgets) {
            $b = $x.Current.BoundingRectangle
            $kind = if ($b.Width -gt 2.5 * $b.Height) { 'serit' } elseif ($b.X -lt 200) { 'halka' } else { 'liste' }
            Save-Window $x "widget-$kind-$suffix"
        }

        # Ana pencereyi kapat: Kor çalışmaya devam etmeli, masaüstünde widget'lar kalmalı
        $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        Start-Sleep 1
        if ($app.HasExited) { throw 'Ana pencere kapanınca Kor da kapandı' }

        $s = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = [System.Drawing.Bitmap]::new($s.Width, $s.Height)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($s.Location, [System.Drawing.Point]::Empty, $s.Size)
        $bmp.Save((Join-Path $Out "masaustu-$suffix.png")); $g.Dispose(); $bmp.Dispose()

        $d = Invoke-RestMethod 'http://127.0.0.1:8765/api/data?t=smoketest' -TimeoutSec 10
        if ($d.heroes.Count -lt 2 -or $d.rows.Count -lt 1) { throw 'Telefon paneli verisi eksik' }
        "✓ telefon paneli ($($d.heroes.Count) halka, $($d.rows.Count) satır)"

        $edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
        if (Test-Path $edge) {
            $png = Join-Path $Out "telefon-$suffix.png"
            $dark = if ($theme -eq 'Dark') { '--blink-settings=preferredColorScheme=0' } else { '--blink-settings=preferredColorScheme=1' }
            Start-Process $edge "--headless=new --disable-gpu --no-first-run --user-data-dir=`"$env:TEMP\kor-edge`" $dark --force-device-scale-factor=2 --window-size=500,1000 --virtual-time-budget=6000 --screenshot=`"$png`" http://127.0.0.1:8765/?t=smoketest" -Wait
            if (-not (Test-Path $png)) { throw 'Telefon paneli görüntüsü alınamadı' }
        }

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
