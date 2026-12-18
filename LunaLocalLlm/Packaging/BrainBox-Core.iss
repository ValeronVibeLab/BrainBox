; Исторический установщик раннего Core. Текущий маршрут собирает portable ZIP через Package-BrainBoxCore.ps1.
; Compile with Inno Setup 6 after running Build-BrainBoxCore.ps1.
#define SourceDir "..\artifacts\BrainBox-Core-win-x64"
[Setup]
AppName=BrainBox Core
AppVersion=1.0.0
DefaultDirName={autopf}\BrainBox Core
DefaultGroupName=BrainBox Core
OutputDir=..\artifacts\installer
OutputBaseFilename=BrainBox-Core-Setup
UninstallDisplayName=BrainBox Core
ArchitecturesInstallIn64BitMode=x64

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\BrainBox Core"; Filename: "{app}\LunaLocalLlm.exe"
Name: "{autodesktop}\BrainBox Core"; Filename: "{app}\LunaLocalLlm.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
