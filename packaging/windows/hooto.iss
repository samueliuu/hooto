#define PublishDir GetEnv("HOOTO_PUBLISH_DIR")
#ifndef AppVersion
  #define AppVersion GetEnv("HOOTO_APP_VERSION")
#endif
#ifndef InstallerAppId
  #define InstallerAppId "{{7A3C9E21-4F8B-4D2A-9C6E-1B5D8F0A3C72}"
#endif
#ifndef DataDir
  #define DataDir "{localappdata}\hooto"
#endif
#ifndef RunValueName
  #define RunValueName "hooto"
#endif
#ifndef LinkName
  #define LinkName "hooto"
#endif
#ifndef InstallDir
  #define InstallDir GetEnv("HOOTO_INSTALL_DIR") != "" ? GetEnv("HOOTO_INSTALL_DIR") : "{localappdata}\Programs\hooto"
#endif
#ifndef CleanDataDir
  #define CleanDataDir GetEnv("HOOTO_CLEAN_DATA_DIR") != "" ? GetEnv("HOOTO_CLEAN_DATA_DIR") : DataDir
#endif
#ifndef OutputBase
  #define OutputBase "hooto-setup-v" + AppVersion + "-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir GetEnv("HOOTO_OUTPUT_DIR")
#endif

[Setup]
AppId={#InstallerAppId}
AppName=hooto
AppVersion={#AppVersion}
AppVerName=hooto {#AppVersion}
AppPublisher=hooto
AppPublisherURL=https://hooto.icu/
AppSupportURL=https://github.com/samueliuu/hooto/issues
AppUpdatesURL=https://github.com/samueliuu/hooto/releases
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
DefaultDirName={#InstallDir}
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
DisableFinishedPage=yes
DisableStartupPrompt=yes
UninstallFilesDir={app}
UninstallDisplayName=hooto
UninstallDisplayIcon={app}\current\hooto.exe
SetupIconFile=..\..\src\hooto\Tray\hooto.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
LZMANumBlockThreads=4
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBase}
DefaultGroupName=hooto

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}\current"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: filesandordirs; Name: "{app}\current"

[Icons]
Name: "{userprograms}\{#LinkName}"; Filename: "{app}\current\hooto.exe"; WorkingDir: "{app}\current"; IconFilename: "{app}\current\hooto.exe"

[Run]
Filename: "{app}\current\hooto.exe"; WorkingDir: "{app}\current"; Description: "hooto"; Flags: postinstall nowait skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\current"
Type: filesandordirs; Name: "{app}\previous"
Type: filesandordirs; Name: "{app}\staging"
Type: filesandordirs; Name: "{app}\updates"
Type: filesandordirs; Name: "{app}\next-*"
Type: filesandordirs; Name: "{app}\failed-*"

[Code]
const
  TH32CS_SNAPPROCESS = $00000002;
  PROCESS_TERMINATE = $0001;
  INVALID_HANDLE_VALUE = -1;

type
  TProcessEntry32 = record
    dwSize: Cardinal;
    cntUsage: Cardinal;
    th32ProcessID: Cardinal;
    th32DefaultHeapID: Longint;
    th32ModuleID: Cardinal;
    cntThreads: Cardinal;
    th32ParentProcessID: Cardinal;
    pcPriClassBase: Longint;
    dwFlags: Cardinal;
    szExeFile: array[0..259] of Char;
  end;

function CreateToolhelp32Snapshot(dwFlags, th32ProcessID: Cardinal): THandle; external 'CreateToolhelp32Snapshot@kernel32.dll stdcall';
function Process32First(hSnapshot: THandle; var lppe: TProcessEntry32): Boolean; external 'Process32FirstW@kernel32.dll stdcall';
function Process32Next(hSnapshot: THandle; var lppe: TProcessEntry32): Boolean; external 'Process32NextW@kernel32.dll stdcall';
function OpenProcess(dwDesiredAccess: Cardinal; bInheritHandle: Boolean; dwProcessId: Cardinal): THandle; external 'OpenProcess@kernel32.dll stdcall';
function TerminateProcess(hProcess: THandle; uExitCode: Cardinal): Boolean; external 'TerminateProcess@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): Boolean; external 'CloseHandle@kernel32.dll stdcall';
function QueryFullProcessImageName(hProcess: THandle; dwFlags: Cardinal; lpExeName: String; var lpdwSize: Cardinal): Boolean; external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function GetCurrentProcessId(): Cardinal; external 'GetCurrentProcessId@kernel32.dll stdcall';

function UnderDir(Value, Prefix: String): Boolean;
var
  V, P: String;
begin
  V := Lowercase(Value);
  P := Lowercase(Prefix);
  while (Length(P) > 3) and (Copy(P, Length(P), 1) = '\') do
    P := Copy(P, 1, Length(P) - 1);
  Result := (Copy(V, 1, Length(P) + 1) = (P + '\'));
end;

{ Stops only hooto processes running from our install folder, never a dev build or another copy. }
procedure StopInstallProcesses(const RootDir: String);
var
  Snap, Proc: THandle;
  Entry: TProcessEntry32;
  Img: String;
  ImgLen: Cardinal;
begin
  Snap := CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
  if Snap <> INVALID_HANDLE_VALUE then
  begin
    try
      Entry.dwSize := SizeOf(Entry);
      if Process32First(Snap, Entry) then
      begin
        repeat
          if Entry.th32ProcessID <> GetCurrentProcessId() then
          begin
            Proc := OpenProcess($1000 or PROCESS_TERMINATE, False, Entry.th32ProcessID);
            if Proc <> 0 then
            begin
              SetLength(Img, 512);
              ImgLen := 512;
              if QueryFullProcessImageName(Proc, 0, Img, ImgLen) then
              begin
                SetLength(Img, ImgLen);
                if UnderDir(Img, RootDir) then
                  TerminateProcess(Proc, 0);
              end;
              CloseHandle(Proc);
            end;
          end;
          Entry.dwSize := SizeOf(Entry);
        until not Process32Next(Snap, Entry);
      end;
    finally
      CloseHandle(Snap);
    end;
    Sleep(300);
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpWelcome) or (PageID = wpSelectDir) or
            (PageID = wpSelectProgramGroup) or (PageID = wpReady) or (PageID = wpFinished);
end;

const
  WM_LBUTTONDOWN = $0201;
  WM_LBUTTONUP = $0202;

function PostMessage(hWnd: THandle; Msg: Cardinal; wParam: Longint; lParam: Longint): Boolean; external 'PostMessageW@user32.dll stdcall';

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpReady then
  begin
    PostMessage(WizardForm.NextButton.Handle, WM_LBUTTONDOWN, 1, 0);
    PostMessage(WizardForm.NextButton.Handle, WM_LBUTTONUP, 0, 0);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopInstallProcesses(ExpandConstant('{app}'));
  Result := '';
end;

function EncodeUtf16LeBase64(const Value: String): String;
var
  Bytes: AnsiString;
  Table: String;
  I, N, B1, B2, B3: Integer;
begin
  Table := 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  N := Length(Value);
  SetLength(Bytes, N * 2);
  for I := 1 to N do
  begin
    Bytes[I * 2 - 1] := Chr(Ord(Value[I]) and $FF);
    Bytes[I * 2] := Chr(Ord(Value[I]) shr 8);
  end;
  Result := '';
  I := 1;
  while I <= Length(Bytes) do
  begin
    B1 := Ord(Bytes[I]);
    B2 := 0;
    B3 := 0;
    if I + 1 <= Length(Bytes) then B2 := Ord(Bytes[I + 1]);
    if I + 2 <= Length(Bytes) then B3 := Ord(Bytes[I + 2]);
    Result := Result + Copy(Table, (B1 shr 2) + 1, 1);
    Result := Result + Copy(Table, (((B1 and 3) shl 4) or (B2 shr 4)) + 1, 1);
    if I + 1 <= Length(Bytes) then
      Result := Result + Copy(Table, (((B2 and 15) shl 2) or (B3 shr 6)) + 1, 1)
    else
      Result := Result + '=';
    if I + 2 <= Length(Bytes) then
      Result := Result + Copy(Table, (B3 and 63) + 1, 1)
    else
      Result := Result + '=';
    I := I + 3;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDir, RunValue, ScriptBody, Command: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopInstallProcesses(ExpandConstant('{app}'));
    AppDir := Lowercase(ExpandConstant('{app}'));
    RunValue := '';
    RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#RunValueName}', RunValue);
    if ('{#RunValueName}' <> 'hooto') or
       ((RunValue <> '') and (Pos(Lowercase(ExpandConstant('{app}\current\')), Lowercase(RunValue)) > 0)) then
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#RunValueName}');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    ScriptBody := '$ErrorActionPreference = ''SilentlyContinue''' + #10 +
      'Start-Sleep -Milliseconds 1200' + #10 +
      'Remove-Item -LiteralPath ''' + ExpandConstant('{app}') + ''' -Recurse -Force' + #10 +
      'Remove-Item -LiteralPath ''' + '{#CleanDataDir}' + ''' -Recurse -Force' + #10 +
      'Remove-Item -LiteralPath ''' + ExpandConstant('{userprograms}\{#LinkName}.lnk') + ''' -Force' + #10;
    Command := '-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand ' + EncodeUtf16LeBase64(ScriptBody);
    Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Command, '', SW_HIDE, ewNoWait, ResultCode);
  end;
end;

