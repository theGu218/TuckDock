param([Parameter(Mandatory=$true)][string]$Exe, [string]$Shot)
# Isolated preferences, simulated startup registration, no changes to Windows.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$app = [Windows.Application]::new()
$app.ShutdownMode = 'OnExplicitShutdown'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('TuckDock-settings-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
function Confirm-Setting($ok, $message) {
    if (!$ok) { throw "FAILED $message" }
    "PASS $message"
}
function Find-Control($root, [string]$name) {
    if ($root -is [Windows.FrameworkElement] -and $root.Name -eq $name) { return $root }
    if ($root -is [Windows.Controls.Panel]) {
        foreach ($c in $root.Children) { $r = Find-Control $c $name; if ($r) { return $r } }
    } elseif ($root -is [Windows.Controls.Decorator] -and $root.Child) {
        return Find-Control $root.Child $name
    } elseif ($root -is [Windows.Controls.ContentControl] -and $root.Content -is [Windows.DependencyObject]) {
        return Find-Control $root.Content $name
    }
    return $null
}
function Invoke-SettingClick($button) {
    $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
}
function New-SettingsEditor {
    $editor = [TuckDock.Views.SettingsWindow]::new($dock.Settings,$dock,[Action]{})
    $editor.Opacity=0
    $editor.ShowActivated=$false
    $editor.Show()
    $editor.UpdateLayout()
    return $editor
}
try {
    $dock = [TuckDock.Views.DockWindow]::new($dir)
    $dock.Settings = [TuckDock.Services.AppSettings]::new($dir)
    $file = $dock.Settings.FilePath
    $dock.Settings.Save()
    $editor = New-SettingsEditor
    $page = $editor.GetType().GetField('_page',$flags).GetValue($editor)
    $notice = $editor.GetType().GetField('_notice',$flags).GetValue($editor)
    Confirm-Setting (!$notice.IsVisible) 'No warning on first launch'
    $lock = [IO.File]::Open($file,'Open','Read','Read')
    try {
        $collect = Find-Control $page 'CollectShortcuts'
        $collect.IsChecked = $true
        Invoke-SettingClick $collect
        Confirm-Setting ($dock.Settings.Collect -and $notice.IsVisible -and $notice.Child.Children[1].Text.Contains('通用')) 'Failed change remains active with a visible warning'
        Confirm-Setting ([IO.File]::ReadAllText($file).Contains('Collect=0')) 'Previous file unchanged'
        $editor.GetType().GetMethod('ShowDesktopPage',$flags).Invoke($editor,@())
        Confirm-Setting ($notice.IsVisible) 'Warning survives navigation'
        $editor.Close()
        $editor = New-SettingsEditor
        $notice = $editor.GetType().GetField('_notice',$flags).GetValue($editor)
        Confirm-Setting ($notice.IsVisible) 'Reopen settings to retry'
        if ($Shot) {
            $assembly.GetType('TuckDock.AppHost').GetMethod('SaveWindowRender',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@($editor.Content,$Shot))
        }
    } finally { $lock.Dispose() }
    Invoke-SettingClick $notice.Child.Children[0]
    Confirm-Setting (!$notice.IsVisible -and [IO.File]::ReadAllText($file).Contains('Collect=1')) 'Retry saves once access returns'
    $editor.Close()
    $backup = [IO.File]::ReadAllText($file+'.bak')
    [IO.File]::WriteAllText($file,'broken')
    $dock.Settings = [TuckDock.Services.AppSettings]::new($dir)
    $dock.Settings.Load()
    $editor = New-SettingsEditor
    $notice = $editor.GetType().GetField('_notice',$flags).GetValue($editor)
    Confirm-Setting ($notice.IsVisible -and $notice.Child.Children[1].Text.Contains('settings.txt.bak')) 'Shows recovery source'
    Invoke-SettingClick $notice.Child.Children[0]
    Confirm-Setting (!$notice.IsVisible -and [IO.File]::ReadAllText($file+'.bak') -eq $backup) 'Accepting recovery protects the backup'
    $page = $editor.GetType().GetField('_page',$flags).GetValue($editor)
    $page.Children.Clear()
    $script:updates=0
    $apply = [Func[bool,bool]]{param($enabled) $script:updates++; return $enabled}
    $stale = [Enum]::Parse($assembly.GetType('TuckDock.Services.StartupState'),'Different')
    $editor.GetType().GetMethod('StartupControls',$flags).Invoke($editor,@($stale,$apply))
    $repair = Find-Control $page 'RepairStartup'
    Confirm-Setting ($null -ne $repair -and $script:updates -eq 0) 'Stale path offers repair without changing startup'
    Invoke-SettingClick $repair
    Confirm-Setting ($script:updates -eq 1 -and $dock.Settings.AutoStart) 'Explicit repair updates the simulated entry once'
    # 方案B 调音台预览：播放按钮在位、新消息角标可开可关
    $editor.GetType().GetMethod('ShowAnimationPage',$flags).Invoke($editor,@())
    $page = $editor.GetType().GetField('_page',$flags).GetValue($editor)
    $play = Find-Control $page 'PreviewPlayMotion'
    Confirm-Setting ($null -ne $play) 'Preview play button present on animation page'
    $msg = Find-Control $page 'PreviewMsgDemo'
    Invoke-SettingClick $msg
    $badge = Find-Control $page 'PreviewMsgBadge'
    Confirm-Setting ($null -ne $badge -and $badge.Visibility -eq 'Visible') 'Message demo shows unread badge'
    Invoke-SettingClick $msg
    Confirm-Setting ($badge.Visibility -eq 'Collapsed') 'Second click clears message demo'
} finally {
    if ($editor) { $editor.Close() }
    if ($dock) { $dock.Close() }
    $app.Shutdown()
    foreach ($name in 'settings.txt','settings.txt.bak') { [IO.File]::Delete((Join-Path $dir $name)) }
    if (![IO.Directory]::GetFileSystemEntries($dir).Length) { [IO.Directory]::Delete($dir) }
}
