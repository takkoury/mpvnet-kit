[Setup]
AppId=mpvnet-kit
AppName=mpvnet-kit
AppVersion={#KitVersion}
AppPublisher=mpvnet-kit
VersionInfoVersion={#KitVersion}
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
PrivilegesRequired=lowest
MinVersion=10.0.14393
WizardStyle=modern
DefaultDirName={localappdata}\Programs\mpvnet-kit
CreateAppDir=yes
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
DisableStartupPrompt=yes
DirExistsWarning=no
AppendDefaultDirName=no
AllowRootDirectory=yes
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
UsePreviousGroup=no
UsePreviousSetupType=no
UsePreviousTasks=no
UsePreviousLanguage=no
CloseApplications=no
RestartApplications=no
AllowCancelDuringInstall=no
OutputDir={#OutputDirectory}
OutputBaseFilename={#OutputName}
Compression=lzma2
SolidCompression=no

[Languages]
Name: "chs"; MessagesFile: "{#ChineseLanguageFile}"

[Messages]
ExitSetupMessage=确定退出安装程序吗？

[Types]
Name: "full"; Description: "完整安装"
Name: "custom"; Description: "自定义安装"; Flags: iscustom

[Components]
Name: "core"; Description: "mpv.net 与 kit 本体"; Types: full custom; Flags: fixed
Name: "ffmpeg"; Description: "FFmpeg · 导出视频片段、提取字幕行"; Types: full
Name: "python"; Description: "Python · 转换 B 站弹幕"; Types: full
Name: "ytdlp"; Description: "yt-dlp · 解析网站视频链接"; Types: full
Name: "web"; Description: "从网页打开 mpv.net"; Types: full
Name: "web\bilibili"; Description: "B 站"; Types: full
Name: "web\youtube"; Description: "YouTube"; Types: full

[Files]
Source: "{#PackageDir}\tools\inno-maintenance.ps1"; Flags: dontcopy
Source: "{#PackageDir}\tools\common.psm1"; Flags: dontcopy
Source: "{#PackageDir}\tools\installer-location.ps1"; Flags: dontcopy
Source: "{#PayloadFile}"; DestName: "payload.zip"; Flags: dontcopy nocompression

[Run]
Filename: "{code:CompletedLaunchProgram}"; Parameters: "{code:CompletedLaunchArguments}"; WorkingDir: "{code:CompletedLaunchDirectory}"; Description: "启动 mpv.net"; Flags: postinstall nowait skipifsilent runascurrentuser; Check: CanLaunchCompletedPlayer

[Code]
#include "bridge.iss"
#include "wizard.iss"
