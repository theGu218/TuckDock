# Windows PowerShell STA. A short-lived windowless helper records only its own process starts.
param([Parameter(Mandatory=$true)][string]$Exe)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$dir=Join-Path ([IO.Path]::GetTempPath()) ('TuckDockLaunch-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($dir)
$helper=Join-Path $dir 'TuckDockLaunchProbe.exe'
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$marker=Join-Path $dir 'count'
$app=[Windows.Application]::new()
$app.ShutdownMode='OnExplicitShutdown'
function Wait-Messages([int]$ms) {
    $until=[datetime]::UtcNow.AddMilliseconds($ms)
    do {
        [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([action]{},[Windows.Threading.DispatcherPriority]::Background)
        Start-Sleep -Milliseconds 20
    } while([datetime]::UtcNow -lt $until)
}
try {
    Add-Type -OutputAssembly $helper -OutputType WindowsApplication -TypeDefinition @'
using System;
using System.IO;
public class Probe {
    public static void Main() {
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        File.AppendAllText(Path.Combine(dir,"count"), "1");
        for(int i=0;i<150 && !File.Exists(Path.Combine(dir,"done"));i++) System.Threading.Thread.Sleep(100);
    }
}
'@
    $dock=[TuckDock.Views.DockWindow]::new($dir)
    $dock.Settings=[TuckDock.Services.AppSettings]::new($dir)
    $dock.Settings.Running=$false
    $dock.Settings.Status=$false
    $dock.Opacity=0
    $dock.Show()
    $item=[TuckDock.Models.DockItem]::new()
    $item.Path=$helper
    $item.Name='Test'
    $open=$dock.GetType().GetMethod('OpenApp',$flags)
    function Request-Launch([bool]$force) {
        $open.Invoke($dock,@($item.PSObject.BaseObject,$dock.Content,$force))
    }
    Request-Launch $false
    Request-Launch $false
    Wait-Messages 1100
    Request-Launch $false
    Wait-Messages 350
    if([IO.File]::ReadAllText($marker) -ne '1'){throw 'duplicate process'}
    'PASS repeated requests start one process'
    $launched = Get-CimInstance Win32_Process -Filter "Name='TuckDockLaunchProbe.exe'" | Select-Object -First 1
    $explorers = @(Get-Process explorer -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
    if(!$launched -or ($explorers -notcontains [int]$launched.ParentProcessId)){
        throw ("expected explorer parent, got pid=$($launched.ParentProcessId) (self=$PID, explorers=$($explorers -join ','))")
    }
    "PASS launched process detaches to explorer.exe (parent=$($launched.ParentProcessId), self=$PID)"
    $mode=$asm.GetType('TuckDock.Services.LaunchMode')
    $dock.Settings.GetType().GetMethod('SetLaunchMode',$flags).Invoke($dock.Settings,@($helper.PSObject.BaseObject,[Enum]::Parse($mode,'Reuse')))
    Wait-Messages 6800
    Request-Launch $false
    Wait-Messages 300
    if([IO.File]::ReadAllText($marker) -ne '1' -or !$dock.GetType().GetProperty('Editing',$flags).GetValue($dock)){throw 'expected background instance menu'}
    'PASS reuse mode after cooldown with running tiles disabled'
    Request-Launch $true
    Wait-Messages 900
    if([IO.File]::ReadAllText($marker) -ne '11'){throw 'explicit launch suppressed'}
    'PASS explicit launch'
} finally {
    [IO.File]::WriteAllText((Join-Path $dir 'done'),'')
    if($dock){$dock.Close()}
    $app.Shutdown()
    Start-Sleep -Milliseconds 600
    foreach($leaf in 'done','count','TuckDockLaunchProbe.exe'){
        $file=Join-Path $dir $leaf
        if([IO.File]::Exists($file)){[IO.File]::Delete($file)}
    }
    if(![IO.Directory]::GetFileSystemEntries($dir).Length){[IO.Directory]::Delete($dir)}
}
