; Dockhaven Setup: installs the app (self-contained single file, no .NET runtime step), Start menu entries and an uninstaller.
; There is only this setup (no portable or framework-dependent edition). Needs Inno Setup 6.6 or newer (light/dark wizard).
; Build: dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o <publish folder>, then
;   ISCC.exe /DAppVersion=1.2.0 "/DSourceDir=<publish folder>" "/DOutDir=<output folder>" installer\Dockhaven.iss
; Use absolute paths (a shell may rewrite a leading slash). Wizard art comes from tools/make_installer_art.py.
; Silent switches the updater and winget rely on: /VERYSILENT /SUPPRESSMSGBOXES /NORESTART, /CURRENTUSER or /ALLUSERS, /DIR=.
; The file is UTF-8 with a byte order mark so the Turkish and Arabic texts below survive.
#if Ver < 0x06060000
  #error Dockhaven Setup needs Inno Setup 6.6 or newer (WizardStyle=modern dynamic). Install the latest from https://jrsoftware.org/isdl.php
#endif
#ifndef AppVersion
  #define AppVersion "1.2.1"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
#ifndef OutDir
  #define OutDir "..\installer-out"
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
#define RepoUrl "https://github.com/tigrisloop/dockhaven"
#pragma message "Uninstall key: " + UninstallKeyPath

