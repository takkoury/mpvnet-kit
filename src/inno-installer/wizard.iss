const
  CoreSelection = 'core';
  FullSelection = 'core,ffmpeg,python,ytdlp,web,bilibili,youtube';
  ButtonClickMessage = $00F5;

var
  Plan: TKitPlan;
  Directory, RequestedMode, RequestedToken, MappingChoice, CompletedAction, CompletedGuide, PresentedAction: String;
  LaunchProgram, LaunchArguments, ShortcutWarning: String;
  AddedComponents: String;
  CompletedMappingChanged, ExplicitComponents, ApplyingSelection, RestoreRequested: Boolean;
  RequestedDesktopShortcut: Boolean;
  ConflictPage: TWizardPage;
  KeepMapping, SwitchMapping: TNewRadioButton;
  DesktopChoice: TNewCheckBox;
  CurrentPlayer, NextPlayer: TNewEdit;
  RestoreButton, GuideButton: TNewButton;
  FooterWidth, FooterMargin: Integer;
  ComponentNote, WebNote: TNewStaticText;
  BlockedReason: TNewMemo;
  NativeComponentCheck, NativeTypeChange: TNotifyEvent;
  DraftDirectories, DraftSelections, DraftDesktopChoices: TStringList;

function HasSetting(const Name: String): Boolean;
var
  I: Integer;
  Prefix: String;
begin
  Result := False;
  Prefix := '/' + Name + '=';
  for I := 1 to ParamCount do
    if CompareText(Copy(ParamStr(I), 1, Length(Prefix)), Prefix) = 0 then begin
      Result := True;
      Exit;
    end;
end;

function Includes(const Selection, Id: String): Boolean;
begin
  Result := Pos(',' + Id + ',', ',' + Selection + ',') > 0;
end;

function AddComponent(const Selection, Id: String; Enabled: Boolean): String;
begin
  Result := Selection;
  if Enabled then
    Result := Selection + ',' + Id;
end;

function CurrentSelection: String;
var
  Bilibili, YouTube: Boolean;
begin
  Bilibili := WizardIsComponentSelected('web\bilibili');
  YouTube := WizardIsComponentSelected('web\youtube');
  Result := AddComponent(CoreSelection, 'ffmpeg', WizardIsComponentSelected('ffmpeg'));
  Result := AddComponent(Result, 'python', WizardIsComponentSelected('python'));
  Result := AddComponent(Result, 'ytdlp', WizardIsComponentSelected('ytdlp'));
  Result := AddComponent(Result, 'web', Bilibili or YouTube);
  Result := AddComponent(Result, 'bilibili', Bilibili);
  Result := AddComponent(Result, 'youtube', YouTube);
end;

function ComponentRule(const Selection, Id, NativeName: String): String;
begin
  Result := NativeName;
  if not Includes(Selection, Id) then
    Result := '!' + NativeName;
end;

procedure ApplySelection(const Selection: String);
begin
  ApplyingSelection := True;
  try
    // Restoring individual checks does not update Inno's visible setup type.
    if Selection = FullSelection then WizardForm.TypesCombo.ItemIndex := 0
    else WizardForm.TypesCombo.ItemIndex := 1;
    WizardSelectComponents(CoreSelection + ',' +
      ComponentRule(Selection, 'ffmpeg', 'ffmpeg') + ',' +
      ComponentRule(Selection, 'python', 'python') + ',' +
      ComponentRule(Selection, 'ytdlp', 'ytdlp') + ',' +
      ComponentRule(Selection, 'web', 'web') + ',' +
      ComponentRule(Selection, 'bilibili', 'web\bilibili') + ',' +
      ComponentRule(Selection, 'youtube', 'web\youtube'));
  finally
    ApplyingSelection := False;
  end;
end;

procedure ReportProblem(const MessageText: String);
begin
  Log(MessageText);
  if not WizardSilent then
    MsgBox(MessageText, mbError, MB_OK);
end;

