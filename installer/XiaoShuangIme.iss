; 小双输入法 Windows 安装包脚本 (Inno Setup 7)
#define MyAppName "小双输入法 PLUS"
#define MyAppVersion "3.0.0"
#define MyAppPublisher "小双输入法"
#define MyAppExeName "XiaoShuangIme.exe"

[Setup]
AppId={{B4F2A91E-7C38-4D15-A6E2-91F0C8D4E2B7}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\XiaoShuangImePLUS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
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
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "XiaoShuangImePLUS"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行{#MyAppName}"; Flags: nowait postinstall
