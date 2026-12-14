; [GPT] Separate personal test installer. Does not upgrade the stable AppId.
#define AppName "小双输入法 PLUS 语音内测版"
#define AppVersion "3.3.1"
#define Pub "..\src\ShuangpinIme.Windows\bin\Release\net10.0-windows\win-x64\publish"

[Setup]
AppId={{2C091EC8-E14D-4A1F-BBD3-D8FD5B6FB682}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=小双输入法
DefaultDirName={localappdata}\Programs\XiaoShuangImePLUS-VoicePreview
DefaultGroupName={#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=XiaoShuangImePLUS_VoicePreview_Setup_3.3.1-r10_win-x64
SetupIconFile=..\src\ShuangpinIme.Windows\Assets\app.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\XiaoShuangIme.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建内测版桌面快捷方式"; Flags: unchecked

[Files]
Source: "{#Pub}\XiaoShuangIme.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dicts\8105.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\base.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\ext.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\dicts\wubi86.dict.yaml"; DestDir: "{app}\dicts"; Flags: ignoreversion
Source: "..\schemes\sogou_example.json"; DestDir: "{app}\schemes"; Flags: ignoreversion
Source: "{#Pub}\voice\XiaoShuangVoice.exe"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "{#Pub}\voice\*.dll"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "{#Pub}\voice\XiaoShuangVoice.deps.json"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "{#Pub}\voice\XiaoShuangVoice.runtimeconfig.json"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "{#Pub}\voice\model\model.int8.onnx"; DestDir: "{app}\voice\model"; Flags: ignoreversion
Source: "{#Pub}\voice\model\tokens.txt"; DestDir: "{app}\voice\model"; Flags: ignoreversion
Source: "{#Pub}\phone-mic\XiaoShuangPhoneMic.exe"; DestDir: "{app}\phone-mic"; Flags: ignoreversion
Source: "{#Pub}\phone-mic\*.dll"; DestDir: "{app}\phone-mic"; Flags: ignoreversion
Source: "{#Pub}\phone-mic\XiaoShuangPhoneMic.deps.json"; DestDir: "{app}\phone-mic"; Flags: ignoreversion
Source: "{#Pub}\phone-mic\XiaoShuangPhoneMic.runtimeconfig.json"; DestDir: "{app}\phone-mic"; Flags: ignoreversion
Source: "{#Pub}\phone-mic\XiaoShuangPhoneMic.staticwebassets.endpoints.json"; DestDir: "{app}\phone-mic"; Flags: ignoreversion
Source: "..\docs\windows-phone-mic.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\XiaoShuangIme.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\XiaoShuangIme.exe"; WorkingDir: "{app}"; Tasks: desktopicon
