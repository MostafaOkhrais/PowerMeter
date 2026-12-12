Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\PowerMeterWidget', [ref]$created)
if (-not $created) { exit }

$root = Split-Path $PSScriptRoot -Parent
$dataDir = if ($env:METER_DATA) { $env:METER_DATA } else { Join-Path $root 'data' }
$saved = Join-Path $dataDir 'widget.json'
$port = 8765
try { $port = [int]((Get-Content (Join-Path $root 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json).port) } catch {}
$base = "http://127.0.0.1:$port"

$light = 1
try { $light = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize').AppsUseLightTheme } catch {}
$bg, $fg, $mut = if ($light -eq 0) { '#24292C', '#E6E9E7', '#A3ADB0' } else { '#FBFCFB', '#182126', '#55626A' }

[xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Power Meter" Width="230" SizeToContent="Height" WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        ShowInTaskbar="False" ResizeMode="NoResize" FontFamily="Segoe UI">
  <Border Background="$bg" CornerRadius="10" Padding="16,12" BorderBrush="#66808B8B" BorderThickness="1">
    <StackPanel FlowDirection="RightToLeft">
      <TextBlock x:Name="State" Foreground="$mut" FontSize="12" Text="..."/>
      <StackPanel Orientation="Horizontal" FlowDirection="LeftToRight" HorizontalAlignment="Center" Margin="0,6">
        <TextBlock x:Name="Watts" Foreground="$fg" FontSize="42" FontWeight="Bold" Text="--.-"/>
        <TextBlock Foreground="$mut" FontSize="16" Text=" W" VerticalAlignment="Bottom" Margin="0,0,0,9"/>
      </StackPanel>
      <TextBlock x:Name="Today" Foreground="$fg" FontSize="14"/>
      <TextBlock x:Name="Month" Foreground="$mut" FontSize="13"/>
      <TextBlock Foreground="$mut" FontSize="11" Margin="0,6,0,0" Text="قيم تقريبية"/>
    </StackPanel>
  </Border>
</Window>
"@
$win = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
$ui = @{}; foreach ($n in 'State','Watts','Today','Month') { $ui[$n] = $win.FindName($n) }

$area = [System.Windows.SystemParameters]::WorkArea
$win.Left = $area.Left + 24; $win.Top = $area.Top + 24
try {
  $p = Get-Content $saved -Raw | ConvertFrom-Json
  $vw = [System.Windows.SystemParameters]::VirtualScreenWidth; $vh = [System.Windows.SystemParameters]::VirtualScreenHeight
  $vl = [System.Windows.SystemParameters]::VirtualScreenLeft; $vt = [System.Windows.SystemParameters]::VirtualScreenTop
  if ($p.left -ge $vl -and $p.left -lt ($vl + $vw - 50) -and $p.top -ge $vt -and $p.top -lt ($vt + $vh - 50)) { $win.Left = $p.left; $win.Top = $p.top }
  $win.Topmost = [bool]$p.topmost
} catch {}

function Save-Widget([bool]$enabled) {
  try { @{enabled = $enabled; left = $win.Left; top = $win.Top; topmost = $win.Topmost} | ConvertTo-Json | Set-Content $saved } catch {}
}

function Update-Widget {
  try {
    $s = Invoke-RestMethod "$base/api/state" -TimeoutSec 1
    $price = [double]$s.cfg.price; $cur = $s.cfg.currency
    $ui.Watts.Text = '{0:N1}' -f $s.now.total_w
    $ui.State.Text = if ($s.now.mode -eq 'battery') { 'على البطارية — ما بينحسب' } else { 'السحب من الكهرباء الآن' }
    $ui.Today.Text = 'اليوم: {0:N2} {1}' -f ($s.today.wh / 1000 * $price), $cur
    $ui.Month.Text = 'الشهر: {0:N2} {1}' -f ($s.month.wh / 1000 * $price), $cur
  } catch {
    $ui.Watts.Text = '--.-'; $ui.State.Text = 'العداد مش شغّال'
  }
}

$menu = New-Object System.Windows.Controls.ContextMenu
$open = New-Object System.Windows.Controls.MenuItem; $open.Header = 'فتح اللوحة'
$open.add_Click({ Start-Process $base })
$top = New-Object System.Windows.Controls.MenuItem; $top.Header = 'دايماً فوق النوافذ'; $top.IsCheckable = $true; $top.IsChecked = $win.Topmost
$top.add_Click({ $win.Topmost = $top.IsChecked; Save-Widget $true })
$close = New-Object System.Windows.Controls.MenuItem; $close.Header = 'إخفاء الويدجت'
$close.add_Click({ Save-Widget $false; $win.Close() })
foreach ($i in $open, $top, $close) { [void]$menu.Items.Add($i) }
$win.ContextMenu = $menu

$win.add_MouseLeftButtonDown({
  if ($_.ClickCount -ge 2) { Start-Process $base } else { $win.DragMove(); Save-Widget $true }
})
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromSeconds(2)
$timer.add_Tick({
  Update-Widget
  if (Test-Path (Join-Path $dataDir 'stopped.flag')) { $win.Close() }
})
Save-Widget $true
Update-Widget
$timer.Start()
[void]$win.ShowDialog()
$timer.Stop()
$mutex.ReleaseMutex()
