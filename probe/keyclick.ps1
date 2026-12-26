param([Parameter(Mandatory=$true)][string]$Exe)
# 议题A 机制探针：ButtonTile 点击应先释放鼠标捕获并延迟执行 click（避免注入 Win 键时捕获未释放）。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$app = [Windows.Application]::new()
$app.ShutdownMode = 'OnExplicitShutdown'
$script:errors = [Collections.ArrayList]::new()
function Confirm-Key($ok, $msg) { if ($ok) { "PASS $msg" } else { "FAIL $msg"; [void]$script:errors.Add($msg) } }
$win = [Windows.Window]::new()
$win.Width = 200; $win.Height = 100; $win.ShowActivated = $false
$tile = $null
$script:spy = 0
$action = [Action]{ $script:spy++ }
$tile = $assembly.GetType('TuckDock.Views.DockWindow').GetMethod('ButtonTile', $flags).Invoke($null, @([Windows.UIElement]([Windows.Controls.TextBlock]::new()), 'spy', $action))
$win.Content = $tile
$win.Show()
$win.UpdateLayout()
$tile.CaptureMouse()
Confirm-Key ($tile.IsMouseCaptureWithin) 'capture held before click'
$up = [Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice, 0, [Windows.Input.MouseButton]::Left)
$up.RoutedEvent = [Windows.Input.Mouse]::MouseUpEvent
$tile.RaiseEvent($up)
Confirm-Key (!$tile.IsMouseCaptureWithin) 'click releases mouse capture immediately'
$frame = [Windows.Threading.DispatcherFrame]::new()
$timer = [Windows.Threading.DispatcherTimer]::new()
$timer.Interval = [TimeSpan]::FromMilliseconds(300)
$timer.Add_Tick({ $timer.Stop(); $frame.Continue = $false })
$timer.Start()
[Windows.Threading.Dispatcher]::PushFrame($frame)
Confirm-Key ($script:spy -eq 1) 'click action executes (deferred ok)'
$openStart = $assembly.GetType('TuckDock.Services.ShellActions').GetMethod('OpenStartMenu', $flags)
Confirm-Key ($null -ne $openStart) 'ShellActions.OpenStartMenu exists'
$win.Close()
$app.Shutdown()
if ($script:errors.Count) { throw ("FAILED: " + $script:errors.Count) }
'KEYCLICK OK'