function ActionCaption(const Action: String): String;
begin
  if Action = 'update' then Result := '更新'
  else if Action = 'supplement' then Result := '补装组件'
  else if Action = 'save' then Result := '保存选择'
  else if Action = 'associate' then Result := '设置关联播放器'
  else if Action = 'recover' then Result := '恢复配置'
  else if Action = 'shortcuts' then Result := '创建桌面快捷方式'
  else if Action = 'close' then Result := '关闭'
  else if Action = 'blocked' then Result := '重新检查'
  else Result := SetupMessage(msgButtonInstall);
end;

function DesktopShortcutSelected: Boolean;
begin
  Result := not WizardSilent and DesktopChoice.Checked;
end;

function PreviewAction(const Selection: String): String;
var
  Baseline: String;
begin
  Result := Plan.Action;
  if (Plan.Phase = 'current') and (Plan.Action <> 'blocked') and (Selection <> Plan.Selection) then begin
    Baseline := Plan.PreviousSelection;
    if Baseline = '' then
      Baseline := Plan.Selection;
    if (Includes(Selection, 'ffmpeg') and not Plan.FFmpegReady) or
      (Includes(Selection, 'python') and not Plan.PythonReady) or
      (Includes(Selection, 'ytdlp') and (not Plan.YtdlpReady or not Plan.DenoReady)) or
      (Includes(Selection, 'web') and not Plan.WebReady) then
      Result := 'supplement'
    else if Includes(Selection, 'web') and Plan.WebAssociationPending then
      Result := 'associate'
    else if Selection <> Baseline then
      Result := 'save'
    else
      Result := 'close';
  end;
  if (Result = 'close') and DesktopShortcutSelected and Plan.DesktopShortcutPending then
    Result := 'shortcuts';
end;

procedure PlaceFooterButton(Button: TNewButton; var RightEdge: Integer);
begin
  if not Button.Visible then Exit;
  Button.SetBounds(RightEdge - FooterWidth, WizardForm.CancelButton.Top,
    FooterWidth, WizardForm.CancelButton.Height);
  RightEdge := Button.Left - ScaleX(8);
end;

procedure LayoutFooter;
var
  RightEdge: Integer;
begin
  RightEdge := WizardForm.ClientWidth - FooterMargin;
  PlaceFooterButton(WizardForm.CancelButton, RightEdge);
  PlaceFooterButton(WizardForm.NextButton, RightEdge);
  PlaceFooterButton(WizardForm.BackButton, RightEdge);
end;

procedure UpdateComponentPage;
var
  Selection, Hint: String;
  Retained: Boolean;
begin
  Selection := CurrentSelection;
  Hint := '';
  if Plan.Action = 'recover' then
    Hint := '上次操作未完成，请先恢复到操作前的配置。'
  else if Plan.SelectionConflict then
    Hint := '此播放器有多份组件记录，请核对本次选择。'
  else if Plan.Phase = 'update' then
    Hint := '将更新此目录中的 mpvnet-kit。'
  else if Plan.Phase = 'bare' then
    Hint := '此目录已有 mpv.net，将只安装套件和所选组件。'
  else if Plan.Phase = 'current' then
    Hint := '此目录已安装相同版本的 mpvnet-kit。';
  Retained := (Includes(Plan.PreviousSelection, 'ffmpeg') and not Includes(Selection, 'ffmpeg') and Plan.FFmpegReady) or
    (Includes(Plan.PreviousSelection, 'python') and not Includes(Selection, 'python') and Plan.PythonReady) or
    (Includes(Plan.PreviousSelection, 'ytdlp') and not Includes(Selection, 'ytdlp') and Plan.YtdlpReady);
  if Retained then
    Hint := Trim(Hint + '  取消勾选后，已安装的组件会保留。');
  if Includes(Selection, 'web') and not Includes(Selection, 'ytdlp') and not Plan.YtdlpReady then
    Hint := Trim(Hint + '  播放所选站点的视频需要 yt-dlp。可在此勾选，也可稍后安装。');
  BlockedReason.Visible := Plan.Action = 'blocked';
  if BlockedReason.Visible then begin
    BlockedReason.Text := Plan.Reason;
    BlockedReason.SelStart := 0;
    BlockedReason.SelLength := 0;
  end;
  ComponentNote.Visible := not BlockedReason.Visible;
  ComponentNote.Caption := Hint;
  WebNote.Top := ComponentNote.Top;
  if Hint <> '' then begin
    WizardForm.AdjustLabelHeight(ComponentNote);
    WebNote.Top := ComponentNote.Top + ComponentNote.Height + ScaleY(4);
  end;
  WebNote.Visible := Includes(Selection, 'web') and (Plan.Action <> 'blocked');
  DesktopChoice.Enabled := Plan.Action <> 'recover';
  PresentedAction := PreviewAction(Selection);
  WizardForm.NextButton.Caption := ActionCaption(PresentedAction);
  WizardForm.CancelButton.Visible := PresentedAction <> 'close';
  RestoreButton.Visible := Plan.CanRestore and (Plan.RestoreToken <> '');
  if Plan.RestoreKind = 'remove-install' then
    RestoreButton.Caption := '移除套件配置'
  else
    RestoreButton.Caption := '还原更新前配置';
  LayoutFooter;
