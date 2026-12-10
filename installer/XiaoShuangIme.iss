; 小双输入法 Windows 安装包脚本 (Inno Setup 7)
#define MyAppName "小双输入法 PLUS"
#define MyAppVersion "2.0.2"
#define MyAppPublisher "小双输入法"
#define MyAppExeName "XiaoShuangIme.exe"

[Setup]
AppId={{8E7B9C3D-4A21-4F6B-9D82-5F1A2B3C4D5E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\XiaoShuangIme
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=output
OutputBaseFilename=XiaoShuangIme_Setup_{#MyAppVersion}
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
Source: "..\dicts\8105.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\base.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\wubi86.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\schemes\sogou_example.json"; DestDir: "{app}\schemes"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载{#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "XiaoShuangIme"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行{#MyAppName}"; Flags: nowait postinstall
