; Build with Inno Setup after build.ps1. Pass /DBuildDir=... for a custom output.
#ifndef BuildDir
#define BuildDir "bin"
#endif

#define AppName "TuckDock"
#define AppVersion "1.2.1"
#define NumericVersion "1.2.1.0"
#define AppPublisher "theGu218"
#define AppUrl "https://github.com/theGu218/TuckDock"
#define AppExe "TuckDock.exe"

[Setup]
AppId={{9F3C2A41-6B7E-4D51-9A2E-6C0E1D7B4A10}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#NumericVersion}
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename=TuckDock-{#AppVersion}-setup
SetupIconFile=src\app.ico
Compression=lzma
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\{#AppExe}
AppMutex=Local\TuckDock.SingleInstance
UsePreviousTasks=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式 / Create desktop shortcut"; GroupDescription: "可选 / Optional"; Flags: checkedonce
Name: "autostart"; Description: "开机自启 / Start with Windows"; GroupDescription: "可选 / Optional"; Flags: unchecked

[Files]
Source: "{#BuildDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BuildDir}\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Startup entry is created only when the user ticks the optional task.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
  ValueName: "TuckDock"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart

; Let Inno uninstall only the installed files. Keep user shortcut storage.
[Code]
// 卸载时清掉启动项（无论安装时是否勾选，避免残留）。
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER,
      'Software\Microsoft\Windows\CurrentVersion\Run', 'TuckDock');
end;
