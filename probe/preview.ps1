param([Parameter(Mandatory=$true)][string]$Exe, [string]$FolderShot, [string]$HoverShot, [string]$MoreShot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Windows.Forms
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$dir = Join-Path ([IO.Path]::GetTempPath()) ("tuckdock-probe-" + [guid]::NewGuid().ToString("N"))
$null = [IO.Directory]::CreateDirectory($dir)
$app = [Windows.Application]::new()
$app.ShutdownMode = 'OnExplicitShutdown'
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$static = [Reflection.BindingFlags]'NonPublic,Static'
function Test-Condition($condition, $label) {
    if (!$condition) { throw "FAILED $label" }
    Write-Output "PASS $label"
}
try {
    $dock = [TuckDock.Views.DockWindow]::new($dir)
    $dock.Settings = [TuckDock.Services.AppSettings]::new($dir)
    $dock.Opacity = 0
    $dock.Settings.Status = $false
    $dock.Show()
    $dock.RenderDock()
    $dock.UpdateLayout()
    $dockType = $dock.GetType()
    $root = $dockType.GetField('_items', $flags).GetValue($dock)
    $initial = $root.Count
    $panel = $dockType.GetField('_panel', $flags).GetValue($dock)
    Test-Condition (!$dock.IsHitTestVisible) 'Isolated preview does not accept user clicks'
    Test-Condition ($panel.Children.Count -eq $initial + 3) 'Start, search and app center on first launch'
    Test-Condition ($dock.Settings.Size -eq 44 -and $dock.Settings.Radius -eq 22) 'Floating layout defaults'
    Test-Condition ($dock.Content.Margin.Bottom -gt 0 -and $dock.Content.Effect -ne $null) 'Space for soft shadow'
    $dock.Settings.Alpha = 0
    $dock.RenderDock()
    Test-Condition ($dock.Content.Effect -eq $null -and $dock.Content.Background.Color.A -eq 0) 'Transparent background without shadow'
    $dock.Settings.Alpha = 62
    $dock.RenderDock()
    $bounds=@($dock.Left,$dock.Top,$dock.ActualWidth,$dock.ActualHeight,$panel.Children[3].TranslatePoint([Windows.Point]::new(0,0),$panel).X) -join ','
    $panel.SetPointer(2*($panel.BaseSize+$panel.Spacing)+$panel.BaseSize/2)
    $dock.UpdateLayout()
    $now=@($dock.Left,$dock.Top,$dock.ActualWidth,$dock.ActualHeight,$panel.Children[3].TranslatePoint([Windows.Point]::new(0,0),$panel).X) -join ','
    Test-Condition ($bounds -eq $now) 'Hover leaves dock and adjacent icons fixed'
    Test-Condition ($panel.Children[2].Child.Child.RenderTransform -is [Windows.Media.TransformGroup]) 'Only artwork has hover transform'
    if([Windows.SystemParameters]::ClientAreaAnimation){
        $motion=$panel.GetType().GetField('_hover',$flags).GetValue($panel)
        $active=$motion.GetType().GetField('_active',$flags)
        function Get-ArtScale($index) { $panel.Children[$index].Child.Child.RenderTransform.Children[0].ScaleX }
        function Get-ArtLift($index) { -$panel.Children[$index].Child.Child.RenderTransform.Children[1].Y }
        function Wait-Hover($ms=2000) {
            $end=[datetime]::UtcNow.AddMilliseconds($ms)
            do { [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([action]{},[Windows.Threading.DispatcherPriority]::Background); Start-Sleep -Milliseconds 12 } while ($active.GetValue($motion) -and [datetime]::UtcNow -lt $end)
            if ($ms -eq 2000 -and $active.GetValue($motion)) { throw 'Hover did not settle' }
        }
        $panel.SetPointer(2.5*($panel.BaseSize+$panel.Spacing)+$panel.BaseSize/2)
        Wait-Hover
        $a=(Get-ArtScale 2)
        $b=(Get-ArtScale 3)
        Test-Condition ($a -gt 1.1 -and [math]::Abs($a-$b) -lt .01) 'Neighboring icons share the gap'
        $gap=2.5*($panel.BaseSize+$panel.Spacing)+$panel.BaseSize/2
        $panel.SetPointer($gap+.8)
        Wait-Hover
        Test-Condition ((Get-ArtScale 2) -eq $a) 'Tiny pointer jitter does not restart the spring'
        $panel.GetType().GetMethod('LeavePointer',$flags).Invoke($panel,@())
        $leaveAt=$motion.GetType().GetField('_leaveAt',$flags)
        Test-Condition ($leaveAt.GetValue($motion) -ge .09) 'Grace period before falling back'
        $panel.SetPointer($gap-.8)
        Test-Condition ($leaveAt.GetValue($motion) -eq 0) 'Re-entry cancels the pending leave'
        $signature=$dockType.GetField('_signature',$flags)
        $signature.SetValue($dock,'sentinel')
        $dockType.GetMethod('Tick',$flags).Invoke($dock,@())
        Test-Condition ($signature.GetValue($dock) -eq 'sentinel') 'Background tick defers changes while hovering'
        $dock.RenderDock()
        Wait-Hover
        Test-Condition ((Get-ArtScale 2) -eq $a) 'Short leave and rebuild preserve the hover'
        Test-Condition ([Windows.Controls.ToolTipService]::GetPlacement($panel.Children[2]) -eq 'Top') 'Tooltip is anchored above its slot'
        $tip=[Windows.Controls.ToolTip]::new()
        $tip.Content=$panel.Children[2].ToolTip
        $tip.PlacementTarget=$panel.Children[2]
        $tip.Placement=[Windows.Controls.ToolTipService]::GetPlacement($tip.PlacementTarget)
        $tip.VerticalOffset=[Windows.Controls.ToolTipService]::GetVerticalOffset($tip.PlacementTarget)
        $tip.Opacity=0
        try {
            $tip.IsOpen=$true
            Wait-Hover
            Test-Condition ($tip.IsOpen -and (Get-ArtScale 2) -eq $a) 'Open WPF tooltip preserves the scale'
        } finally { $tip.IsOpen=$false }
        $track=$panel.GetType().GetMethod('TrackPointer',$flags)
        $track.Invoke($panel,@([Windows.Point]::new($gap+6,-5)))
        Wait-Hover
        Test-Condition ((Get-ArtScale 3) -gt $b) 'Follow the raised artwork'
        $track.Invoke($panel,@([Windows.Point]::new(.5,8)))
        $track.Invoke($panel,@([Windows.Point]::new(-.5,8)))
        Test-Condition ($leaveAt.GetValue($motion) -eq 0) 'Small edge movement keeps the first icon engaged'
        $track.Invoke($panel,@([Windows.Point]::new($panel.ActualWidth+1,8)))
        Test-Condition ($leaveAt.GetValue($motion) -eq 0) 'Small edge movement keeps the last icon engaged'
        Test-Condition ($dock.AutoHide.ContactOverride.Invoke()) 'Raised artwork still holds the dock open'
        $panel.SetPointer($gap+40)
        Wait-Hover 35
        $panel.SetPointer($gap-40)
        Wait-Hover
        Test-Condition ((Get-ArtScale 2) -gt $a) 'Reverse quickly without sticking'
        $panel.GetType().GetMethod('LeavePointer',$flags).Invoke($panel,@())
        $dock.RenderDock()
        Wait-Hover
        Test-Condition ((Get-ArtScale 2) -eq 1) 'Settle after leaving during refresh'
        $running=$dockType.GetField('_windows',$flags).GetValue($dock)
        $sample=[Activator]::CreateInstance($assembly.GetType('TuckDock.Services.AppWindow'),$true)
        $sample.GetType().GetField('Path',$flags).SetValue($sample,$Exe)
        $running.Add($sample)
        $dockType.GetMethod('Tick',$flags).Invoke($dock,@())
        Test-Condition ($panel.Children[$panel.Children.Count-1].Tag -eq $Exe) 'Update a running tile after leaving'
        $running.Clear()
        $dockType.GetMethod('Tick',$flags).Invoke($dock,@())
        Test-Condition ($panel.Children.Count -eq $initial+3) 'Remove a closed app after refresh'
        $style=$dock.Settings.GetType().GetProperty('HoverStyle',$flags)
        foreach($id in @(0,2)){
            $style.SetValue($dock.Settings,[int]$id)
            $dock.RenderDock()
            $panel.SetPointer(2*($panel.BaseSize+$panel.Spacing)+$panel.BaseSize/2)
            Wait-Hover
            $neighbor=(Get-ArtScale 3)
            Test-Condition (($id -eq 0 -and $neighbor -eq 1) -or ($id -eq 2 -and $neighbor -gt 1.07)) "Hover style $id"
        }
        $style.SetValue($dock.Settings,1)
        $dock.RenderDock()
        Test-Condition ($bounds -eq (@($dock.Left,$dock.Top,$dock.ActualWidth,$dock.ActualHeight,$panel.Children[3].TranslatePoint([Windows.Point]::new(0,0),$panel).X) -join ',')) 'Wave leaves layout stationary'
        $lift=$dock.Settings.GetType().GetProperty('Lift',$flags)
        $dock.Settings.Size=40
        $dock.Settings.Gap=10
        $dock.Settings.Zoom=150
        $lift.SetValue($dock.Settings,16)
        $dock.RenderDock()
        $panel.SetPointer(170)
        Wait-Hover
        $scales=@(1..5 | ForEach-Object { (Get-ArtScale $_) - 1 })
        $heights=@(1..5 | ForEach-Object { Get-ArtLift $_ })
        foreach($values in @($scales,$heights)){
            Test-Condition ($null -ne $values[4] -and [math]::Abs($values[0]-$values[4]) -lt .001 -and [math]::Abs($values[1]-$values[3]) -lt .001 -and
                [math]::Abs($values[1]/$values[2]-.6) -lt .05 -and [math]::Abs($values[0]/$values[2]-.2) -lt .05) 'Two symmetric levels of scale and lift'
        }
        Test-Condition ($heights[2] -eq 16 -and $scales[2] -gt .4) 'Peak lift and magnification'
        if ($HoverShot) {
            $dock.Opacity=1
            try { $assembly.GetType('TuckDock.AppHost').GetMethod('SaveWindowRender',$static).Invoke($null,@($dock,$HoverShot)) }
            finally { $dock.Opacity=0 }
        }
        $dock.Settings.Size=68
        $dock.Settings.Gap=2
        $dock.RenderDock()
        $panel.SetPointer(209)
        Wait-Hover
        $pair=(Get-ArtScale 2) + (Get-ArtScale 3)
        Test-Condition ($pair * 32 -le 69.01) 'Dense icons retain one pixel clearance'
        $dock.Settings.Size=44
        $dock.Settings.Gap=8
        $dock.Settings.Zoom=125
        $lift.SetValue($dock.Settings,6)
        $dock.RenderDock()
    }
    $panel.ClearPointer()
    $timer=$dockType.GetField('_sync',$flags).GetValue($dock)
    $timer.Start()
    try {
        $dockType.GetField('_until',$flags).SetValue($dock,[DateTime]::UtcNow.AddSeconds(10))
        $dockType.GetMethod('RestoreForExit',$flags).Invoke($dock,@())
        Test-Condition ($timer.IsEnabled -and !$dockType.GetField('_until',$flags).GetValue($dock)) 'Cancelled logoff keeps sync but not pending hide'
    } finally { $timer.Stop() }
    Test-Condition ($dock.Settings.Zoom -eq 125) 'Default magnification'
    $dock.Settings.ShowDesktopToggle=$true
    $dock.Settings.ShowTaskbarToggle=$true
    $dock.RenderDock()
    Test-Condition ($panel.Children.Count -eq $initial + 5) 'Dock layout with both visibility controls'
    Test-Condition ($panel.Children[2].Name -eq 'DesktopToggle' -and $panel.Children[3].Name -eq 'TaskbarToggle') 'Taskbar next to desktop'
    $dock.Settings.ShowTaskbarToggle = $false
    $dock.RenderDock()
    Test-Condition ($panel.Children.Count -eq $initial + 4 -and $panel.Children[2].Name -eq 'DesktopToggle') 'Independent taskbar button'
    $dock.Settings.ShowTaskbarToggle = $true
    $dock.Settings.ShowDesktopToggle = $false
    $dock.RenderDock()
    Test-Condition ($panel.Children[2].Name -eq 'TaskbarToggle') 'Independent desktop button'
    $dock.Settings.ShowDesktopToggle = $true
    $dock.RenderDock()
    $export = $assembly.GetType('TuckDock.Services.ShortcutExport')
    $link = $export.GetMethod('Write', $static).Invoke($null, @($root[0], $dir.PSObject.BaseObject))
    $target = $export.GetMethod('Target', $static).Invoke($null, @($link.PSObject.BaseObject))
    Test-Condition ([IO.File]::Exists($target) -and $target.EndsWith('explorer.exe')) 'Shortcut roundtrip'
    $oldIcon = [TuckDock.Services.IconService]::GetIcon($link)
    Test-Condition ($null -ne $oldIcon -and [object]::ReferenceEquals($oldIcon,[TuckDock.Services.IconService]::GetIcon($link))) 'Cache unchanged shortcut icon'
    [IO.File]::SetLastWriteTimeUtc($link, [IO.File]::GetLastWriteTimeUtc($link).AddSeconds(4))
    $newIcon = [TuckDock.Services.IconService]::GetIcon($link)
    Test-Condition ($null -ne $newIcon -and ![object]::ReferenceEquals($oldIcon,$newIcon)) 'Refresh modified shortcut icon'
    $data = [Windows.DataObject]::new()
    $files = [Collections.Specialized.StringCollection]::new()
    $null = $files.Add($link)
    $data.SetFileDropList($files)
    $ctor = [Windows.DragEventArgs].GetConstructors($flags) | Where-Object { $_.GetParameters().Count -eq 5 } | Select-Object -First 1
    $eventArgs = $ctor.Invoke(@($data.PSObject.BaseObject, [Windows.DragDropKeyStates]::None, [Windows.DragDropEffects]::Copy, $dock.Content, [Windows.Point]::new(1,1)))
    $eventArgs.RoutedEvent = [Windows.DragDrop]::DropEvent
    $dock.Content.RaiseEvent($eventArgs)
    Test-Condition ($root.Count -eq $initial+1 -and $root[$initial].Path -eq $link -and [IO.File]::Exists($link)) 'WPF drop pins a shortcut'
    $eventArgs.Handled = $false
    $dock.Content.RaiseEvent($eventArgs)
    Test-Condition ($root.Count -eq $initial+1) 'No duplicate'
    $appWindow = $assembly.GetType('TuckDock.Services.AppWindow')
    $windows = $appWindow.GetMethod('Read', $static).Invoke($null, @())
    Test-Condition ($null -ne $windows) 'Window enumeration'
    $dockType.GetMethod('Tick', $flags).Invoke($dock, @())
    Test-Condition ($panel.Children.Count -eq $initial + 6) 'Preview excludes real running tiles'
    $prefs = [TuckDock.Views.SettingsWindow]::new($dock.Settings, $dock, [Action]{})
    foreach ($page in 0..6) { $prefs.GetType().GetMethod('Build',$flags).Invoke($prefs, @([int]$page)) }
    Test-Condition ($null -ne $prefs.Content) 'Settings pages'
    $prefs.ShowActivated = $false
    $prefs.IsHitTestVisible = $false
    $prefs.Opacity = 0
    $prefs.Show()
    function Find-UiByName($node, [string]$name) {
        if ($node -is [Windows.FrameworkElement] -and $node.Name -eq $name) { return $node }
        if ($node -is [Windows.Controls.Panel]) { foreach ($ch in $node.Children) { $r = Find-UiByName $ch $name; if ($r) { return $r } } }
        elseif ($node -is [Windows.Controls.Decorator] -and $node.Child) { return Find-UiByName $node.Child $name }
        return $null
    }
    $prefs.GetType().GetMethod('Build',$flags).Invoke($prefs,@(4))
    $launch=Find-UiByName ($prefs.GetType().GetField('_page',$flags).GetValue($prefs)) 'LaunchMode'
    Test-Condition ($launch.Items.Count -eq 3 -and $launch.SelectedIndex -eq 0) 'Pinned application launch strategies'
    $nav=$prefs.GetType().GetField('_nav',$flags).GetValue($prefs)
    Test-Condition ($nav.Children.Count -eq 8) 'Seven settings pages'
    $catalog=$assembly.GetType('TuckDock.Services.SystemPins').GetMethod('List',$static).Invoke($null,@())
    Test-Condition ($catalog.Count -ge 14 -and $catalog.Path -contains 'notepad.exe') 'System apps and folders'
    $prefs.GetType().GetMethod('ShowDesktopPage',$flags).Invoke($prefs,@())
    $prefs.UpdateLayout()
    if ([Windows.SystemParameters]::WorkArea.Height -ge 630) {
        Test-Condition ($prefs.GetType().GetField('_body',$flags).GetValue($prefs).ScrollableHeight -lt 1) 'Desktop and taskbar page fits'
    }
    $prefs.Close()
    $persisted = [TuckDock.Services.DockConfigService]::new($dir).Load()
    Test-Condition ($persisted.Count -eq $initial+1 -and $persisted[$initial].Path -eq $link) 'Reload pins'
    $tree = $assembly.GetType('TuckDock.Models.DockTree')
    $moved = $tree.GetMethod('Move', $static).Invoke($null, @($persisted.PSObject.BaseObject, $persisted[$initial], $persisted.PSObject.BaseObject, 0, $persisted[0], 'Demo'))
    $config = [TuckDock.Services.DockConfigService]::new($dir)
    $config.Save($persisted)
    $persisted = $config.Load()
    Test-Condition ($moved -and $persisted[0].Children.Count -eq 2 -and $persisted[0].Children[1].Path -eq $link) 'Merge and reload'
    $group = [TuckDock.Models.DockItem]::new()
    $group.Name = 'Demo'
    $group.Children = $persisted
    $root.Clear()
    $root.Add($group)
    $dock.RenderDock()
    $dockType.GetMethod('ShowFolder', $flags).Invoke($dock, @($group.PSObject.BaseObject))
    $folder = $dockType.GetField('_folder', $flags).GetValue($dock)
    Test-Condition ($folder.IsVisible) 'Open folder'
    function Wait-Folder {
        $until=[datetime]::UtcNow.AddMilliseconds(240)
        do { [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([action]{},[Windows.Threading.DispatcherPriority]::Background);Start-Sleep -Milliseconds 14 } while ([datetime]::UtcNow -lt $until)
    }
    Wait-Folder
    if ($FolderShot) {
        $assembly.GetType('TuckDock.AppHost').GetMethod('SaveWindowRender',$static).Invoke($null,@($folder,$FolderShot))
    }
    $header=$folder.Content.Child.Children[0]
    $edit=$header.Children | Where-Object Name -eq 'EditName'
    $input=$header.Children | Where-Object Name -eq 'FolderName'
    Test-Condition ($edit -is [Windows.Controls.Button] -and $input -is [Windows.Controls.TextBox]) 'Inline rename controls'
    function Invoke-NameButton { $edit.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent)) }
    Invoke-NameButton
    Test-Condition ($input.IsVisible -and $input.SelectedText -eq 'Demo') 'Select full folder name'
    $input.Text='  Tools  '
    Invoke-NameButton
    Test-Condition ($config.Load()[0].Name -eq 'Tools' -and $folder.IsVisible) 'Rename persists without closing'
    Invoke-NameButton
    $input.Text='    '
    Invoke-NameButton
    Test-Condition ($group.Name -eq 'Tools') 'Reject blank name'
    Invoke-NameButton
    $input.Text='Discard'
    $folder.GetType().GetMethod('FinishRename',$flags).Invoke($folder,@($false))
    Test-Condition ($group.Name -eq 'Tools' -and !$input.IsVisible) 'Cancel inline rename'
    $close=$header.Children | Where-Object Name -eq 'CloseFolder'
    Test-Condition ($close -is [Windows.Controls.Button]) 'Accessible folder close button'
    Test-Condition ($folder.Left -ge 0 -and $folder.Left+$folder.Width -le [Windows.SystemParameters]::PrimaryScreenWidth) 'Folder bounds'
    $close.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Wait-Folder
    Test-Condition (!$folder.IsVisible) 'Close folder with button'
    1..2 | ForEach-Object { $dockType.GetMethod('ShowFolder',$flags).Invoke($dock,@($group.PSObject.BaseObject)) }
    Wait-Folder
    Test-Condition ($null -eq $dockType.GetField('_folder',$flags).GetValue($dock)) 'Same tile toggles folder'
    $dockType.GetMethod('ShowFolder',$flags).Invoke($dock,@($group.PSObject.BaseObject))
    $folder=$dockType.GetField('_folder',$flags).GetValue($dock)
    Wait-Folder
    function Invoke-DockClick($target) {
        $up=[Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
        $up.RoutedEvent=[Windows.Input.Mouse]::PreviewMouseUpEvent
        $target.RaiseEvent($up)
        Test-Condition (!$up.Handled) 'Click reaches original target'
    }
    $groupTile=$panel.Children | Where-Object Tag -eq $group | Select-Object -First 1
    $monitor=$folder.GetType().GetField('_monitor',$flags).GetValue($folder)
    $registered=$monitor.GetType().GetProperty('Registered',$flags)
    $check=$monitor.GetType().GetMethod('CheckTarget',$flags)
    Test-Condition ($registered.GetValue($monitor)) 'Folder registers mouse observation'
    $check.Invoke($monitor,@([Windows.Interop.WindowInteropHelper]::new($folder).Handle,[int]1))
    $check.Invoke($monitor,@([Windows.Interop.WindowInteropHelper]::new($dock).Handle,[int]1))
    Test-Condition ($registered.GetValue($monitor)) 'Inside and Dock presses do not preempt dragging'
    $dockType.GetField('_dragged',$flags).SetValue($dock,$group.PSObject.BaseObject)
    $check.Invoke($monitor,@([IntPtr]::new(1),[int]1))
    $check.Invoke($monitor,@([IntPtr]::new(1),[int]2))
    $dockType.GetField('_dragged',$flags).SetValue($dock,$null)
    Test-Condition ($registered.GetValue($monitor)) 'Drag protects folder'
    Invoke-DockClick $groupTile
    Wait-Folder
    Test-Condition $folder.IsVisible 'Original tile defers toggle to normal click'
    $dockType.GetField('_menu',$flags).SetValue($dock,$true)
    Invoke-DockClick $dock.Content
    $dockType.GetField('_menu',$flags).SetValue($dock,$false)
    Wait-Folder
    Test-Condition $folder.IsVisible 'Context menu protects folder'
    $folder.GetType().GetMethod('BeginRename',$flags).Invoke($folder,@())
    $folder.GetType().GetField('_name',$flags).GetValue($folder).Text='Outside'
    Invoke-DockClick $dock.Content
    Wait-Folder
    Test-Condition (!$folder.IsVisible -and $config.Load()[0].Name -eq 'Outside') 'Outside click saves name and closes folder'
    Test-Condition ($panel.Children.Contains($groupTile) -and $groupTile.ToolTip -eq 'Outside') 'Rename preserves click target'
    Test-Condition (!$registered.GetValue($monitor)) 'Monitor stops after dismissal'
    $dockType.GetMethod('ShowFolder',$flags).Invoke($dock,@($group.PSObject.BaseObject))
    $folder=$dockType.GetField('_folder',$flags).GetValue($dock)
    $monitor=$folder.GetType().GetField('_monitor',$flags).GetValue($folder)
    $check.Invoke($monitor,@([IntPtr]::new(1),[int]1))
    Wait-Folder
    Test-Condition $folder.IsVisible 'External press can still drag into folder'
    $check.Invoke($monitor,@([Windows.Interop.WindowInteropHelper]::new($folder).Handle,[int]2))
    Wait-Folder
    Test-Condition $folder.IsVisible 'External drop keeps folder open'
    $check.Invoke($monitor,@([IntPtr]::new(1),[int]1))
    $check.Invoke($monitor,@([IntPtr]::new(1),[int]2))
    Wait-Folder
    Test-Condition (!$folder.IsVisible) 'External click without focus change dismisses folder'
    $motion=$dockType.GetField('_motion',$flags).GetValue($dock)
    $active=$motion.GetType().GetProperty('Active',$flags)
    $dockType.GetMethod('PreviewMotion',$flags).Invoke($dock,@())
    if([Windows.SystemParameters]::ClientAreaAnimation){
        Test-Condition ($active.GetValue($motion)) 'Animated preview starts'
        Wait-Folder
        Test-Condition ($panel.Children[0].Child.RenderTransform -is [Windows.Media.TransformGroup]) 'Wave transforms independent of hover'
        $motion.GetType().GetMethod('Play',$flags).Invoke($motion,@($dock.Settings.PSObject.BaseObject,$true,$null))
        1..4 | ForEach-Object { Wait-Folder }
        Test-Condition (!$active.GetValue($motion) -and $dock.Content.Opacity -eq 1 -and $dock.IsVisible) 'Reverse mid-wave and settle'
    }
    $dockType.GetMethod('PreviewMotion',$flags).Invoke($dock,@())
    1..7 | ForEach-Object { Wait-Folder }
    Test-Condition (!$active.GetValue($motion) -and $dock.IsVisible -and $panel.Children[0].Child.Opacity -eq 1) 'Complete hide and reveal preview'
    if([Windows.SystemParameters]::ClientAreaAnimation){
        $motion.GetType().GetMethod('Play',$flags).Invoke($motion,@($dock.Settings.PSObject.BaseObject,$true,$null))
        if ($dock.Settings.HideTaskbar -or $dock.Settings.HideDesktop) { throw 'Unexpected preview settings' }
        $dockType.GetMethod('ApplyVisibility',$flags).Invoke($dock,@())
        Test-Condition ($active.GetValue($motion)) 'Startup visibility preserves the entrance animation'
        $origin=$motion.GetType().GetField('_anchor',$flags).GetValue($motion)
        $motion.GetType().GetMethod('Draw',$flags).Invoke($motion,@([double](360 * .52)))
        $y=$panel.Children[$origin].Child.RenderTransform.Children[1].Y
        Test-Condition ([Math]::Abs($y + 10) -lt .01) "Configured jump height (Y=$y)"
        $motion.GetType().GetMethod('Stop',$flags).Invoke($motion,@())
    }
    $db=$dockType.GetField('_config',$flags).GetValue($dock)
    $record=[TuckDock.Models.DockItem]::new()
    $record.Name='Restore me'
    $record.Path='calc.exe'
    $history=$db.GetType().GetProperty('Recent',$flags).GetValue($db)
    $history.Add($record)
    $manager=[TuckDock.Views.SettingsWindow]::new($dock.Settings,$dock,[Action]{})
    $manager.GetType().GetMethod('Build',$flags).Invoke($manager,@(4))
    $pagePanel=$manager.GetType().GetField('_page',$flags).GetValue($manager)
    $restore=(Find-UiByName $pagePanel 'RecentRow').Children[0]
    $restore.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Test-Condition ($history.Count -eq 0 -and $config.Load()[-1].Path -eq 'calc.exe') 'Restore recent entry from Settings'
    $manager.Close()
    $manual=[TuckDock.Models.DockItem]::new()
    $manual.Name='Command'
    $manual.Path='control.exe'
    $history.Add($manual)
    $fullPath=[IO.Path]::Combine([Environment]::SystemDirectory,'control.exe')
    $import=$dockType.GetMethod('Import',$flags)
    $import.Invoke($dock,@([string[]]@($fullPath),$root.PSObject.BaseObject,[int]$root.Count,$null))
    Test-Condition ($history.Count -eq 0 -and $config.Load()[-1].Path -eq $fullPath) 'Manual pin clears the matching system command'
    $dockType.GetMethod('AddDirectory',$flags).Invoke($dock,@($dir.PSObject.BaseObject))
    Test-Condition ($config.Load()[-1].IsFolder) 'Manual folder pin'
    $known=$dockType.GetMethod('FindPin',$flags).Invoke($dock,@('control.exe'))
    Test-Condition ($known.Path -eq $fullPath) 'System catalog detects an existing absolute path'
    $dock.AutoHide.Collapse()
    Test-Condition (!$dock.IsVisible) 'Collapse'
    $dock.AutoHide.Expand($false)
    Test-Condition ($dock.IsVisible) 'Expand'
    . "$PSScriptRoot\overflow.ps1"
} finally {
    if ($dock) { $dock.Close() }
    $app.Shutdown()
    foreach ($file in @('dock.txt','dock.txt.bak','dock.txt.tmp',$link)) {
        if (!$file) { continue }
        $candidate = if ([IO.Path]::IsPathRooted($file)) { $file } else { Join-Path $dir $file }
        if ([IO.Path]::GetDirectoryName($candidate) -eq $dir -and [IO.File]::Exists($candidate)) {
            [IO.File]::Delete($candidate)
        }
    }
    if ([IO.Directory]::GetFileSystemEntries($dir).Length -eq 0) { [IO.Directory]::Delete($dir) }
}