end;

procedure ComponentsChanged(Sender: TObject);
begin
  NativeComponentCheck(Sender);
  if not ApplyingSelection and (WizardForm.CurPageID = wpSelectComponents) then
    UpdateComponentPage;
end;

procedure SetupTypeChanged(Sender: TObject);
begin
  NativeTypeChange(Sender);
  if not ApplyingSelection and (WizardForm.CurPageID = wpSelectComponents) then
    UpdateComponentPage;
end;

procedure DesktopChoiceChanged(Sender: TObject);
begin
  if not Busy and (WizardForm.CurPageID = wpSelectComponents) then
    UpdateComponentPage;
end;

function PlanDirectory(const SelectedDirectory: String): Boolean;
var
  Draft, Detail: String;
  Index: Integer;
  CorePlan: TKitPlan;
begin
  Result := False;
  Draft := '';
  Index := DraftDirectories.IndexOf(SelectedDirectory);
  if Index >= 0 then
    Draft := DraftSelections[Index]
  else if ExplicitComponents then
    Draft := CurrentSelection;
  if not ReadPlan(SelectedDirectory, Draft, Plan) then begin
    ReportProblem(BridgeFailure);
    Exit;
  end;
  if Plan.Action = 'blocked' then begin
    // An optional component can block the all-selected plan. Confirm the
    // destination independently so the user can still change the choices.
    Detail := Plan.Reason;
    if not ReadPlan(SelectedDirectory, CoreSelection, CorePlan) or (CorePlan.Action = 'blocked') then begin
      if CorePlan.Reason <> '' then Detail := CorePlan.Reason;
      if Detail = '' then Detail := BridgeFailure;
      ReportProblem(Detail);
      Exit;
    end;
    Plan.Phase := CorePlan.Phase;
    Plan.CanRestore := CorePlan.CanRestore;
    Plan.RestoreToken := CorePlan.RestoreToken;
    Plan.RestoreKind := CorePlan.RestoreKind;
  end;
  Directory := Plan.Directory;
  if Directory = '' then
    Directory := SelectedDirectory;
  Index := DraftDirectories.IndexOf(Directory);
  DesktopChoice.Checked := False;
  if Index >= 0 then
    DesktopChoice.Checked := DraftDesktopChoices[Index] = '1';
  if Plan.Selection = '' then
    Plan.Selection := FullSelection;
  ApplySelection(Plan.Selection);
  // Keep the native directory page, but give Inno its own temporary app
  // directory. Only the backend may create or modify the chosen directory.
  WizardForm.DirEdit.Text := TempFile('wizard-app');
  Result := True;
end;

procedure UpdateConflictChoice(Sender: TObject);
begin
  WizardForm.NextButton.Enabled := KeepMapping.Checked or SwitchMapping.Checked;
  if (Plan.Action = 'associate') or (Plan.Action = 'save') then begin
    if SwitchMapping.Checked then WizardForm.NextButton.Caption := '改用此播放器'
    else if KeepMapping.Checked then WizardForm.NextButton.Caption := '保存选择'
    else WizardForm.NextButton.Caption := '确定';
  end else
    WizardForm.NextButton.Caption := ActionCaption(Plan.Action);
