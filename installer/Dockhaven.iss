; Dockhaven setup: one file, two editions chosen on the first page. "Install" adds Start menu entries, an uninstaller, an optional
; startup entry and in-app updates. "Portable" only copies the program files to a folder you pick (no registry, no shortcuts).
; Silent runs install by default; add /PORTABLE=1 to copy the portable files. Build: ISCC.exe /DAppVersion=1.2.0 /DSourceDir="<framework-dependent publish folder>" /DOutDir="<output folder>" Dockhaven.iss
; The default build ships the framework-dependent program (WindowsLightweight profile, about a fifth of the size) and installs the
; ".NET 10 Desktop Runtime" from Microsoft only when it is missing. /DSelfContained=1 with the self-contained publish folder builds
; the big offline setup instead (no runtime step). For tests: /DRuntimeMajor=99. pretends the runtime is missing, /DRuntimeDryRun=1
; downloads and checks the signature but does not run the runtime setup, /DRuntimeUrl="..." changes the download address.
#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
#ifndef OutDir
  #define OutDir "..\installer-out"
#endif
#ifndef RuntimeMajor
  #define RuntimeMajor "10."
#endif
#ifndef RuntimeUrl
  ; Microsoft's own short link: always the latest 10.0 Windows Desktop Runtime installer for x64.
  #define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
#endif

#ifndef DockhavenAppId
  #define DockhavenAppId "6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10"
  #define DockhavenGroup "Dockhaven"
  #define DockhavenShellId "Dockhaven"
#else
  ; A test AppId also needs a different shortcut group. /NOICONS leaves required shortcuts in place.
  #define DockhavenGroup "Dockhaven QA " + DockhavenAppId
  #define DockhavenShellId "Dockhaven.QA." + DockhavenAppId
#endif
#define UninstallKeyPath "Software\Microsoft\Windows\CurrentVersion\Uninstall\{" + DockhavenAppId + "}_is1"
#pragma message "Uninstall key: " + UninstallKeyPath

