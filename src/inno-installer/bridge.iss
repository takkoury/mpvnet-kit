type
  TKitPlan = record
    Directory, Phase, Action, Reason, Token, RestoreToken, RestoreKind: String;
    Selection, PreviousSelection, PlayerPath, MappedPlayer: String;
    Eligible, CanRestore, MappingConflict, WebAssociationPending, DesktopShortcutPending: Boolean;
    MappedPlayerMissing, SelectionConflict: Boolean;
    FFmpegReady, PythonReady, YtdlpReady, DenoReady, WebReady: Boolean;
  end;

var
  Busy, BootstrapReady, PackageReady: Boolean;
  PlanProgress: TOutputMarqueeProgressWizardPage;
  BridgeFailure: String;

procedure ExitProcess(ExitCode: Cardinal);
  external 'ExitProcess@kernel32.dll stdcall';

function TempFile(const Name: String): String;
begin
  Result := AddBackslash(ExpandConstant('{tmp}')) + Name;
end;

// Quote one Windows argument, including a directory ending in a backslash.
function QuoteArgument(const Value: String): String;
var
  I, Slashes: Integer;
begin
  Result := '"';
  Slashes := 0;
  for I := 1 to Length(Value) do begin
    if Value[I] = '\' then
      Slashes := Slashes + 1
    else begin
      if Value[I] = '"' then
        Slashes := Slashes * 2 + 1;
      Result := Result + StringOfChar('\', Slashes) + Value[I];
      Slashes := 0;
    end;
  end;
  Result := Result + StringOfChar('\', Slashes * 2) + '"';
end;

function BridgeField(const Name: String): String;
begin
  Result := GetIniString('result', Name, '', TempFile('bridge-result.ini'));
end;

function BridgeFlag(const Name: String): Boolean;
begin
  Result := BridgeField(Name) = '1';
end;

function RunBridge(const Mode, Arguments: String): Boolean;
var
  Code: Integer;
  Params: String;
begin
  Result := False;
  BridgeFailure := '';
  if Busy then begin
    BridgeFailure := '安装程序正在处理上一个操作。';
    Exit;
  end;
  Busy := True;
  try
    if FileExists(TempFile('bridge-result.ini')) and not DeleteFile(TempFile('bridge-result.ini')) then begin
      BridgeFailure := '无法清理上一次安装检查的临时结果。';
      Exit;
    end;
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ' +
      QuoteArgument(TempFile('inno-maintenance.ps1')) + ' -Mode ' + Mode +
      ' -ResultPath ' + QuoteArgument(TempFile('bridge-result.ini')) + Arguments;
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Params,
      ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then
      BridgeFailure := '无法启动 Windows PowerShell。' + #13#10 + SysErrorMessage(Code)
    else if (Code = 0) and BridgeFlag('ok') then
      Result := True
    else begin
      BridgeFailure := BridgeField('error');
      if BridgeFailure = '' then
        BridgeFailure := '未能取得安装操作的结果。请重新打开安装程序后再试。';
      Log(Mode + ' failed (' + IntToStr(Code) + '): ' + BridgeFailure);
    end;
  finally
    Busy := False;
  end;
end;

procedure ExtractBootstrap;
begin
  if BootstrapReady then Exit;
  ExtractTemporaryFile('inno-maintenance.ps1');
  ExtractTemporaryFile('common.psm1');
  ExtractTemporaryFile('installer-location.ps1');
  BootstrapReady := True;
end;

function ExpandPackage(const Destination: String): Boolean;
begin
  Result := False;
  try
    ExtractBootstrap;
    ExtractTemporaryFile('payload.zip');
    Result := RunBridge('Expand', ' -PayloadFile ' + QuoteArgument(TempFile('payload.zip')) +
      ' -ExpectedHash {#PayloadSha256} -Destination ' + QuoteArgument(Destination));
    if Result then
      DeleteFile(TempFile('payload.zip'));
  except
    BridgeFailure := '无法解开离线安装包。' + #13#10 + GetExceptionMessage;
    Log(BridgeFailure);
  end;
end;

function PackageArgument: String;
begin
  Result := ' -PackageRoot ' + QuoteArgument(TempFile('package'));
end;

function EnsurePackage: Boolean;
begin
  if not PackageReady then
    PackageReady := ExpandPackage(TempFile('package'));
  Result := PackageReady;
end;

function ReadPlan(const Directory, Selection: String; var Plan: TKitPlan): Boolean;
var
  Args: String;
begin
  Result := False;
  if not WizardSilent then begin
    PlanProgress.SetText('正在检查播放器和所选组件…', '');
    PlanProgress.Show;
    PlanProgress.Animate;
  end;
  try
    if not EnsurePackage then Exit;
    Args := PackageArgument + ' -InstallDirectory ' + QuoteArgument(Directory);
    if not WizardSilent then
      Args := Args + ' -PrepareLaunch';
    if Selection <> '' then
      Args := Args + ' -SelectionCsv ' + QuoteArgument(Selection);
    if not RunBridge('Plan', Args) then
      Exit;
  finally
    if not WizardSilent then PlanProgress.Hide;
  end;
  Plan.Directory := BridgeField('directory');
  Plan.Phase := BridgeField('phase');
  Plan.Action := BridgeField('action');
  Plan.Reason := BridgeField('reason');
  Plan.Eligible := BridgeFlag('eligible');
  Plan.Token := BridgeField('token');
  Plan.RestoreToken := BridgeField('restoreToken');
  Plan.CanRestore := BridgeFlag('canRestore');
  Plan.RestoreKind := BridgeField('restoreKind');
  Plan.Selection := BridgeField('selection');
  Plan.PreviousSelection := BridgeField('previousSelection');
  Plan.PlayerPath := BridgeField('playerPath');
  Plan.MappedPlayer := BridgeField('mappedPlayer');
  Plan.MappingConflict := BridgeFlag('mappingConflict');
  Plan.MappedPlayerMissing := BridgeFlag('mappedPlayerMissing');
  Plan.SelectionConflict := BridgeFlag('selectionConflict');
  Plan.WebAssociationPending := BridgeFlag('webAssociationPending');
  Plan.DesktopShortcutPending := BridgeFlag('desktopShortcutPending');
  Plan.FFmpegReady := BridgeFlag('ffmpegReady');
  Plan.PythonReady := BridgeFlag('pythonReady');
  Plan.YtdlpReady := BridgeFlag('ytdlpReady');
  Plan.DenoReady := BridgeFlag('denoReady');
  Plan.WebReady := BridgeFlag('webReady');
  Result := True;
end;

function ApplyPlan(const Mode, Selection, Token, Mapping, Directory: String; CreateDesktopShortcut: Boolean): Boolean;
var
  Args: String;
begin
  Args := PackageArgument + ' -InstallDirectory ' + QuoteArgument(Directory) +
    ' -SelectionCsv ' + QuoteArgument(Selection) + ' -ExpectedPlanToken ' + QuoteArgument(Token);
  if not WizardSilent then begin
    Args := Args + ' -PrepareLaunch';
    if CreateDesktopShortcut then Args := Args + ' -CreateDesktopShortcut';
  end;
  if Mapping <> '' then
    Args := Args + ' -MappingChoice ' + Mapping;
  Result := RunBridge(Mode, Args);
end;

// Inno reports cancellation as an error exit. Explicit extraction and a
// same-version Close complete without starting a native installation.
procedure ExitWithoutInstalling(const Code: Cardinal);
begin
  // This is the invocation's own Inno directory, never the extraction target.
  DelTree(ExpandConstant('{tmp}'), True, True, True);
  ExitProcess(Code);
end;

function InitializeSetup: Boolean;
var
  I: Integer;
  Destination, PrivateRoot: String;
begin
  Result := True;
  for I := 1 to ParamCount do begin
    if CompareText(ParamStr(I), '--extract') <> 0 then
      Continue;
    if I = ParamCount then begin
      Log('Missing extraction directory.');
      ExitWithoutInstalling(1);
    end;
    Destination := ParamStr(I + 1);
    PrivateRoot := AddBackslash(ExpandConstant('{tmp}'));
    if CompareText(Copy(AddBackslash(Destination), 1, Length(PrivateRoot)), PrivateRoot) = 0 then begin
      Log('Extraction destination is within the private Setup directory.');
      ExitWithoutInstalling(1);
    end;
    if ExpandPackage(Destination) then
      ExitWithoutInstalling(0);
    ExitWithoutInstalling(1);
  end;
end;