end;

procedure RequestRestore(Sender: TObject);
begin
  if Busy or not Plan.CanRestore then
    Exit;
  RestoreRequested := True;
  try
    SendMessage(WizardForm.NextButton.Handle, ButtonClickMessage, 0, 0);
  finally
    RestoreRequested := False;
  end;
end;

procedure OpenGuide(Sender: TObject);
var
  Code: Integer;
begin
  if (CompletedGuide = '') or not FileExists(CompletedGuide) then
    ReportProblem('找不到网页播放指南。')
  else if not ShellExec('open', CompletedGuide, '', '', SW_SHOWNORMAL, ewNoWait, Code) then
    ReportProblem('无法打开网页播放指南。' + #13#10 + SysErrorMessage(Code));
end;

function NewNote(Parent: TWinControl; Left, Top, Width, Height: Integer): TNewStaticText;
begin
  Result := TNewStaticText.Create(WizardForm);
  Result.Parent := Parent;
  Result.SetBounds(Left, Top, Width, Height);
  Result.Anchors := [akLeft, akRight, akBottom];
  Result.AutoSize := False;
  Result.WordWrap := True;
end;

function NewFooterButton(Left, Width: Integer; Handler: TNotifyEvent): TNewButton;
begin
  Result := TNewButton.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.SetBounds(ScaleX(Left), WizardForm.BackButton.Top, ScaleX(Width), WizardForm.NextButton.Height);
  Result.Anchors := [akLeft, akBottom];
  Result.Visible := False;
  Result.OnClick := Handler;
end;

procedure LayoutDesktopChoice;
begin
  DesktopChoice.SetBounds(WizardForm.ComponentsList.Left,
    WizardForm.ComponentsList.Top + WizardForm.ComponentsList.Height + ScaleY(8),
    WizardForm.ComponentsList.Width, ScaleY(20));
  DesktopChoice.Anchors := [akLeft, akRight, akBottom];
end;

procedure InitializeWizard;
var
  ListWidth, ListHeight, NoteTop: Integer;
begin
  PlanProgress := CreateOutputMarqueeProgressPage('检查安装环境', '');
  DraftDirectories := TStringList.Create;
  DraftSelections := TStringList.Create;
  DraftDesktopChoices := TStringList.Create;
  ExplicitComponents := HasSetting('COMPONENTS');
  FooterMargin := WizardForm.ClientWidth - WizardForm.CancelButton.Left - WizardForm.CancelButton.Width;
  FooterWidth := WizardForm.CalculateButtonWidth(['创建桌面快捷方式', '设置关联播放器']);
  if FooterWidth < WizardForm.CancelButton.Width then FooterWidth := WizardForm.CancelButton.Width;
  WizardForm.SelectDirLabel.Caption := '新装可用默认位置。更新选原安装目录，已有 mpv.net 选其程序目录。';
  WizardForm.SelectDirLabel.WordWrap := True;
  WizardForm.AdjustLabelHeight(WizardForm.SelectDirLabel);
  WizardForm.SelectDirBrowseLabel.Caption := '安装位置';
  WizardForm.DiskSpaceLabel.Visible := False;
  WizardForm.SelectComponentsLabel.Visible := False;
  WizardForm.ComponentsList.Top := WizardForm.ComponentsList.Top - (WizardForm.TypesCombo.Top - WizardForm.SelectComponentsLabel.Top);
  WizardForm.TypesCombo.Top := WizardForm.SelectComponentsLabel.Top;

  NativeTypeChange := WizardForm.TypesCombo.OnChange;
  WizardForm.TypesCombo.OnChange := @SetupTypeChanged;
  NativeComponentCheck := WizardForm.ComponentsList.OnClickCheck;
  WizardForm.ComponentsList.OnClickCheck := @ComponentsChanged;
  WizardForm.ComponentsDiskSpaceLabel.Visible := False;
  ListWidth := WizardForm.ComponentsList.Width;
  ListHeight := WizardForm.ComponentsList.Height - ScaleY(68);
  WizardForm.ComponentsList.Height := ListHeight;
  NoteTop := WizardForm.ComponentsList.Top + ListHeight + ScaleY(34);
  ComponentNote := NewNote(WizardForm.SelectComponentsPage, WizardForm.ComponentsList.Left,
    NoteTop, ListWidth, ScaleY(31));
  WebNote := NewNote(WizardForm.SelectComponentsPage, WizardForm.ComponentsList.Left,
    NoteTop + ScaleY(34), ListWidth, ScaleY(44));
  WebNote.Caption := '安装完成后，可按指南在浏览器里添加网页播放按钮。';
  BlockedReason := TNewMemo.Create(WizardForm);
  BlockedReason.Parent := WizardForm.SelectComponentsPage;
  BlockedReason.SetBounds(WizardForm.ComponentsList.Left, NoteTop, ListWidth, ScaleY(64));
  BlockedReason.Anchors := [akLeft, akRight, akBottom];
  BlockedReason.ReadOnly := True;
  BlockedReason.WordWrap := True;
  BlockedReason.ScrollBars := ssVertical;
  BlockedReason.Visible := False;
  RestoreButton := NewFooterButton(12, 104, @RequestRestore);
  DesktopChoice := TNewCheckBox.Create(WizardForm);
  DesktopChoice.Parent := WizardForm.SelectComponentsPage;
  DesktopChoice.Caption := '创建桌面快捷方式';
  DesktopChoice.Checked := False;
  DesktopChoice.OnClick := @DesktopChoiceChanged;
  LayoutDesktopChoice;

  ConflictPage := CreateCustomPage(wpSelectComponents, '网页按钮已关联其他播放器', '请选择今后从网页打开的播放器。');
  KeepMapping := TNewRadioButton.Create(WizardForm);
  KeepMapping.Parent := ConflictPage.Surface;
  KeepMapping.SetBounds(0, ScaleY(10), ConflictPage.SurfaceWidth, ScaleY(24));
  KeepMapping.Caption := '保留现有关联';
  KeepMapping.OnClick := @UpdateConflictChoice;
  CurrentPlayer := TNewEdit.Create(WizardForm);
  CurrentPlayer.Parent := ConflictPage.Surface;
  CurrentPlayer.SetBounds(ScaleX(20), ScaleY(38), ConflictPage.SurfaceWidth - ScaleX(20), ScaleY(24));
  CurrentPlayer.Anchors := [akLeft, akTop, akRight];
  CurrentPlayer.ReadOnly := True;
  SwitchMapping := TNewRadioButton.Create(WizardForm);
  SwitchMapping.Parent := ConflictPage.Surface;
  SwitchMapping.SetBounds(0, ScaleY(78), ConflictPage.SurfaceWidth, ScaleY(24));
  SwitchMapping.Caption := '改用此安装目录中的播放器';
  SwitchMapping.OnClick := @UpdateConflictChoice;
  NextPlayer := TNewEdit.Create(WizardForm);
  NextPlayer.Parent := ConflictPage.Surface;
  NextPlayer.SetBounds(ScaleX(20), ScaleY(106), ConflictPage.SurfaceWidth - ScaleX(20), ScaleY(24));
  NextPlayer.Anchors := [akLeft, akTop, akRight];
  NextPlayer.ReadOnly := True;

  GuideButton := TNewButton.Create(WizardForm);
  GuideButton.Parent := WizardForm.FinishedPage;
  GuideButton.Caption := '设置网页播放按钮…';
  GuideButton.SetBounds(WizardForm.FinishedLabel.Left, WizardForm.FinishedLabel.Top,
    WizardForm.CalculateButtonWidth([GuideButton.Caption]), WizardForm.NextButton.Height);
  GuideButton.Visible := False;
  GuideButton.OnClick := @OpenGuide;

  if not HasSetting('DIR') and FileExists(ExpandConstant('{localappdata}\mpvnet-kit\installer.json')) then begin
    ExtractBootstrap;
    if RunBridge('Default', '') and (BridgeField('directory') <> '') then
      WizardForm.DirEdit.Text := BridgeField('directory');
  end;
end;

function SelectOperation: Boolean;
var
  LabelText, MessageText, Selection, ConfirmedAction: String;
  ConfirmedDesktopShortcut: Boolean;
begin
  Result := False;
  RequestedMode := '';
  RequestedToken := '';
  RequestedDesktopShortcut := False;
  MappingChoice := '';
  Selection := CurrentSelection;
  // Retain the operation shown at the time of the click. A recheck may
  // change it, but that click did not authorize the replacement operation.
  ConfirmedAction := PresentedAction;
  ConfirmedDesktopShortcut := DesktopShortcutSelected;
  if ConfirmedAction = '' then
    ConfirmedAction := PreviewAction(Selection);
  if not ReadPlan(Directory, Selection, Plan) then begin
    ReportProblem(BridgeFailure);
    Exit;
  end;
  UpdateComponentPage;
  if not RestoreRequested and ((ConfirmedAction <> PresentedAction) or
     (ConfirmedDesktopShortcut <> DesktopShortcutSelected)) then begin
    Log('Operation changed after rechecking: ' + ConfirmedAction + ' -> ' + PresentedAction);
    Exit;
  end;
  if WizardSilent and Plan.SelectionConflict and not ExplicitComponents then begin
    Log('Conflicting component records require an explicit selection.');
    Exit;
  end;
  if RestoreRequested then begin
    if not Plan.CanRestore or (Plan.RestoreToken = '') then begin
      ReportProblem('还原状态已变化。请重新检查安装目录。');
      Exit;
    end;
    if Plan.RestoreKind = 'remove-install' then begin
      LabelText := '移除本次安装的套件配置？';
      MessageText := '将移除由 kit 安装的配置文件。播放器、可选工具和个人文件会保留。';
    end else begin
      LabelText := '还原上次更新？';
      MessageText := '将还原更新前的套件配置。个人文件会保留。';
    end;
    if MsgBox(LabelText + #13#10#13#10 + MessageText + #13#10#13#10 + Directory,
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
      Exit;
    RequestedMode := 'Restore';
    RequestedToken := Plan.RestoreToken;
  end else if Plan.Action = 'close' then begin
    if not ConfirmedDesktopShortcut or not Plan.DesktopShortcutPending then
      ExitWithoutInstalling(0);
    RequestedMode := 'Shortcuts';
    RequestedToken := Plan.Token;
    RequestedDesktopShortcut := True;
  end else if not Plan.Eligible or (Plan.Token = '') then begin
    ReportProblem(Plan.Reason);
    Exit;
  end else if Plan.Action = 'recover' then begin
    if WizardSilent then begin
      Log('An unfinished operation requires interactive confirmation.');
      Exit;
    end;
    if MsgBox('恢复操作前配置？' + #13#10#13#10 + '将使用备份，把配置恢复到上次操作开始前的状态。',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
      Exit;
    RequestedMode := 'Recover';
    RequestedToken := Plan.Token;
  end else begin
    if Plan.MappingConflict and WizardSilent then begin
      Log('The web connection has a conflicting player association and requires a decision.');
      Exit;
    end;
    RequestedMode := 'Apply';
    RequestedToken := Plan.Token;
    RequestedDesktopShortcut := ConfirmedDesktopShortcut;
  end;
  Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := not Busy;
  if not Result then
    Exit;
  if CurPageID = wpSelectDir then
    Result := PlanDirectory(Trim(WizardForm.DirEdit.Text))
  else if CurPageID = wpSelectComponents then
    Result := SelectOperation
  else if CurPageID = ConflictPage.ID then begin
    if KeepMapping.Checked then MappingChoice := 'keep'
    else if SwitchMapping.Checked then MappingChoice := 'switch';
    Result := MappingChoice <> '';
  end;
end;

function BackButtonClick(CurPageID: Integer): Boolean;
var
  Index: Integer;
  DesktopDraft: String;
begin
  Result := not Busy;
  if Result and (CurPageID = wpSelectComponents) then begin
    if DesktopChoice.Checked then DesktopDraft := '1' else DesktopDraft := '0';
    Index := DraftDirectories.IndexOf(Directory);
    if Index < 0 then begin
      DraftDirectories.Add(Directory);
      DraftSelections.Add(CurrentSelection);
      DraftDesktopChoices.Add(DesktopDraft);
    end else begin
      DraftSelections[Index] := CurrentSelection;
      DraftDesktopChoices[Index] := DesktopDraft;
    end;
  end;
  if Result then begin
    RequestedMode := '';
    RequestedToken := '';
    RequestedDesktopShortcut := False;
    MappingChoice := '';
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = ConflictPage.ID) and ((RequestedMode <> 'Apply') or not Plan.MappingConflict);
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if Busy then begin
    Cancel := False;
    Confirm := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if (RequestedToken = '') or (RequestedMode = '') then
    Result := '未能确认本次安装操作。请返回检查安装目录和组件。'
  else
    Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssInstall then
    Exit;
  WizardForm.ProgressGauge.Style := npbstMarquee;
  if (RequestedMode = 'Restore') and (Plan.RestoreKind = 'remove-install') then WizardForm.StatusLabel.Caption := '正在移除套件配置…'
  else if RequestedMode = 'Restore' then WizardForm.StatusLabel.Caption := '正在还原配置…'
  else if RequestedMode = 'Recover' then WizardForm.StatusLabel.Caption := '正在恢复配置…'
  else if RequestedMode = 'Shortcuts' then WizardForm.StatusLabel.Caption := '正在创建桌面快捷方式…'
  else if Plan.Action = 'update' then WizardForm.StatusLabel.Caption := '正在更新套件…'
  else if Plan.Action = 'supplement' then WizardForm.StatusLabel.Caption := '正在补装组件…'
  else if Plan.Action = 'save' then WizardForm.StatusLabel.Caption := '正在保存选择…'
  else if Plan.Action = 'associate' then WizardForm.StatusLabel.Caption := '正在设置关联播放器…'
  else WizardForm.StatusLabel.Caption := '正在安装…';
  WizardForm.FilenameLabel.Caption := '';
  try
    if not ApplyPlan(RequestedMode, Plan.Selection, RequestedToken, MappingChoice, Directory, RequestedDesktopShortcut) then begin
      ReportProblem(BridgeFailure);
      Abort;
    end;
    CompletedAction := Plan.Action;
    if RequestedMode = 'Restore' then CompletedAction := 'restore'
    else if RequestedMode = 'Recover' then CompletedAction := 'recover'
    else if RequestedMode = 'Shortcuts' then CompletedAction := 'shortcuts';
    CompletedGuide := BridgeField('guidePath');
    AddedComponents := BridgeField('installedComponents');
    LaunchProgram := BridgeField('launchPath');
    LaunchArguments := BridgeField('launchArguments');
    ShortcutWarning := BridgeField('shortcutWarning');
    CompletedMappingChanged := BridgeFlag('mappingChanged');
  finally
    WizardForm.ProgressGauge.Style := npbstNormal;
  end;
end;

function CanLaunchCompletedPlayer: Boolean;
begin
  Result := (LaunchProgram <> '') and (LaunchArguments <> '') and FileExists(LaunchProgram);
end;

function CompletedLaunchProgram(Param: String): String;
begin
  Result := LaunchProgram;
end;

function CompletedLaunchArguments(Param: String): String;
begin
  Result := LaunchArguments;
end;

function CompletedLaunchDirectory(Param: String): String;
begin
  Result := ExtractFileDir(LaunchProgram);
end;

procedure LayoutCompletion;
var
  ContentHeight, Top, MinTop, Gap: Integer;
  HasText, HasLaunch, HasGuide: Boolean;
begin
  HasText := WizardForm.FinishedLabel.Caption <> '';
  HasLaunch := CanLaunchCompletedPlayer;
  HasGuide := CompletedGuide <> '';
  WizardForm.FinishedLabel.Visible := HasText;
  GuideButton.Visible := HasGuide;
  Gap := ScaleY(8);
  ContentHeight := 0;
  if HasText then begin
    WizardForm.AdjustLabelHeight(WizardForm.FinishedLabel);
    ContentHeight := WizardForm.FinishedLabel.Height;
  end;
  if HasLaunch then begin
    WizardForm.RunList.Height := ScaleY(24);
    if ContentHeight > 0 then ContentHeight := ContentHeight + Gap;
    ContentHeight := ContentHeight + WizardForm.RunList.Height;
  end;
  if HasGuide then begin
    if ContentHeight > 0 then ContentHeight := ContentHeight + Gap;
    ContentHeight := ContentHeight + GuideButton.Height;
  end;
  Top := (WizardForm.FinishedPage.ClientHeight - ContentHeight) div 2;
  MinTop := WizardForm.FinishedHeadingLabel.Top + WizardForm.FinishedHeadingLabel.Height + Gap;
  if Top < MinTop then Top := MinTop;
  if HasText then begin
    WizardForm.FinishedLabel.Top := Top;
    Top := Top + WizardForm.FinishedLabel.Height + Gap;
  end;
  if HasLaunch then begin
    WizardForm.RunList.Top := Top;
    Top := Top + WizardForm.RunList.Height + Gap;
  end;
  GuideButton.Top := Top;
end;

procedure ShowCompletion;
var
  Heading, Description: String;
begin
  Heading := '安装完成';
  Description := '';
  if CompletedAction = 'update' then Heading := '套件更新完成'
  else if CompletedAction = 'shortcuts' then Heading := '启动入口已设置'
  else if CompletedAction = 'supplement' then begin
    Heading := '组件补装完成';
    if AddedComponents <> '' then Description := '已补装 ' + AddedComponents + '。'
    else Description := '';
  end
  else if (CompletedAction = 'save') or (CompletedAction = 'associate') then begin
    if CompletedMappingChanged then Heading := '已设置关联播放器'
    else Heading := '已保存组件选择';
    Description := '下次打开安装程序时，将沿用这次的选择。';
  end else if CompletedAction = 'restore' then begin
    if Plan.RestoreKind = 'remove-install' then Heading := '已移除套件配置'
    else Heading := '已还原配置';
    Description := '已有播放器和个人文件会保留。';
  end else if CompletedAction = 'recover' then begin
    Heading := '已恢复到上次操作前的配置';
    Description := '请重新打开安装程序继续。';
  end;
  if ShortcutWarning <> '' then begin
    if Description <> '' then Description := Description + #13#10#13#10;
    Description := Description + ShortcutWarning;
  end;
  WizardForm.FinishedHeadingLabel.Caption := Heading;
  WizardForm.FinishedLabel.Caption := Description;
  LayoutCompletion;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  RestoreButton.Visible := False;
  if CurPageID = wpSelectDir then begin
    WizardForm.CancelButton.Visible := True;
    WizardForm.DiskSpaceLabel.Visible := False;
    if Directory <> '' then
      WizardForm.DirEdit.Text := Directory;
  end
  else if CurPageID = wpSelectComponents then
    UpdateComponentPage
  else if CurPageID = ConflictPage.ID then begin
    KeepMapping.Enabled := not Plan.MappedPlayerMissing;
    if Plan.MappedPlayerMissing then KeepMapping.Caption := '找不到原播放器，无法保留关联'
    else KeepMapping.Caption := '保留现有关联';
    KeepMapping.Checked := False;
    SwitchMapping.Checked := False;
    CurrentPlayer.Text := Plan.MappedPlayer;
    NextPlayer.Text := Plan.PlayerPath;
    UpdateConflictChoice(nil);
  end else if (CurPageID = wpInstalling) and (RequestedMode = 'Restore') and (Plan.RestoreKind = 'remove-install') then begin
    WizardForm.PageNameLabel.Caption := '移除套件配置';
    WizardForm.PageDescriptionLabel.Caption := '';
  end else if CurPageID = wpFinished then
    ShowCompletion;
  LayoutFooter;
end;

procedure DeinitializeSetup;
begin
  DraftDesktopChoices.Free;
  DraftSelections.Free;
  DraftDirectories.Free;
end;