[Setup]
AppId={{{#DockhavenAppId}}
AppName=Dockhaven
AppVersion={#AppVersion}
AppVerName=Dockhaven {#AppVersion}
AppPublisher=Abbas Abdulkareem
AppCopyright=Copyright (c) 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder
DefaultDirName={code:InstallDefaultDir}
UsePreviousAppDir=no
DefaultGroupName={#DockhavenGroup}
DisableProgramGroupPage=yes
; Default: installs for the current user, no administrator prompt (UAC). The setup offers "all users" (shows UAC) on its own
; first dialog, and /ALLUSERS or /CURRENTUSER choose it for silent runs. Settings and start at sign-in stay per user either way.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
LicenseFile=..\LICENSE
SetupIconFile=..\Assets\Dockhaven.ico
; Harbor D artwork (regenerate with tools/make_installer_art.py): welcome/finish panel and the small header logo, one file per display scale.
WizardImageFile=art\wizard-100.bmp,art\wizard-125.bmp,art\wizard-150.bmp,art\wizard-200.bmp
WizardSmallImageFile=art\small-100.bmp,art\small-125.bmp,art\small-150.bmp,art\small-200.bmp
UninstallDisplayIcon={app}\Dockhaven.exe
OutputDir={#OutDir}
OutputBaseFilename=Dockhaven-Setup-{#AppVersion}
Compression=lzma2/ultra
SolidCompression=yes
WizardStyle=modern
Uninstallable=not IsPortable
CreateUninstallRegKey=not IsPortable
; Always show the folder page: Portable must never silently reuse the installed folder.
DisableWelcomePage=no
DisableDirPage=no
CloseApplications=yes
CloseApplicationsFilter=Dockhaven.exe
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; Check: not IsPortable
Name: "startup"; Description: "Start Dockhaven when I sign in to Windows"; GroupDescription: "Startup:"; Check: UsePerUserTasks
Name: "replacetaskbar"; Description: "Replace the Windows taskbar when Dockhaven runs"; Check: ShowReplaceTaskbarTask

[Files]
Source: "art\edition-banner.bmp"; Flags: dontcopy
Source: "{#SourceDir}\Dockhaven.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Dockhaven Recovery.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "taskbar-defaults.json"; DestDir: "{localappdata}\Dockhaven"; DestName: "settings.json"; Flags: onlyifdoesntexist uninsneveruninstall; Tasks: replacetaskbar

[Icons]
Name: "{group}\Dockhaven"; Filename: "{app}\Dockhaven.exe"; IconFilename: "{app}\Dockhaven.exe"; AppUserModelID: "{#DockhavenShellId}"; Check: not IsPortable
Name: "{group}\Dockhaven Recovery (restore the Windows taskbar)"; Filename: "{app}\Dockhaven Recovery.exe"; IconFilename: "{app}\Dockhaven Recovery.exe"; Check: not IsPortable
Name: "{group}\Uninstall Dockhaven"; Filename: "{uninstallexe}"; Check: not IsPortable
Name: "{autodesktop}\Dockhaven"; Filename: "{app}\Dockhaven.exe"; IconFilename: "{app}\Dockhaven.exe"; AppUserModelID: "{#DockhavenShellId}"; Tasks: desktopicon

[Run]
Filename: "{app}\Dockhaven.exe"; Description: "{cm:LaunchProgram,Dockhaven}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Dockhaven.exe"; Parameters: "--restart"; Flags: nowait skipifnotsilent runasoriginaluser; Check: IsDockhavenUpdate

[CustomMessages]
SetupFolderOtherScope=This folder belongs to Dockhaven's other install scope. Choose a different folder or use the existing install scope to upgrade.
SetupFolderUntrusted=Windows blocked access through a redirect in this path. Choose the actual destination folder.
SetupFolderInstalled=This folder already contains an installed copy of Dockhaven. Choose another folder for Portable.
SetupSecondCopy=Dockhaven is already installed under a different scope. Continuing creates a second copy. To upgrade the existing copy, choose No and run Setup again without forcing an install scope. Continue?
SetupSecondCopyDeclined=Setup canceled. Run Setup again without forcing an install scope to upgrade the existing copy.
SetupPerUserSkipped=Setup cannot verify that it is running as the signed-in user. Set startup and taskbar preferences in Dockhaven Settings after signing in.
SetupUpdateHandoffFailed=Setup could not wait for Dockhaven to close. Retry the update from Dockhaven Settings.
RuntimeReady=The .NET 10 Desktop Runtime (from Microsoft, about 60 MB) is missing. Setup will download and install it first; Windows will ask for administrator approval.
RuntimeDownloadTitle=Downloading the .NET 10 Desktop Runtime
RuntimeDownloadHint=Dockhaven needs Microsoft's free .NET 10 Desktop Runtime. It is downloaded from Microsoft and checked before it is installed.
RuntimeOffline=Dockhaven needs the .NET 10 Desktop Runtime and Setup could not download it (is this PC offline?). Connect to the internet and run Setup again, or install the runtime from https://dotnet.microsoft.com/download/dotnet/10.0 (Desktop Runtime, x64) and then run Setup again.
RuntimeBadSignature=The downloaded .NET runtime file is not signed by Microsoft, so Setup did not run it. Nothing was installed. Try again later, or install the runtime from https://dotnet.microsoft.com/download/dotnet/10.0.
RuntimeFailed=The .NET 10 Desktop Runtime setup did not finish (code %1). Dockhaven was not installed. Install the runtime from https://dotnet.microsoft.com/download/dotnet/10.0 (Desktop Runtime, x64) and run Setup again.

[UninstallRun]
; Puts the Windows taskbar back before the files are removed.
Filename: "{app}\Dockhaven Recovery.exe"; Parameters: "--restore-taskbar"; Flags: runhidden skipifdoesntexist; RunOnceId: "RestoreTaskbar"

[Code]
const
  UninstallKey = '{#UninstallKeyPath}';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovalKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

var
  OtherStartupCommand: String;
  StartupInitialized, Upgrading, StartupWasEnabled: Boolean;
  PreviousAppDir: String;
  EditionPage: TInputOptionWizardPage;
#ifndef SelfContained
  RuntimePage: TDownloadWizardPage;
#endif
  EditionBanner: TBitmapImage;
  PortableDirApplied, SecondCopyAccepted, PerUserNoteShown: Boolean;
  CanUseSignedInProfile: Boolean;
  ShellUserSid: String;

type
  TTokenUser = record
    Sid: Cardinal;
    Attributes: Cardinal;
    Buffer: array[0..67] of Byte;
  end;

function GetShellWindow(): HWND;
  external 'GetShellWindow@user32.dll stdcall';
function GetWindowThreadProcessId(Window: HWND; var ProcessId: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenProcess(Access: Cardinal; Inherit: Boolean; ProcessId: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function GetCurrentProcess(): THandle;
  external 'GetCurrentProcess@kernel32.dll stdcall';
function OpenProcessToken(Process: THandle; Access: Cardinal; var Token: THandle): Boolean;
  external 'OpenProcessToken@advapi32.dll stdcall';
function GetTokenInformation(Token: THandle; InfoClass: Integer; var Info: TTokenUser;
  InfoSize: Cardinal; var Required: Cardinal): Boolean;
  external 'GetTokenInformation@advapi32.dll stdcall';
function ConvertSidToStringSid(Sid: Cardinal; var Text: Cardinal): Boolean;
  external 'ConvertSidToStringSidW@advapi32.dll stdcall';
function CopySidText(Buffer: String; Text: Cardinal; MaxLength: Integer): Cardinal;
  external 'lstrcpynW@kernel32.dll stdcall';
function LocalFree(Memory: Cardinal): Cardinal;
  external 'LocalFree@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function CreateFile(Name: String; Access, Share: Cardinal; Security: Cardinal;
  Creation, Flags: Cardinal; Template: THandle): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function GetFinalPathNameByHandle(FileHandle: THandle; Buffer: String; Size, Flags: Cardinal): Cardinal;
  external 'GetFinalPathNameByHandleW@kernel32.dll stdcall';
function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Handle: THandle): Boolean;
  external 'SetEvent@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';

function ProcessUserSid(Process: THandle): String;
var
  Token: THandle;
  Info: TTokenUser;
  Required, Text: Cardinal;
  Buffer: String;
begin
  Result := '';
  if not OpenProcessToken(Process, $0008, Token) then exit; { TOKEN_QUERY }
  try
    if not GetTokenInformation(Token, 1, Info, SizeOf(Info), Required) then exit; { TokenUser }
    if not ConvertSidToStringSid(Info.Sid, Text) then exit;
    try
      SetLength(Buffer, 184);
      CopySidText(Buffer, Text, Length(Buffer));
      Result := Copy(Buffer, 1, Pos(#0, Buffer) - 1);
    finally
      LocalFree(Text);
    end;
  finally
    CloseHandle(Token);
  end;
end;

procedure FindSignedInProfile();
var
  Shell: HWND;
  ProcessId: Cardinal;
  Process: THandle;
begin
  CanUseSignedInProfile := not IsAdminLoggedOn;
  Shell := GetShellWindow();
  if (Shell = 0) or (GetWindowThreadProcessId(Shell, ProcessId) = 0) then exit;
  Process := OpenProcess($1000, False, ProcessId); { PROCESS_QUERY_LIMITED_INFORMATION }
  if Process = 0 then exit;
  try
    ShellUserSid := ProcessUserSid(Process);
    CanUseSignedInProfile := (ShellUserSid <> '') and (ShellUserSid = ProcessUserSid(GetCurrentProcess()));
  finally
    CloseHandle(Process);
  end;
end;

function ExistingInstallLocation(var Dir: String): Boolean;
begin
  Result := RegQueryStringValue(HKA, UninstallKey, 'InstallLocation', Dir) and (Dir <> '');
end;

function OtherInstallLocation(var Dir: String): Boolean;
begin
  if not IsAdminInstallMode then
    Result := RegQueryStringValue(HKLM, UninstallKey, 'InstallLocation', Dir) and (Dir <> '')
  else if (ShellUserSid <> '') and not CanUseSignedInProfile then
    Result := (RegQueryStringValue(HKU, ShellUserSid + '\' + UninstallKey, 'InstallLocation', Dir) and (Dir <> '')) or
      (RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Dir) and (Dir <> ''))
  else
    Result := RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Dir) and (Dir <> '');
end;

function CanonicalDirectory(Dir: String): String;
var
  Handle: THandle;
  Buffer: String;
  Count: Cardinal;
begin
  Result := RemoveBackslashUnlessRoot(ExpandFileName(Dir));
  { Resolve aliases such as a junction or an 8.3 path before comparing an existing folder. }
  Handle := CreateFile(Result, 0, 7, 0, 3, $02000000, 0); { OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS }
  if Handle = THandle(-1) then begin
    if DLLGetLastError = 448 then Result := ''; { RedirectionGuard blocked an untrusted mount point. }
    exit;
  end;
  try
    SetLength(Buffer, 32768);
    Count := GetFinalPathNameByHandle(Handle, Buffer, Length(Buffer), 0);
    if (Count > 0) and (Count < Length(Buffer)) then
      Result := RemoveBackslashUnlessRoot(Copy(Buffer, 1, Count));
  finally
    CloseHandle(Handle);
  end;
end;

{ True when the portable edition is chosen (first page, or /PORTABLE=1 for silent runs). }
function IsPortable(): Boolean;
begin
  if ExpandConstant('{param:PORTABLE|0}') = '1' then Result := True
  else if EditionPage = nil then Result := False
  else Result := EditionPage.Values[1];
end;

function PortableDefaultDir(): String;
begin
  Result := ExpandConstant('{%USERPROFILE}\{#DockhavenGroup} Portable');
end;

function InstallDefaultDir(Param: String): String;
var
  Previous: String;
begin
  { The folder of an existing installation (upgrade), otherwise the normal program folder. }
  if ExistingInstallLocation(Previous) then
    Result := RemoveBackslashUnlessRoot(Previous)
  else
    Result := ExpandConstant('{autopf}\{#DockhavenGroup}');
end;

procedure InitializeWizard();
begin
  FindSignedInProfile();
#ifndef SelfContained
  RuntimePage := CreateDownloadPage(CustomMessage('RuntimeDownloadTitle'), CustomMessage('RuntimeDownloadHint'), nil);
#endif
  EditionPage := CreateInputOptionPage(wpWelcome, 'Choose an edition',
    'Install Dockhaven, or just copy it to a folder?',
    'Both editions are the same program. Your settings are kept in your user profile either way.',
    True, False);
  EditionPage.Add('Install (recommended): Start menu entries, an uninstaller, optional startup and in-app updates');
  EditionPage.Add('Portable: only copies the program files to a folder you choose. No registry changes, no shortcuts, no uninstaller');
  EditionPage.Values[0] := True;
  { Banner with the Harbor D and the dock, above the two choices. }
  ExtractTemporaryFile('edition-banner.bmp');
  EditionBanner := TBitmapImage.Create(WizardForm);
  EditionBanner.Parent := EditionPage.Surface;
  EditionBanner.Bitmap.LoadFromFile(ExpandConstant('{tmp}\edition-banner.bmp'));
  EditionBanner.Stretch := True;
  EditionBanner.Left := 0;
  EditionBanner.Top := ScaleY(6);
  EditionBanner.Width := EditionPage.SurfaceWidth;
  EditionBanner.Height := (EditionPage.SurfaceWidth * 96) div 497;
  EditionPage.CheckListBox.Top := EditionBanner.Top + EditionBanner.Height + ScaleY(10);
  EditionPage.CheckListBox.Height := EditionPage.SurfaceHeight - EditionPage.CheckListBox.Top;
  { A silent portable run without /DIR= must not reuse the installed folder. }
  if (ExpandConstant('{param:PORTABLE|0}') = '1') and (ExpandConstant('{param:DIR|}') = '') then
    WizardForm.DirEdit.Text := PortableDefaultDir();
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  { The edition page is not needed when the edition was passed on the command line. }
  Result := (EditionPage <> nil) and (PageID = EditionPage.ID) and (ExpandConstant('{param:PORTABLE|}') <> '');
  { Portable copies have no Start menu group. }
  if PageID = wpSelectProgramGroup then Result := True;
end;

function IsDockhavenUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:DOCKHAVENUPDATE|0}') = '1';
end;

function HasNoDockhavenSettings(): Boolean;
begin
  Result := not FileExists(ExpandConstant('{localappdata}\Dockhaven\settings.json'));
end;

function UsePerUserTasks(): Boolean;
begin
  Result := CanUseSignedInProfile and not IsPortable();
end;

function ShowReplaceTaskbarTask(): Boolean;
begin
  Result := UsePerUserTasks() and HasNoDockhavenSettings();
end;

function WaitForDockhavenExit(Id: String): Boolean;
var
  Prefix: String;
  Ready, Proceed, Cancel: THandle;
  Attempt: Integer;
begin
  Result := False;
  Prefix := 'Local\Dockhaven.Update.Setup';
  Ready := OpenEvent(2, False, Prefix + 'Ready.' + Id); { EVENT_MODIFY_STATE }
  Proceed := OpenEvent($100000, False, Prefix + 'Proceed.' + Id); { SYNCHRONIZE }
  Cancel := OpenEvent($100000, False, Prefix + 'Cancel.' + Id);
  try
    if (Ready = 0) or (Proceed = 0) or (Cancel = 0) or not SetEvent(Ready) then exit;
    for Attempt := 1 to 1800 do begin
      if WaitForSingleObject(Cancel, 0) <> 258 then exit; { WAIT_TIMEOUT }
      if WaitForSingleObject(Proceed, 100) = 0 then begin
        Result := True;
        exit;
      end;
    end;
  finally
    if Ready <> 0 then CloseHandle(Ready);
    if Proceed <> 0 then CloseHandle(Proceed);
    if Cancel <> 0 then CloseHandle(Cancel);
  end;
end;

#ifndef SelfContained
{ ---- .NET 10 Desktop Runtime: installed only when it is missing ---- }

{ True when a folder ...\shared\Microsoft.WindowsDesktop.App\<major>* exists under the given .NET folder. }
function DesktopRuntimeFolderHas(Root: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if Root = '' then exit;
  if FindFirst(AddBackslash(Root) + 'shared\Microsoft.WindowsDesktop.App\{#RuntimeMajor}*', Found) then
    try
      Result := True;
    finally
      FindClose(Found);
    end;
end;

function DesktopRuntimeInstalled(): Boolean;
var
  Names: TArrayOfString;
  Root: String;
  I: Integer;
begin
  Result := False;
  { Where the .NET host looks: the folder Windows has on record, else the default one; DOTNET_ROOT counts too. }
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) then Root := '';
  if DesktopRuntimeFolderHas(Root) or DesktopRuntimeFolderHas(ExpandConstant('{commonpf64}\dotnet')) or
     DesktopRuntimeFolderHas(GetEnv('DOTNET_ROOT')) then begin
    Result := True;
    exit;
  end;
  { Every installed shared runtime is also a value named after its version (for example 10.0.16). }
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, Length('{#RuntimeMajor}')) = '{#RuntimeMajor}' then begin
        Result := True;
        exit;
      end;
end;

function RuntimeFile(): String;
begin
  Result := ExpandConstant('{tmp}\windowsdesktop-runtime-win-x64.exe');
end;

{ True only when the file carries a valid Authenticode signature whose owner is Microsoft Corporation. }
function RuntimeSignedByMicrosoft(): Boolean;
var
  Code: Integer;
  Script: String;
begin
  Script := '$s = Get-AuthenticodeSignature -LiteralPath ''' + RuntimeFile() + '''; ' +
    'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate.Subject -match ''O=Microsoft Corporation'') { exit 0 } else { exit 1 }';
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' + Script + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

{ The download page's next button. The silent route downloads in PrepareToInstall instead. }
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or DesktopRuntimeInstalled() or FileExists(RuntimeFile()) then exit;
  RuntimePage.Clear;
  RuntimePage.Add('{#RuntimeUrl}', 'windowsdesktop-runtime-win-x64.exe', '');
  RuntimePage.Show;
  try
    try
      RuntimePage.Download;
    except
      if RuntimePage.AbortedByUser then Log('Runtime download canceled.') else SuppressibleMsgBox(CustomMessage('RuntimeOffline'), mbError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    RuntimePage.Hide;
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := '';
  if MemoDirInfo <> '' then Result := Result + MemoDirInfo + NewLine + NewLine;
  if MemoGroupInfo <> '' then Result := Result + MemoGroupInfo + NewLine + NewLine;
  if MemoTasksInfo <> '' then Result := Result + MemoTasksInfo + NewLine + NewLine;
  if not DesktopRuntimeInstalled() then Result := Result + CustomMessage('RuntimeReady');
end;

function EnsureRuntime(): String;
var
  Code: Integer;
begin
  Result := '';
  if DesktopRuntimeInstalled() then exit;
  if not FileExists(RuntimeFile()) then begin
    try
      DownloadTemporaryFile('{#RuntimeUrl}', 'windowsdesktop-runtime-win-x64.exe', '', nil);
    except
      Log('Runtime download failed: ' + GetExceptionMessage);
      Result := CustomMessage('RuntimeOffline');
      exit;
    end;
  end;
  if not RuntimeSignedByMicrosoft() then begin
    Result := CustomMessage('RuntimeBadSignature');
    exit;
  end;
#ifdef RuntimeDryRun
  Log('Runtime dry run: signature is Microsoft, setup not run.');
  exit;
#endif
  { The runtime installs for every user, so Windows asks for administrator approval here. }
  if not ShellExec('runas', RuntimeFile(), '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  { 0 done, 3010 done (restart suggested), 1638 a newer one is already there. }
  if not ((Code = 0) or (Code = 3010) or (Code = 1638)) then begin
    Result := FmtMessage(CustomMessage('RuntimeFailed'), [IntToStr(Code)]);
    exit;
  end;
  if not DesktopRuntimeInstalled() then Result := FmtMessage(CustomMessage('RuntimeFailed'), ['not found afterwards']);
end;
#endif

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CurrentDir, OtherDir, Destination, Handoff: String;
  HasCurrent, HasOther: Boolean;
begin
  Result := '';
#ifndef SelfContained
  Result := EnsureRuntime();
  if Result <> '' then exit;
#endif
  Destination := CanonicalDirectory(ExpandConstant('{app}'));
  if Destination = '' then begin
    Result := CustomMessage('SetupFolderUntrusted');
    exit;
  end;
  HasCurrent := ExistingInstallLocation(CurrentDir);
  HasOther := OtherInstallLocation(OtherDir);
  if (HasOther and (CompareText(Destination, CanonicalDirectory(OtherDir)) = 0)) or
    (IsAdminInstallMode and not CanUseSignedInProfile and
     RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', OtherDir) and (OtherDir <> '') and
     (CompareText(Destination, CanonicalDirectory(OtherDir)) = 0)) then begin
    Result := CustomMessage('SetupFolderOtherScope');
    exit;
  end;
  if IsPortable() then begin
    if HasCurrent and (CompareText(Destination, CanonicalDirectory(CurrentDir)) = 0) then
      Result := CustomMessage('SetupFolderInstalled');
    exit;
  end;

  if HasOther and not HasCurrent and not SecondCopyAccepted then begin
    Log(CustomMessage('SetupSecondCopy'));
    if SuppressibleMsgBox(CustomMessage('SetupSecondCopy'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then begin
      Result := CustomMessage('SetupSecondCopyDeclined');
      exit;
    end;
    SecondCopyAccepted := True;
  end;

  if not CanUseSignedInProfile and not IsDockhavenUpdate() and not PerUserNoteShown then begin
    PerUserNoteShown := True;
    Log(CustomMessage('SetupPerUserSkipped'));
    SuppressibleMsgBox(CustomMessage('SetupPerUserSkipped'), mbInformation, MB_OK, IDOK);
  end;
  Handoff := ExpandConstant('{param:DOCKHAVENHANDOFF|}');
  if (Handoff <> '') and IsDockhavenUpdate() and not WaitForDockhavenExit(Handoff) then
    Result := CustomMessage('SetupUpdateHandoffFailed');
end;

function StartupCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\Dockhaven.exe') + '"';
end;

function IsThisStartup(Command: String): Boolean;
begin
  Result := (CompareText(Command, StartupCommand()) = 0) or
            (CompareText(Command, StartupCommand() + ' --startup') = 0);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Command, PreviousCommand, Tasks: String;
  Approval: AnsiString;
begin
  if (CurPageID = wpSelectDir) and (ExpandConstant('{param:DIR|}') = '') then begin
    if IsPortable() and not PortableDirApplied then begin
      PortableDirApplied := True;
      WizardForm.DirEdit.Text := PortableDefaultDir();
    end else if (not IsPortable()) and PortableDirApplied then begin
      { The user went back and chose Install: put the normal folder back. }
      PortableDirApplied := False;
      WizardForm.DirEdit.Text := InstallDefaultDir('');
    end;
  end;
  if (CurPageID <> wpSelectTasks) or StartupInitialized or not UsePerUserTasks() then exit;
  StartupInitialized := True;
  Upgrading := ExistingInstallLocation(PreviousAppDir);
  if not Upgrading then exit;
  PreviousCommand := '"' + AddBackslash(PreviousAppDir) + 'Dockhaven.exe"';
  StartupWasEnabled := RegQueryStringValue(HKCU, RunKey, '{#DockhavenShellId}', Command) and
    ((CompareText(Command, PreviousCommand) = 0) or (CompareText(Command, PreviousCommand + ' --startup') = 0));
  if RegQueryBinaryValue(HKCU, ApprovalKey, '{#DockhavenShellId}', Approval) and (Length(Approval) > 0) then
    StartupWasEnabled := StartupWasEnabled and ((Ord(Approval[1]) and 1) = 0);

  { Explicit unattended task selections take precedence over the live default. }
  Tasks := ',' + Lowercase(ExpandConstant('{param:MERGETASKS|}')) + ',';
  if (ExpandConstant('{param:TASKS|<unset>}') <> '<unset>') or
     (ExpandConstant('{param:LOADINF|}') <> '') or (Pos(',startup,', Tasks) > 0) or
     (Pos(',!startup,', Tasks) > 0) then exit;
  if StartupWasEnabled then WizardSelectTasks('startup')
  else WizardSelectTasks('!startup');
end;

procedure RemoveThisStartup();
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, RunKey, '{#DockhavenShellId}', Command) and IsThisStartup(Command) then
    RegDeleteValue(HKCU, RunKey, '{#DockhavenShellId}');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep <> ssPostInstall) or IsDockhavenUpdate() or not UsePerUserTasks() then exit;
  if Upgrading and (StartupWasEnabled = WizardIsTaskSelected('startup')) and
     (not StartupWasEnabled or (CompareText(RemoveBackslashUnlessRoot(PreviousAppDir), ExpandConstant('{app}')) = 0)) then exit;
  if WizardIsTaskSelected('startup') then begin
    if RegWriteStringValue(HKCU, RunKey, '{#DockhavenShellId}', StartupCommand()) then
      RegDeleteValue(HKCU, ApprovalKey, '{#DockhavenShellId}');
  end else
    RemoveThisStartup();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then begin
    FindSignedInProfile();
    if not CanUseSignedInProfile then begin
      { Another account is signed in: remove this app's startup entry from that user's loaded hive. }
      if (ShellUserSid <> '') and RegQueryStringValue(HKU, ShellUserSid + '' + RunKey, '{#DockhavenShellId}', Command) and
         IsThisStartup(Command) then
        RegDeleteValue(HKU, ShellUserSid + '' + RunKey, '{#DockhavenShellId}');
      exit;
    end;
    if RegQueryStringValue(HKCU, RunKey, '{#DockhavenShellId}', Command) then begin
      if IsThisStartup(Command) then RemoveThisStartup()
      else OtherStartupCommand := Command;
    end;
  end else if (CurUninstallStep = usPostUninstall) and
    (OtherStartupCommand <> '') and not RegValueExists(HKCU, RunKey, '{#DockhavenShellId}') then
    { Upgrades can retain the old uninstaller's unconditional registry deletion. }
    RegWriteStringValue(HKCU, RunKey, '{#DockhavenShellId}', OtherStartupCommand);
end;