[Setup]
AppId={{{#DockhavenAppId}}
AppName=Dockhaven
AppVersion={#AppVersion}
AppVerName=Dockhaven {#AppVersion}
AppPublisher=Abbas Abdulkareem
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
AppCopyright=Copyright (c) 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}
VersionInfoProductName=Dockhaven
VersionInfoCompany=Abbas Abdulkareem
VersionInfoDescription=Dockhaven Setup
VersionInfoCopyright=Copyright (c) 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder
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
UninstallDisplayIcon={app}\Dockhaven.exe
; Modern wizard that follows the Windows light or dark mode. Harbor D art: one file per display scale (tools/make_installer_art.py).
WizardStyle=modern dynamic
WizardImageFile=art\wizard-light-100.png,art\wizard-light-125.png,art\wizard-light-150.png,art\wizard-light-200.png
WizardImageFileDynamicDark=art\wizard-dark-100.png,art\wizard-dark-125.png,art\wizard-dark-150.png,art\wizard-dark-200.png
WizardSmallImageFile=art\small-100.png,art\small-125.png,art\small-150.png,art\small-200.png
OutputDir={#OutDir}
OutputBaseFilename=Dockhaven-Setup-{#AppVersion}
Compression=lzma2/ultra
SolidCompression=yes
DisableWelcomePage=no
DisableDirPage=no
; Ask for the language only when none of the languages below matches the Windows display language.
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
CloseApplications=yes
CloseApplicationsFilter=Dockhaven.exe
RestartApplications=no

; The app's own languages that Inno Setup ships. The others show English. Arabic is right to left.
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"
Name: "bg"; MessagesFile: "compiler:Languages\Bulgarian.isl"
Name: "cs"; MessagesFile: "compiler:Languages\Czech.isl"
Name: "da"; MessagesFile: "compiler:Languages\Danish.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "fi"; MessagesFile: "compiler:Languages\Finnish.isl"
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "nb"; MessagesFile: "compiler:Languages\Norwegian.isl"
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "sk"; MessagesFile: "compiler:Languages\Slovak.isl"
Name: "sl"; MessagesFile: "compiler:Languages\Slovenian.isl"
Name: "sv"; MessagesFile: "compiler:Languages\Swedish.isl"
Name: "ta"; MessagesFile: "compiler:Languages\Tamil.isl"
Name: "th"; MessagesFile: "compiler:Languages\Thai.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "{cm:TaskStartup}"; GroupDescription: "{cm:TaskGroupStartup}"; Check: UsePerUserTasks
Name: "replacetaskbar"; Description: "{cm:TaskReplaceTaskbar}"; Check: ShowReplaceTaskbarTask

[Files]
Source: "{#SourceDir}\Dockhaven.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Dockhaven Recovery.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\dockhaven-shell.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\GOLDENGATE-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "taskbar-defaults.json"; DestDir: "{localappdata}\Dockhaven"; DestName: "settings.json"; Flags: onlyifdoesntexist uninsneveruninstall; Tasks: replacetaskbar

[Icons]
Name: "{group}\Dockhaven"; Filename: "{app}\Dockhaven.exe"; IconFilename: "{app}\Dockhaven.exe"; AppUserModelID: "{#DockhavenShellId}"
Name: "{group}\Dockhaven Recovery (restore the Windows taskbar)"; Filename: "{app}\Dockhaven Recovery.exe"; IconFilename: "{app}\Dockhaven Recovery.exe"
Name: "{group}\Uninstall Dockhaven"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Dockhaven"; Filename: "{app}\Dockhaven.exe"; IconFilename: "{app}\Dockhaven.exe"; AppUserModelID: "{#DockhavenShellId}"; Tasks: desktopicon

[Run]
Filename: "{app}\Dockhaven.exe"; Description: "{cm:LaunchProgram,Dockhaven}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Dockhaven.exe"; Parameters: "--restart"; Flags: nowait skipifnotsilent runasoriginaluser; Check: IsDockhavenUpdate

; Welcome and finish pages for the three languages the app writes by hand; the other languages keep Inno Setup's own wording.
[Messages]
en.WelcomeLabel2=This will install [name/ver] on your computer.%n%nDockhaven is a frosted-glass dock, widget bar and Start launcher. It can replace the Windows taskbar or run beside it, and Dockhaven Recovery puts the Windows taskbar back at any time.%n%nYour Dockhaven settings are kept when you update or reinstall.
en.FinishedLabel=Dockhaven is installed. Start it with the box below, or later from the Start menu.%n%nIf the Windows taskbar ever stays hidden, run "Dockhaven Recovery" from the Start menu.
en.FinishedLabelNoIcons=Dockhaven is installed.
tr.WelcomeLabel2=Bu sihirbaz [name/ver] uygulamasını bilgisayarınıza kuracak.%n%nDockhaven buzlu cam görünümlü bir dock, widget çubuğu ve Başlat başlatıcısıdır. Windows görev çubuğunun yerine geçebilir veya yanında çalışabilir; Dockhaven Recovery ile Windows görev çubuğunu istediğiniz zaman geri getirebilirsiniz.%n%nGüncelleme veya yeniden kurulumda Dockhaven ayarlarınız korunur.
tr.FinishedLabel=Dockhaven kuruldu. Aşağıdaki kutuyla şimdi başlatın veya daha sonra Başlat menüsünden açın.%n%nWindows görev çubuğu gizli kalırsa Başlat menüsünden "Dockhaven Recovery" uygulamasını çalıştırın.
tr.FinishedLabelNoIcons=Dockhaven kuruldu.
ar.WelcomeLabel2=سيقوم هذا المعالج بتثبيت [name/ver] على جهازك.%n%nDockhaven شريط أيقونات بتأثير الزجاج المصنفر مع شريط أدوات ومشغّل «ابدأ». يمكنه استبدال شريط مهام Windows أو العمل بجانبه، ويمكنك إعادة شريط مهام Windows في أي وقت عبر Dockhaven Recovery.%n%nتبقى إعدادات Dockhaven محفوظة عند التحديث أو إعادة التثبيت.
ar.FinishedLabel=تم تثبيت Dockhaven. شغّله من الخيار أدناه، أو لاحقًا من قائمة «ابدأ».%n%nإذا بقي شريط مهام Windows مخفيًا، شغّل "Dockhaven Recovery" من قائمة «ابدأ».
ar.FinishedLabelNoIcons=تم تثبيت Dockhaven.

; The first block (no language prefix) is English and is also what every other language shows.
[CustomMessages]
TaskStartup=Start Dockhaven when I sign in to Windows
TaskGroupStartup=Startup:
TaskReplaceTaskbar=Replace the Windows taskbar when Dockhaven runs
SetupFolderOtherScope=This folder belongs to Dockhaven's other install scope. Choose a different folder or use the existing install scope to upgrade.
SetupFolderUntrusted=Windows blocked access through a redirect in this path. Choose the actual destination folder.
SetupSecondCopy=Dockhaven is already installed under a different scope. Continuing creates a second copy. To upgrade the existing copy, choose No and run Setup again without forcing an install scope. Continue?
SetupSecondCopyDeclined=Setup canceled. Run Setup again without forcing an install scope to upgrade the existing copy.
SetupPerUserSkipped=Setup cannot verify that it is running as the signed-in user. Set startup and taskbar preferences in Dockhaven Settings after signing in.
SetupUpdateHandoffFailed=Setup could not wait for Dockhaven to close. Retry the update from Dockhaven Settings.
UninstallAskData=Also delete your Dockhaven settings and data?%n%nThis removes your dock layout, widgets and preferences from this PC. Choose No to keep them for a later install.
tr.TaskStartup=Windows'ta oturum açtığımda Dockhaven'i başlat
tr.TaskGroupStartup=Başlangıç:
tr.TaskReplaceTaskbar=Dockhaven çalışırken Windows görev çubuğunu değiştir
tr.SetupFolderOtherScope=Bu klasör Dockhaven'in diğer kurulum kapsamına ait. Başka bir klasör seçin veya yükseltmek için mevcut kurulum kapsamını kullanın.
tr.SetupFolderUntrusted=Windows, bu yoldaki bir yönlendirme üzerinden erişimi engelledi. Gerçek hedef klasörü seçin.
tr.SetupSecondCopy=Dockhaven başka bir kapsamda zaten kurulu. Devam ederseniz ikinci bir kopya oluşturulur. Mevcut kopyayı yükseltmek için Hayır'ı seçin ve Kurulum'u kurulum kapsamı zorlamadan yeniden çalıştırın. Devam edilsin mi?
tr.SetupSecondCopyDeclined=Kurulum iptal edildi. Mevcut kopyayı yükseltmek için Kurulum'u kurulum kapsamı zorlamadan yeniden çalıştırın.
tr.SetupPerUserSkipped=Kurulum, oturum açmış kullanıcı olarak çalıştığını doğrulayamıyor. Oturum açtıktan sonra başlangıç ve görev çubuğu tercihlerini Dockhaven Ayarlar'dan yapın.
tr.SetupUpdateHandoffFailed=Kurulum, Dockhaven'in kapanmasını bekleyemedi. Güncellemeyi Dockhaven Ayarlar'dan yeniden deneyin.
tr.UninstallAskData=Dockhaven ayarlarınız ve verileriniz de silinsin mi?%n%nBu, dock düzeninizi, widget'larınızı ve tercihlerinizi bu bilgisayardan kaldırır. Daha sonra yeniden kurarsanız kalmaları için Hayır'ı seçin.
ar.TaskStartup=تشغيل Dockhaven عند تسجيل الدخول إلى Windows
ar.TaskGroupStartup=بدء التشغيل:
ar.TaskReplaceTaskbar=استبدال شريط مهام Windows عند تشغيل Dockhaven
ar.SetupFolderOtherScope=هذا المجلد يخص نطاق التثبيت الآخر لـ Dockhaven. اختر مجلدًا مختلفًا أو استخدم نطاق التثبيت الحالي للترقية.
ar.SetupFolderUntrusted=منع Windows الوصول عبر إعادة توجيه في هذا المسار. اختر مجلد الوجهة الفعلي.
ar.SetupSecondCopy=Dockhaven مثبّت بالفعل ضمن نطاق مختلف. المتابعة ستنشئ نسخة ثانية. لترقية النسخة الحالية اختر «لا» ثم شغّل الإعداد مجددًا دون فرض نطاق التثبيت. هل تريد المتابعة؟
ar.SetupSecondCopyDeclined=تم إلغاء الإعداد. شغّل الإعداد مجددًا دون فرض نطاق التثبيت لترقية النسخة الحالية.
ar.SetupPerUserSkipped=تعذّر على الإعداد التحقق من أنه يعمل باسم المستخدم المسجَّل دخوله. اضبط خيارات بدء التشغيل وشريط المهام من إعدادات Dockhaven بعد تسجيل الدخول.
ar.SetupUpdateHandoffFailed=تعذّر على الإعداد انتظار إغلاق Dockhaven. أعد محاولة التحديث من إعدادات Dockhaven.
ar.UninstallAskData=هل تريد حذف إعدادات Dockhaven وبياناتك أيضًا؟%n%nسيزيل هذا تخطيط الشريط والأدوات والتفضيلات من هذا الكمبيوتر. اختر «لا» للاحتفاظ بها لتثبيت لاحق.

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
  SecondCopyAccepted, PerUserNoteShown, RemoveUserData: Boolean;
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
  CanUseSignedInProfile := not IsAdmin;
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
  Result := CanUseSignedInProfile;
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CurrentDir, OtherDir, Destination, Handoff: String;
  HasCurrent, HasOther: Boolean;
begin
  Result := '';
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
    { Keep the settings unless the user says otherwise: a silent uninstall (or No) always keeps them. }
    if not UninstallSilent then
      RemoveUserData := SuppressibleMsgBox(CustomMessage('UninstallAskData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
    if RegQueryStringValue(HKCU, RunKey, '{#DockhavenShellId}', Command) then begin
      if IsThisStartup(Command) then RemoveThisStartup()
      else OtherStartupCommand := Command;
    end;
  end else if CurUninstallStep = usPostUninstall then begin
    if (OtherStartupCommand <> '') and not RegValueExists(HKCU, RunKey, '{#DockhavenShellId}') then
      { Upgrades can retain the old uninstaller's unconditional registry deletion. }
      RegWriteStringValue(HKCU, RunKey, '{#DockhavenShellId}', OtherStartupCommand);
    if RemoveUserData then
      DelTree(ExpandConstant('{localappdata}\Dockhaven'), True, True, True);
  end;
end;
