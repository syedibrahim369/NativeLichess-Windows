; The NativeLichess installer, built by scripts/publish.ps1 with Inno Setup 6 (https://jrsoftware.org/isinfo.php):
;   ISCC /DAppVersion=1.2.3 /DRuntime=win-x64 /DSourceDir=... /DOutputDir=... installer.iss
; It installs for the current user, without admin rights, and updates an older version in place.
; Settings and sign-in are stored outside the app folder, so updating and uninstalling leave them alone.

#ifndef AppVersion
  #error Pass /DAppVersion
#endif
#ifndef Runtime
  #define Runtime "win-x64"
#endif

[Setup]
; Never change AppId: it is how a new version finds the one it replaces.
AppId={{6F0E1B0C-3C0B-4C55-9E0B-6B7C0B6D3A51}
AppName=NativeLichess
AppVersion={#AppVersion}
AppVerName=NativeLichess {#AppVersion}
AppPublisher=NativeLichess
AppPublisherURL=https://github.com/syedibrahim369/NativeLichess-Windows
AppSupportURL=https://github.com/syedibrahim369/NativeLichess-Windows/issues
AppUpdatesURL=https://github.com/syedibrahim369/NativeLichess-Windows/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\NativeLichess
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
#if Runtime == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=NativeLichess-Setup-{#AppVersion}-{#Runtime}
SetupIconFile=..\src\NativeLichess.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\NativeLichess.exe
UninstallDisplayName=NativeLichess
#if Ver >= EncodeVer(6,6,0)
WizardStyle=modern dynamic
#else
WizardStyle=modern
#endif
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes
; Offers to close the app (and the Stockfish it runs) when updating.
CloseApplications=force
RestartApplications=no

[Tasks]
Name: desktopicon; Description: "Put an icon on the desktop"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\NativeLichess"; Filename: "{app}\NativeLichess.exe"
Name: "{userdesktop}\NativeLichess"; Filename: "{app}\NativeLichess.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\NativeLichess.exe"; Description: "Open NativeLichess"; Flags: nowait postinstall skipifsilent

[Code]
const
  PgnClass = 'Software\Classes\NativeLichess.pgn';
  PgnExtension = 'Software\Classes\.pgn';

{ The app can register itself for .pgn files (see PgnAssociation.cs). Undo that, but only if it points at
  the copy being removed. }
procedure RemovePgnAssociation;
var
  Command, Owner: String;
begin
  if not RegQueryStringValue(HKCU, PgnClass + '\shell\open\command', '', Command) then Exit;
  if Pos(Lowercase(ExpandConstant('{app}\NativeLichess.exe')), Lowercase(Command)) = 0 then Exit;
  RegDeleteKeyIncludingSubkeys(HKCU, PgnClass);
  RegDeleteValue(HKCU, PgnExtension + '\OpenWithProgids', 'NativeLichess.pgn');
  if RegQueryStringValue(HKCU, PgnExtension, '', Owner) and (Owner = 'NativeLichess.pgn') then
    RegDeleteValue(HKCU, PgnExtension, '');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then RemovePgnAssociation;
end;