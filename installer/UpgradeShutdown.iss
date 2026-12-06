const
  UpgradeGateName = 'Global\MetaQuestTrayTool.Setup.Upgrade';
  RecoveryWorkName = 'Global\MetaQuestTrayTool.Recovery.Work';
  TrayMutexName = 'Global\MetaQuestTrayTool.SingleInstance';
  ErrorMoreData = 234;
  ErrorAlreadyExists = 183;
  ShutdownWaitMs = 90000;
  FileWaitMs = 8000;

type
  TProcessFileTime = record
    LowDateTime, HighDateTime: LongWord;
  end;
  TUniqueProcess = record
    ProcessId: LongWord;
    StartTime: TProcessFileTime;
  end;

var
  UpgradeGate: THandle;

function CreateUpgradeMutex(Attributes: LongWord; InitialOwner: Boolean; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall setuponly';
function CloseUpgradeHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall setuponly';
function UpgradeTicks(): Int64;
  external 'GetTickCount64@kernel32.dll stdcall setuponly';
function OpenUpgradeProcess(Access: LongWord; InheritHandle: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall setuponly';
function ReadProcessImage(Process: THandle; Flags: LongWord; Image: String; var Size: LongWord): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall setuponly';
function ReadProcessTimes(Process: THandle; var Created, Exited, Kernel, User: TProcessFileTime): Boolean;
  external 'GetProcessTimes@kernel32.dll stdcall setuponly';
function WaitForUpgradeProcess(Process: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall setuponly';
function ReadUpgradeExitCode(Process: THandle; var ExitCode: LongWord): Boolean;
  external 'GetExitCodeProcess@kernel32.dll stdcall setuponly';
function RmStartSession(var Session: LongWord; Flags: LongWord; Key: String): LongWord;
  external 'RmStartSession@{sys}\Rstrtmgr.dll stdcall setuponly';
function RmRegisterResources(Session, FileCount: LongWord; var FileName: String;
  AppCount, Apps, ServiceCount, Services: LongWord): LongWord;
  external 'RmRegisterResources@{sys}\Rstrtmgr.dll stdcall setuponly';
function RmRegisterProcess(Session, FileCount, Files, AppCount: LongWord; var App: TUniqueProcess;
  ServiceCount, Services: LongWord): LongWord;
  external 'RmRegisterResources@{sys}\Rstrtmgr.dll stdcall setuponly';
function RmGetList(Session: LongWord; var Needed, Count: LongWord; Apps: LongWord;
  var RebootReasons: LongWord): LongWord;
  external 'RmGetList@{sys}\Rstrtmgr.dll stdcall setuponly';
function RmShutdown(Session, Flags, Callback: LongWord): LongWord;
  external 'RmShutdown@{sys}\Rstrtmgr.dll stdcall setuponly';
function RmEndSession(Session: LongWord): LongWord;
  external 'RmEndSession@{sys}\Rstrtmgr.dll stdcall setuponly';

procedure ReleaseUpgradeGate();
begin
  if UpgradeGate <> 0 then
  begin
    CloseUpgradeHandle(UpgradeGate);
    UpgradeGate := 0;
  end;
end;

// Return 0 for free, 1 for in use, or -1 if Windows cannot evaluate this exact file.
function ResourceState(Session: LongWord; var RebootReasons: LongWord): Integer;
var
  Needed, Count, Code: LongWord;
begin
  Needed := 0;
  Count := 0;
  RebootReasons := 0;
  Code := RmGetList(Session, Needed, Count, 0, RebootReasons);
  Result := -1;
  if Code = 0 then
    Result := 0
  else if Code = ErrorMoreData then
    Result := 1;
end;

function OpenFileSession(FileName: String; var Session: LongWord): Boolean;
var
  Key: String;
begin
  SetLength(Key, 33);
  Result := RmStartSession(Session, 0, Key) = 0;
  if not Result then
    Exit;
  Result := RmRegisterResources(Session, 1, FileName, 0, 0, 0, 0) = 0;
  if not Result then
    RmEndSession(Session);
end;

function InstalledFileFree(FileName: String): Boolean;
var
  Session, Reasons: LongWord;
begin
  Result := not FileExists(FileName);
  if Result or not OpenFileSession(FileName, Session) then
    Exit;
  try
    Result := ResourceState(Session, Reasons) = 0;
  finally
    RmEndSession(Session);
  end;
end;

function TrayDataDirectory(): String;
begin
  Result := GetEnv('METAQUESTTRAYTOOL_DATA_DIR');
  if Result = '' then
    Result := ExpandConstant('{userappdata}\MetaQuestTrayTool');
end;

function TryCloseInstalledTray(TrayPath: String): Boolean;
var
  PidText: AnsiString;
  Pid: Integer;
  Session, ShutdownCode, ImageLength, ExitCode, Reasons, WaitMs: LongWord;
  Deadline: Int64;
  Process: THandle;
  Image, SessionKey: String;
  App: TUniqueProcess;
  Exited, Kernel, User: TProcessFileTime;
begin
  Result := False;
  if not LoadStringFromFile(AddBackslash(TrayDataDirectory()) + 'instance.pid', PidText) then
  begin
    Result := not CheckForMutexes(TrayMutexName) and InstalledFileFree(TrayPath);
    Exit;
  end;
  Pid := StrToIntDef(Trim(String(PidText)), 0);
  if Pid <= 0 then
    Exit;

  // Synchronize and query only. Keep the handle open to wait for this precise process.
  Process := OpenUpgradeProcess($101000, False, Pid);
  if Process = 0 then
  begin
    Result := not CheckForMutexes(TrayMutexName) and InstalledFileFree(TrayPath);
    Exit;
  end;
  try
    ImageLength := 32768;
    SetLength(Image, ImageLength);
    if not ReadProcessImage(Process, 0, Image, ImageLength) then
      Exit;
    SetLength(Image, ImageLength);
    if (CompareText(Image, TrayPath) <> 0) or
      not ReadProcessTimes(Process, App.StartTime, Exited, Kernel, User) then
      Exit;
    App.ProcessId := Pid;
    SetLength(SessionKey, 33);
    if RmStartSession(Session, 0, SessionKey) <> 0 then
      Exit;
    try
      if RmRegisterProcess(Session, 0, 0, 1, App, 0, 0) <> 0 then
        Exit;
      // Discover whether Restart Manager can act on this PID and start time in the caller's session.
      if (ResourceState(Session, Reasons) < 0) or (Reasons <> 0) then
        Exit;
      Deadline := UpgradeTicks() + ShutdownWaitMs;
      ShutdownCode := RmShutdown(Session, 0, 0);
      Log('Graceful tray shutdown request returned ' + IntToStr(ShutdownCode));
      if (ShutdownCode <> 0) and (ShutdownCode <> 351) then
        Exit;
      WaitMs := 0;
      if UpgradeTicks() < Deadline then
        WaitMs := Deadline - UpgradeTicks();
      Result := (WaitForUpgradeProcess(Process, WaitMs) = 0) and
        ReadUpgradeExitCode(Process, ExitCode) and (ExitCode = 0);
    finally
      RmEndSession(Session);
    end;
  finally
    CloseUpgradeHandle(Process);
  end;
end;

function WaitForApplicationFiles(TrayPath, OverlayPath, RecoveryPath, AdbPath: String): Boolean;
var
  Deadline: Int64;
begin
  Deadline := UpgradeTicks() + FileWaitMs;
  repeat
    Result := not CheckForMutexes(TrayMutexName) and InstalledFileFree(TrayPath) and InstalledFileFree(OverlayPath) and
      InstalledFileFree(RecoveryPath) and InstalledFileFree(AdbPath);
    if Result then
      Exit;
    Sleep(250);
  until UpgradeTicks() >= Deadline;
end;

function CanRequestLegacyExit(RecoveryPath: String): Boolean;
var
  Settings: AnsiString;
  Text: String;
begin
  // Older trays use their ordinary Exit semantics even for Restart Manager. Proceed only when the saved
  // preference explicitly keeps Meta Link running, and no legacy Recovery UI or power journal is present.
  Result := False;
  if (GetEnv('METAQUESTTRAYTOOL_DATA_DIR') <> '') or
    FileExists(ExpandConstant('{userappdata}\MetaQuestTrayTool\pcvr-game-power-recovery.json')) or
    not InstalledFileFree(RecoveryPath) or
    not LoadStringFromFile(ExpandConstant('{userappdata}\MetaQuestTrayTool\settings.json'), Settings) then
    Exit;
  Text := Lowercase(String(Settings));
  StringChangeEx(Text, ' ', '', True);
  StringChangeEx(Text, #9, '', True);
  StringChangeEx(Text, #13, '', True);
  StringChangeEx(Text, #10, '', True);
  Result := (Pos('"stopservicewhentoolexits":false', Text) > 0) and
    (Pos('"stopservicewhentoolexits":true', Text) = 0);
end;

function SupportsInstallerExit(TrayPath: String): Boolean;
var
  Marker: AnsiString;
begin
  Result := False;
  if LoadStringFromFile(ExpandConstant('{app}\shutdown-protocol.txt'), Marker) then
  begin
    try
      Result := CompareText(Trim(String(Marker)), GetSHA256OfFile(TrayPath)) = 0;
    except
      Log('Could not verify the installed tray shutdown protocol: ' + GetExceptionMessage);
    end;
  end;
end;

function PrepareApplicationFiles(): String;
var
  TrayPath, OverlayPath, RecoveryPath, AdbPath: String;
begin
  TrayPath := ExpandConstant('{app}\{#MyAppExeName}');
  OverlayPath := ExpandConstant('{app}\overlay\MetaQuestTrayTool.Overlay.exe');
  RecoveryPath := ExpandConstant('{app}\recovery\MetaQuestTrayTool.Recovery.exe');
  AdbPath := ExpandConstant('{app}\platform-tools\adb.exe');
  Result := '';
  if CheckForMutexes(RecoveryWorkName) then
    Result := 'Update Recovery Center is working. Let it finish, then run Setup again.'
  else if CheckForMutexes(TrayMutexName) or not InstalledFileFree(TrayPath) then
  begin
    if not FileExists(TrayPath) then
      Result := 'A tray instance from another installation is running. Exit it before continuing.'
    else if not SupportsInstallerExit(TrayPath) and not CanRequestLegacyExit(RecoveryPath) then
      Result := 'Setup cannot verify a safe automatic exit for this older build. Finish active work, then exit the tray and run Setup again.'
    else if not TryCloseInstalledTray(TrayPath) then
      Result := 'The tray did not exit safely. Finish any VR session, Recovery Center work or power-plan restoration, then retry Setup.';
  end;
  if (Result = '') and not WaitForApplicationFiles(TrayPath, OverlayPath, RecoveryPath, AdbPath) then
    Result := 'A file in this installation is still in use. Close the matching companion or restart Windows, then retry Setup.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := 'Another Meta Quest Tray Tool installation is already preparing files.';
  UpgradeGate := CreateUpgradeMutex(0, False, UpgradeGateName);
  if UpgradeGate = 0 then
    Exit;
  if DLLGetLastError() <> ErrorAlreadyExists then
  begin
    Result := PrepareApplicationFiles();
    if Result = '' then
      Exit;
  end;
  ReleaseUpgradeGate();
end;

procedure DeinitializeSetup();
begin
  ReleaseUpgradeGate();
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    ReleaseUpgradeGate();
end;

function InitializeUninstall(): Boolean;
begin
  Result := not CheckForMutexes(TrayMutexName);
  if not Result then
    SuppressibleMsgBox('Exit Meta Quest Tray Tool before uninstalling it.', mbError, MB_OK, IDOK);
end;
