; Meta Quest Tray Tool — Inno Setup script (OTT-style Setup.exe)
; Built by scripts/build-installer.ps1 after a self-contained publish.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef MyAppFileVersion
  #define MyAppFileVersion "1.0.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif

; scripts/build-installer.ps1 passes an absolute, per-channel output folder and a "What's new" page generated for
; exactly this version (scripts/New-ReleaseNotes.ps1). The defaults below are for running ISCC by hand.
#ifndef SetupOutputDir
  #define SetupOutputDir "..\dist"
#endif

#ifndef WhatsNewFile
  #define WhatsNewFile "..\installer\WHATSNEW.txt"
#endif

; Release channel of this build: Stable, Beta or Experimental (scripts/build-installer.ps1 passes it from the version).
#ifndef MyAppChannel
  #define MyAppChannel "Stable"
#endif

; Set by scripts/build-installer.ps1 for every build that is not an official release (no -OfficialRelease):
; the Setup file name gets "-dev" and the displayed name says "development build", so it cannot pass for a
; published installer.
#ifdef MyAppPrivateLabel
  #define MyAppOutputSuffix "-" + MyAppPrivateLabel
  #define MyAppBuildLabel " (Private owner testing)"
  #define MyAppProductTextSuffix "+" + MyAppPrivateLabel
#elif defined(MyAppDevelopmentBuild)
  #define MyAppOutputSuffix "-dev"
  #define MyAppBuildLabel " (development build)"
  #define MyAppProductTextSuffix "+dev"
#else
  #define MyAppOutputSuffix ""
  #define MyAppBuildLabel ""
  #define MyAppProductTextSuffix ""
#endif

#if MyAppChannel != "Stable" && MyAppChannel != "Beta" && MyAppChannel != "Experimental"
  #error MyAppChannel must be Stable, Beta or Experimental
#endif

; Every channel is named in Setup's title and pages: "Meta Quest Tray Tool 1.3.0-beta.1 (Beta)". All channels share
; one AppId, one install folder and one uninstall entry, so a channel change is an ordinary upgrade, not a second app.
#define MyAppChannelLabel " (" + MyAppChannel + ")"

#define MyAppName "Meta Quest Tray Tool"
#define MyAppPublisher "Eliminater74"
#define MyAppExeName "MetaQuestTrayTool.exe"
#define MyAppUrl "https://github.com/Eliminater74/MetaQuestTrayTool"
#define MyAppId "{{A7C3E91F-4B2D-4F8A-9E15-6D0C2B8A1F44}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}{#MyAppChannelLabel}{#MyAppBuildLabel}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppUrl}
AppSupportURL={#MyAppUrl}
AppUpdatesURL={#MyAppUrl}
DefaultDirName={autopf}\{#MyAppName}
UsePreviousAppDir=yes
; The old uninstall log can contain a recursive delete of {app}. Do not keep that rule on an in-place upgrade.
UninstallLogMode=overwrite
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\installer\LICENSE.txt
; "What's new" for this exact version, with the prerelease or development-build notice first (see what's new before install).
InfoBeforeFile={#WhatsNewFile}
OutputDir={#SetupOutputDir}
OutputBaseFilename=MetaQuestTrayTool-Setup-{#MyAppVersion}{#MyAppOutputSuffix}
SetupIconFile=..\src\MetaQuestTrayTool\Resources\Icons\App.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0
; Let the tray exit normally so it can restore settings and close its authenticated companions.
AppMutex=Global\MetaQuestTrayTool.SingleInstance
CloseApplications=yes
; The companion keeps MetaQuestTrayTool.Overlay.exe locked while SteamVR is open.
; adb.exe is closed in [Code] first; listing it here is a backstop for a server started in between.
CloseApplicationsFilter=MetaQuestTrayTool.exe,MetaQuestTrayTool.Overlay.exe,MetaQuestTrayTool.Recovery.exe,adb.exe
RestartApplications=no
AllowNoIcons=yes
VersionInfoVersion={#MyAppFileVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppFileVersion}
; Text form keeps the prerelease label (1.3.0-beta.1, or 1.3.0-beta.1+dev for a development build), like the
; executables' product version; the numeric fields above cannot hold it. Windows cuts this string at 50 characters,
; so the channel name is shown in AppVerName instead.
VersionInfoProductTextVersion={#MyAppVersion}{#MyAppProductTextSuffix}
VersionInfoCopyright=Copyright (C) Eliminater74

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startmenuicon"; Description: "Create a Start Menu shortcut"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
; Self-contained publish folder (includes .NET runtime + bundled ADB platform-tools)
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs uninsrestartdelete

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Comment: "Quest Link / SteamVR tray settings"; Tasks: startmenuicon
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
#ifdef MyAppPrivateLabel
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent runasoriginaluser unchecked
#else
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent runasoriginaluser
#endif

[Code]
// SEC-013: "Install for me only" puts the program in a folder this Windows account can change, so the tray never runs
// as Administrator from there (it refuses elevation and the elevated logon task itself). Say so before installing.
procedure InitializeWizard();
begin
  if not IsAdminInstallMode then
    CreateOutputMsgPage(wpInfoBefore,
      'Installing for this account only',
      'Administrator features need the all-users installation.',
      'You chose to install Meta Quest Tray Tool for your account only. It goes into a folder your account can change,' + #13#10 +
      'so the tray will run without Administrator rights: it will not ask for Administrator at start and will not' + #13#10 +
      'create the elevated logon task. Everything that needs no Administrator rights works as usual.' + #13#10#13#10 +
      'Not available in this installation: switching the OpenXR runtime, starting, stopping or restarting OVRService,' + #13#10 +
      'its startup type, PreventDashLaunch, and changes from unelevated clients through the privileged bridge.' + #13#10#13#10 +
      'To use them, install for all users instead (the default, in Program Files). If an installation for this account' + #13#10 +
      'already exists, uninstall it first; your settings and profiles in %AppData%\MetaQuestTrayTool are kept.');
end;

procedure RemoveOwnedStartupEntries();
var
  ExePath, RunCommand: String;
  Scheduler, RootFolder, Task, Actions, Action: Variant;
begin
  ExePath := ExpandConstant('{app}\{#MyAppExeName}');
  if RegQueryStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run',
       'MetaQuestTrayTool', RunCommand) then
  begin
    if (CompareText(Trim(RunCommand), ExePath) = 0) or
       (CompareText(Trim(RunCommand), '"' + ExePath + '"') = 0) then
      RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'MetaQuestTrayTool');
  end;

  try
    Scheduler := CreateOleObject('Schedule.Service');
    Scheduler.Connect();
    RootFolder := Scheduler.GetFolder('\');
    Task := RootFolder.GetTask('MetaQuestTrayTool');
    Actions := Task.Definition.Actions;
    if Actions.Count = 1 then
    begin
      Action := Actions.Item(1);
      // Only an executable action exposes Path. Other actions fall through the exception handler.
      if CompareText(Action.Path, ExePath) = 0 then
        RootFolder.DeleteTask('MetaQuestTrayTool', 0);
    end;
  except
    Log('Could not read or remove the matching Meta Quest Tray Tool startup task: ' + GetExceptionMessage);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RemoveOwnedStartupEntries();
end;
