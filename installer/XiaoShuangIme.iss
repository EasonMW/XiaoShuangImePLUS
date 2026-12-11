; 小双输入法 Windows 安装包脚本 (Inno Setup 7)
#define MyAppName "小双输入法 PLUS"
#define MyAppVersion "3.2.3"
#define MyAppPublisher "小双输入法"
#define MyAppExeName "XiaoShuangIme.exe"

[Setup]
AppId={{B4F2A91E-7C38-4D15-A6E2-91F0C8D4E2B7}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\XiaoShuangImePLUS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=output
OutputBaseFilename=XiaoShuangImePLUS_Setup_{#MyAppVersion}
SetupIconFile=..\src\ShuangpinIme.Windows\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加任务:"
Name: "autostart"; Description: "开机自动启动{#MyAppName}(&A)"; GroupDescription: "附加任务:"

[Files]
Source: "..\src\ShuangpinIme.Windows\bin\Release\net10.0-windows\win-x64\publish\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\ShuangpinIme.Tsf\bin\x64\XiaoShuangIme.Tsf.dll"; DestDir: "{app}\tsf\x64"; Check: IsAdminInstallMode; BeforeInstall: RenameOldTsfDll; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "..\src\ShuangpinIme.Tsf\bin\x86\XiaoShuangIme.Tsf.dll"; DestDir: "{app}\tsf\x86"; Check: IsAdminInstallMode; BeforeInstall: RenameOldTsfDll; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "..\dicts\8105.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\base.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\ext.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\wubi86.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\schemes\sogou_example.json"; DestDir: "{app}\schemes"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载{#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "XiaoShuangImePLUS"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{sys}\regsvr32.exe"; Parameters: "/s ""{app}\tsf\x64\XiaoShuangIme.Tsf.dll"""; Check: IsAdminInstallMode; Flags: runhidden waituntilterminated
Filename: "{syswow64}\regsvr32.exe"; Parameters: "/s ""{app}\tsf\x86\XiaoShuangIme.Tsf.dll"""; Check: IsAdminInstallMode and IsWin64; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行{#MyAppName}"; Flags: nowait postinstall runasoriginaluser

[UninstallRun]
Filename: "{sys}\regsvr32.exe"; Parameters: "/u /s ""{app}\tsf\x64\XiaoShuangIme.Tsf.dll"""; Check: IsAdminInstallMode; RunOnceId: "UnregTsfX64"; Flags: runhidden waituntilterminated
Filename: "{syswow64}\regsvr32.exe"; Parameters: "/u /s ""{app}\tsf\x86\XiaoShuangIme.Tsf.dll"""; Check: IsAdminInstallMode and IsWin64; RunOnceId: "UnregTsfX86"; Flags: runhidden waituntilterminated

[Code]
procedure RenameOldTsfDll;
var
  Target, Backup: string;
begin
  Target := ExpandConstant(CurrentFileName);
  if FileExists(Target) then
  begin
    Backup := Target + '.old';
    DeleteFile(Backup);
    if RenameFile(Target, Backup) then
      RestartReplace(Backup, '');
  end;
end;
