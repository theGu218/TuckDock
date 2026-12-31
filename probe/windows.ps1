# Exercise only our two temporary windows. Never capture the desktop.
param([Parameter(Mandatory=$true)][string]$Exe,[string]$ListShot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$dir=Join-Path ([IO.Path]::GetTempPath()) ('TuckDockWindows-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($dir)
$helper=Join-Path $dir 'TuckDockWindowDemo.exe'
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$static=[Reflection.BindingFlags]'NonPublic,Static'
$app=[Windows.Application]::new()
$app.ShutdownMode='OnExplicitShutdown'
function Wait-Frames([int]$ms) {
    $until=[datetime]::UtcNow.AddMilliseconds($ms)
    do {
        [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([action]{},[Windows.Threading.DispatcherPriority]::Background)
        Start-Sleep -Milliseconds 10
    } while([datetime]::UtcNow -lt $until)
}
function Confirm-Behavior($ok,$label) {
    if(!$ok) { throw "FAILED $label" }
    "PASS $label"
}
try {
    Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -OutputAssembly $helper -OutputType WindowsApplication -TypeDefinition @'
using System;
using System.Drawing;
using System.Windows.Forms;
public class Demo {
    [STAThread] public static void Main() {
        var a = new Form { Text="TuckDock Demo", BackColor=Color.SteelBlue, Width=320, Height=200 };
        var b = new Form { Text="TuckDock Demo", BackColor=Color.Orange, Width=320, Height=200 };
        var timer = new Timer { Interval=25000 };
        timer.Tick += (s,e) => Application.Exit();
        timer.Start();
        a.Show();
        a.Hide();
        a.Show();
        b.Show();
        Application.Run();
    }
}
'@
    $dock=[TuckDock.Views.DockWindow]::new($dir)
    $dock.Settings=[TuckDock.Services.AppSettings]::new($dir)
    $dock.Settings.Status=$false
    $dock.Settings.Running=$false
    $dock.Opacity=0
    $item=[TuckDock.Models.DockItem]::new()
    $item.Path=$helper
    $item.Name='Demo'
    $type=$dock.GetType()
    $type.GetField('_items',$flags).GetValue($dock).Add($item)
    $tracker=[Activator]::CreateInstance($asm.GetType('TuckDock.Services.ForegroundTracker'),$true)
    $type.GetField('_foreground',$flags).SetValue($dock,$tracker)
    $dock.Show()
    $tile=$type.GetField('_panel',$flags).GetValue($dock).Children | Where-Object Tag -eq $item
    $process=Start-Process -FilePath $helper -WindowStyle Hidden -PassThru
    $read=$asm.GetType('TuckDock.Services.AppWindow').GetMethod('Read',$static)
    function Get-Samples {
        $read.Invoke($null,@()) | Where-Object { $_.GetType().GetField('Path',$flags).GetValue($_) -eq $helper }
    }
    Wait-Frames 950
    Confirm-Behavior (@(Get-Samples).Count -eq 2) 'Only two sample windows with matching titles'
    $enter=[Windows.Input.MouseEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0)
    $enter.RoutedEvent=[Windows.Input.Mouse]::MouseEnterEvent
    $leave=[Windows.Input.MouseEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0)
    $leave.RoutedEvent=[Windows.Input.Mouse]::MouseLeaveEvent
    $tile.RaiseEvent($enter)
    Wait-Frames 120
    $tile.RaiseEvent($leave)
    Wait-Frames 420
    $preview=$type.GetField('_previewPanel',$flags)
    Confirm-Behavior ($null -ne $preview -and !$preview.GetValue($dock)) 'Passing over tile does not open a preview'
    $tile.RaiseEvent($enter)
    Wait-Frames 560
    $view=$preview.GetValue($dock)
    Confirm-Behavior ($view -and $view.IsVisible) 'Hover opens a multiwindow panel'
    $thumbs=$view.GetType().GetProperty('ThumbnailCount',$flags)
    Confirm-Behavior ($thumbs.GetValue($view) -eq 2) 'DWM accepts both sample thumbnails'
    $panelType=$view.GetType()
    $original=$panelType.GetField('_windows',$flags).GetValue($view)
    $handle=$original[0].GetType().GetField('Handle',$flags)
    $foreground=$original[0].GetType().GetProperty('Foreground',$static)
    $target=$handle.GetValue($original[1])
    $card=$panelType.GetField('_cards',$flags).GetValue($view).Children[1]
    $up=[Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
    $up.RoutedEvent=[Windows.Input.Mouse]::MouseUpEvent
    $card.RaiseEvent($up)
    Wait-Frames 160
    Confirm-Behavior ($foreground.GetValue($null) -eq $target) 'Clicking second card selects the exact matching title'
    Confirm-Behavior ($thumbs.GetValue($view) -eq 0 -and !$preview.GetValue($dock)) 'Closing unregisters all thumbnails'
    $sampleType=$original[0].GetType()
    $isMinimized=$sampleType.GetMethod('IsIconic',$static)
    $type.GetMethod('ShowWindows',$flags).Invoke($dock,@($tile.PSObject.BaseObject,$original,$false))
    Wait-Frames 200
    $view=$preview.GetValue($dock)
    Confirm-Behavior ($view.IsVisible -and $foreground.GetValue($null) -eq $target) 'Click-opened preview keeps foreground intact'
    $outside=$panelType.GetField('_outside',$flags).GetValue($view)
    $check=$outside.GetType().GetMethod('CheckTarget',$flags)
    foreach($button in 1,2){ $check.Invoke($outside,@($target,[int]$button)) }
    Wait-Frames 280
    Confirm-Behavior (!$view.IsVisible -and !$preview.GetValue($dock)) 'Outside click dismisses a click-opened preview'
    $history=$tracker.GetType().GetField('History',$flags).GetValue($tracker)
    $recent=$history.GetType().GetField('_recent',$flags).GetValue($history)
    Confirm-Behavior ($recent.Contains($target)) 'Foreground tracker observes the selected sample'
    $wheel=[Windows.Input.MouseWheelEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,-120)
    $wheel.RoutedEvent=[Windows.Input.Mouse]::MouseWheelEvent
    $tile.RaiseEvent($wheel)
    Wait-Frames 180
    Confirm-Behavior ($wheel.Handled -and $foreground.GetValue($null) -eq $handle.GetValue($original[0])) 'One wheel step activates the other sample'
    $other=[Windows.Window]::new()
    $other.Opacity=0
    $other.ShowInTaskbar=$false
    $other.Show()
    $null=$other.Activate()
    Wait-Frames 160
    Confirm-Behavior ($foreground.GetValue($null) -eq [Windows.Interop.WindowInteropHelper]::new($other).Handle) 'Separate foreground for recent-window check'
    $lastHandle=$handle.GetValue($original[0])
    $null=$sampleType.GetMethod('ShowWindowAsync',$static).Invoke($null,@($lastHandle,[int]6))
    Wait-Frames 180
    Confirm-Behavior ($isMinimized.Invoke($null,@($lastHandle))) 'Most recent sample is minimized'
    $type.GetMethod('OpenApp',$flags).Invoke($dock,@($item.PSObject.BaseObject,$tile.PSObject.BaseObject,$false))
    Wait-Frames 180
    Confirm-Behavior ($foreground.GetValue($null) -eq $lastHandle -and !$isMinimized.Invoke($null,@($lastHandle))) 'Single click restores the recently used window'
    $other.Close()
    $type.GetMethod('OpenApp',$flags).Invoke($dock,@($item.PSObject.BaseObject,$tile.PSObject.BaseObject,$false))
    Wait-Frames 200
    Confirm-Behavior ($isMinimized.Invoke($null,@($handle.GetValue($original[0]))) -and $isMinimized.Invoke($null,@($handle.GetValue($original[1])))) 'Click on foreground multiwindow app minimizes all its windows'
    $type.GetMethod('OpenApp',$flags).Invoke($dock,@($item.PSObject.BaseObject,$tile.PSObject.BaseObject,$false))
    Wait-Frames 260
    Confirm-Behavior ($foreground.GetValue($null) -eq $lastHandle -and !$isMinimized.Invoke($null,@($handle.GetValue($original[0]))) -and !$isMinimized.Invoke($null,@($handle.GetValue($original[1])))) 'Clicking minimized multiwindow app symmetrically restores both windows with recently used window active'
    $isZoomed=$asm.GetType('TuckDock.Services.NativeMethods').GetMethod('IsZoomed',$static)
    $null=$sampleType.GetMethod('ShowWindowAsync',$static).Invoke($null,@($handle.GetValue($original[1]),[int]3))
    $null=$sampleType.GetMethod('ShowWindowAsync',$static).Invoke($null,@($handle.GetValue($original[0]),[int]3))
    Wait-Frames 240
    Confirm-Behavior ($isZoomed.Invoke($null,@($handle.GetValue($original[0]))) -and $isZoomed.Invoke($null,@($handle.GetValue($original[1])))) 'Both sample windows are maximized before batch minimize'
    $type.GetMethod('OpenApp',$flags).Invoke($dock,@($item.PSObject.BaseObject,$tile.PSObject.BaseObject,$false))
    Wait-Frames 240
    Confirm-Behavior ($isMinimized.Invoke($null,@($handle.GetValue($original[0]))) -and $isMinimized.Invoke($null,@($handle.GetValue($original[1])))) 'Batch minimize minimizes both maximized windows'
    $type.GetMethod('OpenApp',$flags).Invoke($dock,@($item.PSObject.BaseObject,$tile.PSObject.BaseObject,$false))
    Wait-Frames 300
    Confirm-Behavior (!$isMinimized.Invoke($null,@($handle.GetValue($original[0]))) -and !$isMinimized.Invoke($null,@($handle.GetValue($original[1]))) -and $isZoomed.Invoke($null,@($handle.GetValue($original[0]))) -and $isZoomed.Invoke($null,@($handle.GetValue($original[1])))) 'Re-clicking restores BOTH windows while preserving maximized state'
    $dock.Settings.GetType().GetProperty('ListOnly',$flags).SetValue($dock.Settings,$true)
    $tile.RaiseEvent($enter)
    Wait-Frames 560
    $view=$preview.GetValue($dock)
    Confirm-Behavior ($view.IsVisible -and $thumbs.GetValue($view) -eq 0) 'List mode never registers thumbnails'
    if($ListShot) { $asm.GetType('TuckDock.AppHost').GetMethod('SaveWindowRender',$static).Invoke($null,@($view,$ListShot)) }
    $survivor=$handle.GetValue($panelType.GetField('_windows',$flags).GetValue($view)[1])
    $close=$view.GetType().GetField('_cards',$flags).GetValue($view).Children[0].Child.Children[1]
    $close.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Wait-Frames 600
    $remaining=@(Get-Samples)
    Confirm-Behavior ($remaining.Count -eq 1 -and $handle.GetValue($remaining[0]) -eq $survivor -and !$preview.GetValue($dock)) 'Close requests target just one window and stale panel disappears'
} finally {
    if($dock){$dock.Close()}
    $app.Shutdown()
    if($process -and !$process.HasExited){ $process.Kill(); $process.WaitForExit() }
    if([IO.File]::Exists($helper)){ [IO.File]::Delete($helper) }
    if(![IO.Directory]::GetFileSystemEntries($dir).Length){ [IO.Directory]::Delete($dir) }
}
