param([string]$SourceRoot, [string]$PackageRoot, [string]$FixtureRoot, [switch]$NoShow, [string]$UpgradeFrom, [switch]$Portable)
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathRooted($FixtureRoot) -or (Test-Path -LiteralPath $FixtureRoot)) { throw 'A new absolute fixture directory is required.' }
if ($Portable -and ($UpgradeFrom -or -not $NoShow)) { throw 'The portable fixture requires -NoShow and its own full package.' }
[void][IO.Directory]::CreateDirectory($FixtureRoot)
$script:fixtureRoot = $FixtureRoot
$script:fixtureTarget = Join-Path $FixtureRoot '配置 空格/长路径用于检查换行与完整选择/portable_config'
[void][IO.Directory]::CreateDirectory($script:fixtureTarget)
$script:fixturePlayer = Join-Path $FixtureRoot 'mpvnet.exe'
[IO.File]::WriteAllText($script:fixturePlayer, 'Fixture only; never execute.')
$env:MPVNET_HOME = $script:fixtureTarget
if ($Portable) {
    $script:fixtureConflict = Join-Path $FixtureRoot '已占用'
    [void][IO.Directory]::CreateDirectory($script:fixtureConflict)
    [IO.File]::WriteAllText((Join-Path $script:fixtureConflict '保留.txt'), 'Keep original contents.')
    $script:fixtureInstall = Join-Path $FixtureRoot '全新 便携播放器'
    $script:fixtureFolderChoice = $script:fixtureConflict
    $script:fixtureLauncher = Join-Path $script:fixtureInstall 'Play.cmd'
    $script:fixtureInstalledPlayer = Join-Path $script:fixtureInstall 'player\mpvnet.exe'
}
function Get-FixtureFingerprint([string]$Root = $script:fixtureTarget) {
    if (-not (Test-Path -LiteralPath $Root)) { return '' }
    $items=Get-ChildItem -LiteralPath $Root -File -Recurse -Force | Sort-Object FullName
    return (@($items|ForEach-Object {$_.FullName.Substring($Root.Length)+':'+(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}) -join "`n")
}
$script:expectedNoticePath = Join-Path $PackageRoot 'docs/upgrade-notice.txt'
$script:expectedNotice = if (Test-Path -LiteralPath $script:expectedNoticePath) {
    [IO.File]::ReadAllText($script:expectedNoticePath).Trim().Replace("`r`n", "`n")
} else { '' }
if($UpgradeFrom) {
    Import-Module (Join-Path $SourceRoot 'tools/maintenance.psm1') -Force
    & (Get-Module maintenance) {Set-Item Function:script:Get-MaintenanceRunningPlayers {@()}}
    [IO.File]::WriteAllText((Join-Path $script:fixtureTarget 'mpvnet-user.json'),' {"schema":1,"shortcuts":{},"settings":{"sub-scale":1.2},"future":{"keep":true}} ')
    $seed=@{PlayerPath=$script:fixturePlayer;PackageRoot=$UpgradeFrom;BackupRoot=(Join-Path $FixtureRoot 'backups')}
    $seedPlan=Get-KitMaintenancePlan @seed
    [void](Invoke-KitMaintenance @seed -Operation Apply -ExpectedPlanToken $seedPlan.planToken)
    $script:upgradeBaseline=Get-FixtureFingerprint
}
$script:fixtureChecks = New-Object 'System.Collections.Generic.List[string]'
$script:fixtureError = ''; $script:fixtureStage = 0; $script:fixtureWatchedStage = -1
$script:fixtureStageWatch = [Diagnostics.Stopwatch]::StartNew()
function Assert-Fixture($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
# Only modal answers are simulated. No external input injection or UI Automation is used.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
public static class FixtureMessageBox {
    public static System.Windows.Forms.DialogResult Answer = System.Windows.Forms.DialogResult.No;
    public static int Confirmations;
    public static bool Hidden;
    public static bool DefaultCancel = true;
    public static string LastMessage = "";
    public static string LastDetails = "";
    public static bool ClosingCancelled(System.Windows.Forms.Form owner) {
        var args=new System.Windows.Forms.FormClosingEventArgs(System.Windows.Forms.CloseReason.UserClosing,false);
        typeof(System.Windows.Forms.Form).GetMethod("OnFormClosing",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(owner,new object[]{args});
        return args.Cancel;
    }
    public static System.Windows.Forms.DialogResult ShowConfirmation(object value, System.Windows.Forms.Form owner) {
        Confirmations++;
        var dialog=(System.Windows.Forms.Form)value;
        var type=value.GetType();
        var cancel=(System.Windows.Forms.Button)type.GetField("CancelAction").GetValue(value);
        var accept=(System.Windows.Forms.Button)type.GetField("ConfirmButton").GetValue(value);
        LastMessage=((System.Windows.Forms.TextBox)type.GetField("MessageText").GetValue(value)).Text;
        LastDetails=((System.Windows.Forms.TextBox)type.GetField("DetailsText").GetValue(value)).Text;
        DefaultCancel &= object.ReferenceEquals(dialog.AcceptButton,cancel) && object.ReferenceEquals(dialog.CancelButton,cancel);
        var button=Answer==System.Windows.Forms.DialogResult.Yes ? accept : cancel;
        if(Hidden) {
            dialog.PerformLayout();
            typeof(System.Windows.Forms.Button).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(button,new object[]{System.EventArgs.Empty});
            return dialog.DialogResult;
        }
        using(var timer=new System.Windows.Forms.Timer()) {
            timer.Interval=50;timer.Tick+=delegate {timer.Stop();button.PerformClick();};timer.Start();
            return dialog.ShowDialog(owner);
        }
    }
    public static System.Windows.Forms.DialogResult Show(params object[] args) {
        if (args.Length > 3 && args[3].ToString() == "YesNo") { Confirmations++; return Answer; }
        if (args.Length > 3 && args[3].ToString() == "OKCancel") {
            Confirmations++;
            return Answer == System.Windows.Forms.DialogResult.Yes ? System.Windows.Forms.DialogResult.OK : System.Windows.Forms.DialogResult.Cancel;
        }
        return System.Windows.Forms.DialogResult.OK;
    }
}
'@
[FixtureMessageBox]::Hidden = [bool]$NoShow
function Invoke-FixtureClick([Windows.Forms.Button]$Button) {
    $method=[Windows.Forms.Button].GetMethod('OnClick',[Reflection.BindingFlags]'Instance,NonPublic')
    [void]$method.Invoke($Button,@([EventArgs]::Empty))
}
function Show-FixtureFolder([Windows.Forms.FolderBrowserDialog]$Dialog) {
    Assert-Fixture $Dialog.ShowNewFolderButton 'Folder picker cannot create a new folder'
    $Dialog.SelectedPath = $script:fixtureFolderChoice
    return [Windows.Forms.DialogResult]::OK
}
function Show-FixturePlayer([Windows.Forms.OpenFileDialog]$Dialog) {
    Assert-Fixture ($Dialog.CheckFileExists -and $Dialog.Filter.EndsWith('|mpvnet.exe')) 'Existing player picker does not constrain the selection'
    $Dialog.FileName = $script:fixturePlayer
    return [Windows.Forms.DialogResult]::OK
}
$script:visibleState=[Windows.Forms.Control].GetMethod('GetState',[Reflection.BindingFlags]'Instance,NonPublic')
function Paint-FixtureControl($Control,$Bitmap,$Window,[Drawing.Rectangle]$Clip) {
    if($Control -ne $Window -and -not $script:visibleState.Invoke($Control,@(2))){return}
    if($Control.Width -lt 1 -or $Control.Height -lt 1){return}
    $Control.PerformLayout();[void]$Control.Handle
    $point=if($Control -eq $Window){[Drawing.Point]::Empty}else{$Window.PointToClient($Control.Parent.PointToScreen($Control.Location))}
    $surface=New-Object Drawing.Bitmap($Control.Width,$Control.Height)
    try {
        $Control.DrawToBitmap($surface,(New-Object Drawing.Rectangle(0,0,$Control.Width,$Control.Height)))
        $graphics=[Drawing.Graphics]::FromImage($Bitmap)
        try {$graphics.SetClip($Clip);$graphics.DrawImageUnscaled($surface,$point)}finally{$graphics.Dispose()}
    } finally {$surface.Dispose()}
    $client=$Window.PointToClient($Control.PointToScreen([Drawing.Point]::Empty))
    $childClip=[Drawing.Rectangle]::Intersect($Clip,(New-Object Drawing.Rectangle($client,$Control.ClientSize)))
    for($i=$Control.Controls.Count-1;$i -ge 0;$i--){Paint-FixtureControl $Control.Controls[$i] $Bitmap $Window $childClip}
}
function Paint-FixtureWindow($Window,$Bitmap) {
    # Native children may be lazily created while their root remains hidden.
    function Prepare-FixtureControl($Control) {
        [void]$Control.Handle
        foreach($child in $Control.Controls){Prepare-FixtureControl $child}
        $Control.PerformLayout()
    }
    Prepare-FixtureControl $Window
    Paint-FixtureControl $Window $Bitmap $Window (New-Object Drawing.Rectangle(0,0,$Bitmap.Width,$Bitmap.Height))
}
function Show-FixtureConfirmation($Dialog,$Owner) {
    if(-not $script:confirmationGuardChecked) {
        $script:confirmationGuardChecked=$true
        Assert-Fixture $script:confirming 'Owner did not enter confirmation state'
        $actions = if ($Portable) {
            @($script:componentPage.Browse, $script:componentPage.Details, $script:componentPage.Restore, $script:componentPage.Primary)
        } else { @($script:playerBrowse, $script:recheckButton, $script:restoreButton, $script:installButton) }
        foreach ($action in $actions) { Assert-Fixture (-not $action.Enabled) "Owner action '$($action.Text)' enabled during confirmation" }
        if ($Portable) {
            foreach ($option in $script:componentPage.Options.Values) {
                Assert-Fixture (-not $option.Enabled) "Component '$($option.AccessibleName)' enabled during confirmation"
            }
        }
        $before=[FixtureMessageBox]::Confirmations
        if ($Portable) {
            Invoke-FixtureClick $script:componentPage.Restore
            Invoke-FixtureClick $script:componentPage.Primary
        } else { Invoke-FixtureClick $script:installButton }
        Assert-Fixture ([FixtureMessageBox]::Confirmations -eq $before -and -not $script:busy) 'Repeated confirmation was not blocked'
        Assert-Fixture ([FixtureMessageBox]::ClosingCancelled($Owner)) 'Owner closed during confirmation'
    }
    if($NoShow) {
        $Dialog.Owner=$Owner;[void]$Dialog.Handle;$Dialog.PerformLayout()
        $bitmap=New-Object Drawing.Bitmap($Dialog.Width,$Dialog.Height)
        try {
            Paint-FixtureWindow $Dialog $bitmap
            $bitmap.Save((Join-Path $script:fixtureRoot ('confirm-'+[FixtureMessageBox]::Confirmations+'.png')),[Drawing.Imaging.ImageFormat]::Png)
        }finally{$bitmap.Dispose()}
    }
    return [FixtureMessageBox]::ShowConfirmation($Dialog,$Owner)
}
$sourcePath=Join-Path $SourceRoot 'tools/installer.ps1'
# Match powershell.exe -File decoding before the in-memory event hooks below.
$parseErrors=$null
[void][System.Management.Automation.Language.Parser]::ParseFile($sourcePath,[ref]$null,[ref]$parseErrors)
if($parseErrors.Count){throw ('Installer file cannot be parsed: '+($parseErrors.Message -join '; '))}
$source = [IO.File]::ReadAllText($sourcePath)
$source = $source.Replace('[Windows.Forms.MessageBox]::Show', '[FixtureMessageBox]::Show')
$source = $source.Replace('$confirmation.ShowDialog($script:form)', '(Show-FixtureConfirmation $confirmation $script:form)')
if ($Portable) {
    $source = $source.Replace('$folder.ShowDialog($script:form)', '(Show-FixtureFolder $folder)')
    $homeImport = 'Import-Module $HomeModule -Force'
    if (-not $source.Contains($homeImport)) { throw 'Installer preference isolation hook missing.' }
    $isolatedHome = @'
Import-Module $HomeModule -Force
                & (Get-Module installer-home) {
                    param($Root)
                    $script:userRoot = Join-Path $Root 'isolated-app-data'
                    Set-Item Function:script:Get-KitWebPlan {
                        [pscustomobject]@{ needed=$true; conflict=$false; mapped=''; ready=$false;
                            command=''; handlerHash=''; configHash=''; old=''; adapterHash=''; installedAdapterHash=''; boundTarget=''; needsRuntime=$false; adapterOccupied=$false }
                    }
                    Set-Item Function:script:Install-KitWebConnection { throw 'A window test must never register a protocol.' }
                } $Backup
'@
    $source = $source.Replace($homeImport, $isolatedHome.Trim())
}
if($NoShow) {
    $source=$source.Replace('$script:form.DrawToBitmap($bitmap, (New-Object Drawing.Rectangle(0, 0, $script:form.Width, $script:form.Height)))','Paint-FixtureWindow $script:form $bitmap')
}
# Keep this isolated event fixture independent of any real user playback.
$source = $source.Replace('Import-Module $Module -Force', 'Import-Module $Module -Force; & (Get-Module maintenance) { Set-Item Function:script:Get-MaintenanceRunningPlayers { @() } }')
$hook = @'
    $script:fixtureTimer = New-Object Windows.Forms.Timer
    $script:fixtureTimer.Interval = 100
    $script:fixtureTimer.Add_Tick({
        try {
            if ($script:fixtureError) {
                if (-not $script:busy) { $script:fixtureTimer.Stop(); $script:form.Close() }
                return
            }
            if ($script:fixtureWatchedStage -ne $script:fixtureStage) {
                $script:fixtureWatchedStage = $script:fixtureStage
                $script:fixtureStageWatch.Restart()
            }
            if ($script:fixtureStageWatch.Elapsed.TotalSeconds -gt 90) {
                throw "Timed out at installer stage $($script:fixtureStage) after operation '$($script:operation)'."
            }
            if ($script:busy -or $script:componentPlanPending) { return }
            $script:form.PerformLayout();$footer.PerformLayout()
            if (-not $Portable) {
                Assert-Fixture ($script:installButton.Right -eq $footer.ClientSize.Width-(ConvertTo-InstallerPixels 28)) 'Primary action is not right aligned'
                Assert-Fixture ($script:restoreButton.Left -eq (ConvertTo-InstallerPixels 28)) 'Restore action is not left aligned'
                if($script:visibleState.Invoke($script:recheckButton,@(2))){
                    Assert-Fixture ($script:recheckButton.Right -lt $script:installButton.Left) 'Primary and recheck overlap'
                    if($script:visibleState.Invoke($script:restoreButton,@(2))){Assert-Fixture ($script:restoreButton.Right -lt $script:recheckButton.Left) 'Restore and recheck overlap'}
                }
            }
            $SnapshotPath = Join-Path $script:fixtureRoot ("stage-$($script:fixtureStage).png")
            $script:snapshotTaken = $false
            if ($Portable) {
                $page = $script:componentPage
                switch ($script:fixtureStage) {
                    0 {
                        Assert-Fixture ($script:portablePackage -and $page.Browse.Enabled) 'Full package did not offer the single directory selector'
                        Start-ComponentCheck
                    }
                    1 {
                        Assert-Fixture ($script:resultState -eq 'blocked' -and $page.DirectoryPath.Text -eq $script:fixtureConflict -and $page.Browse.Enabled) 'Occupied directory did not permit choosing another location'
                        Assert-Fixture ($script:logBox.Text.Contains('保留.txt')) 'Occupied file missing from diagnostics'
                        Save-InstallerSnapshot
                        $script:fixtureFolderChoice = $script:fixtureInstall
                        Invoke-FixtureClick $page.Browse
                    }
                    2 {
                        Assert-Fixture ($script:plan.action -eq 'install-player' -and $page.Primary.Enabled -and $page.DirectoryPath.Text -eq $script:fixtureInstall) 'New player plan or directory preview missing'
                        foreach ($id in $script:componentKeys) { Assert-Fixture $page.Options[$id].Checked 'First install did not select all components' }
                        Save-InstallerSnapshot
                        foreach ($id in @('ffmpeg','python','ytdlp','web')) { $page.Options[$id].Checked = $false }
                    }
                    3 {
                        Assert-Fixture ($page.Primary.Enabled -and -not $script:plan.selection.web -and -not $script:plan.selection.ffmpeg -and
                            -not $script:plan.selection.python -and -not $script:plan.selection.ytdlp) 'The test may only apply with every optional component deselected'
                        $script:fixtureChecks.Add('single directory selector, occupied folder rejected, empty folder defaults to all components, preview-only deselection')
                        Invoke-FixtureClick $page.Primary
                    }
                    4 {
                        Assert-Fixture ($script:resultState -eq 'completed' -and $page.LauncherPath.Text -eq $script:fixtureLauncher -and
                            [IO.File]::Exists($script:fixtureLauncher) -and [IO.File]::Exists($script:fixtureInstalledPlayer)) 'Full install paths are missing'
                        Save-InstallerSnapshot
                        $script:fixtureChecks.Add('full install through the actual worker, visible launch path, optional programs and protocol skipped')
                        $script:componentSelection = $null; $script:componentResult = $null
                        Set-ComponentView 'home'; Start-ComponentCheck
                    }
                    5 {
                        Assert-Fixture ($script:plan.action -eq 'close' -and $script:plan.canRestore -and $page.Restore.Enabled -and
                            $page.PreviousSelection.Text -eq '沿用上次选择') 'Same-version options or restore state missing'
                        Save-InstallerSnapshot
                        $configBeforeCancel = Get-FixtureFingerprint $script:plan.target
                        $confirmations = [FixtureMessageBox]::Confirmations
                        [FixtureMessageBox]::Answer = [Windows.Forms.DialogResult]::No
                        Invoke-FixtureClick $page.Restore
                        Assert-Fixture ([FixtureMessageBox]::Confirmations -eq ($confirmations + 1) -and -not $script:busy -and
                            [FixtureMessageBox]::DefaultCancel -and $script:plan.canRestore -and
                            (Get-FixtureFingerprint $script:plan.target) -ceq $configBeforeCancel) 'Canceling Restore changed configuration, started work, or skipped the confirmation'
                        [FixtureMessageBox]::Answer = [Windows.Forms.DialogResult]::Yes
                        Invoke-FixtureClick $page.Restore
                    }
                    6 {
                        Assert-Fixture ($script:plan.action -eq 'install' -and -not $script:plan.canRestore) 'Kit configuration was not restored'
                        Assert-Fixture (-not @(Get-ChildItem -LiteralPath $script:plan.target -Recurse -Force -File).Count) 'Configuration restore left files in the original empty configuration'
                        Assert-Fixture ([IO.File]::Exists($script:fixtureLauncher) -and [IO.File]::Exists($script:fixtureInstalledPlayer)) 'Configuration restore removed the launcher or player'
                        Assert-Fixture ([IO.File]::ReadAllText((Join-Path $script:fixtureConflict '保留.txt')) -eq 'Keep original contents.') 'Occupied directory changed'
                        $script:fixtureChecks.Add('confirmation locks the owner; cancellation preserves configuration; confirmed restore removes installed configuration and preserves the player, launcher and conflicting directory')
                        $script:fixtureTimer.Stop(); $script:form.Close()
                    }
                }
                $script:fixtureStage++
                return
            }
            if($UpgradeFrom) {
                switch($script:fixtureStage) {
                    0 {Set-InstallSelection $script:fixturePlayer;Start-AutomaticCheck;$script:fixtureStage++}
                    1 {
                        Assert-Fixture ($script:plan.action -eq 'update' -and $script:installButton.Enabled) 'Upgrade state missing'
                        Save-InstallerSnapshot
                        $backupBeforeCancel=Get-FixtureFingerprint (Join-Path $script:fixtureRoot 'backups')
                        [FixtureMessageBox]::Answer=[Windows.Forms.DialogResult]::No
                        Invoke-FixtureClick $script:installButton
                        Assert-Fixture (-not $script:busy -and (Get-FixtureFingerprint) -ceq $script:upgradeBaseline) 'Update cancel wrote files'
                        Assert-Fixture ((Get-FixtureFingerprint (Join-Path $script:fixtureRoot 'backups')) -ceq $backupBeforeCancel) 'Update cancel changed backups'
                        if($script:expectedNotice) {
                            Assert-Fixture ($script:plan.releaseNotice.Replace("`r`n","`n") -ceq $script:expectedNotice) 'Plan lost packaged upgrade notice'
                            Assert-Fixture ([FixtureMessageBox]::LastMessage.Replace("`r`n","`n").Contains($script:expectedNotice)) 'Upgrade notice missing from confirmation'
                        }
                        Assert-Fixture ([FixtureMessageBox]::DefaultCancel) 'Update confirmation lost default cancel'
                        [FixtureMessageBox]::Answer=[Windows.Forms.DialogResult]::Yes
                        Invoke-FixtureClick $script:installButton;$script:fixtureStage++
                        $script:fixtureChecks.Add('update confirmation contains release notice, cancel preserves all files, real apply started')
                    }
                    2 {
                        Assert-Fixture ($script:plan.canRestore -and $script:plan.restoreKind -eq 'restore-version') 'Update restore state missing'
                        Assert-Fixture ((Get-FixtureFingerprint) -cne $script:upgradeBaseline) 'Update did not change runtime files'
                        Save-InstallerSnapshot
                        $beforeRestore=Get-FixtureFingerprint
                        $backupBeforeCancel=Get-FixtureFingerprint (Join-Path $script:fixtureRoot 'backups')
                        [FixtureMessageBox]::Answer=[Windows.Forms.DialogResult]::No
                        Invoke-FixtureClick $script:restoreButton
                        Assert-Fixture (-not $script:busy -and (Get-FixtureFingerprint) -ceq $beforeRestore) 'Restore cancel wrote files'
                        Assert-Fixture ((Get-FixtureFingerprint (Join-Path $script:fixtureRoot 'backups')) -ceq $backupBeforeCancel) 'Restore cancel changed backups'
                        if($script:expectedNotice) { Assert-Fixture (-not [FixtureMessageBox]::LastMessage.Replace("`r`n","`n").Contains($script:expectedNotice)) 'Restore unexpectedly shows upgrade notice' }
                        [FixtureMessageBox]::Answer=[Windows.Forms.DialogResult]::Yes
                        Invoke-FixtureClick $script:restoreButton;$script:fixtureStage++
                    }
                    3 {
                        Assert-Fixture ((Get-FixtureFingerprint) -ceq $script:upgradeBaseline) 'Restore did not recover exact old runtime, receipt and user JSON'
                        Save-InstallerSnapshot
                        $script:fixtureChecks.Add('restore confirmation cancel, real restore to old package, exact receipt and raw user JSON preserved')
                        $script:fixtureTimer.Stop();$script:form.Close()
                    }
                }
                return
            }
            switch ($script:fixtureStage) {
                0 {
                    Assert-Fixture ([MpvnetInstallerDpi]::GetAwarenessFromDpiAwarenessContext([MpvnetInstallerDpi]::GetWindowDpiAwarenessContext($script:form.Handle)) -eq 1) 'Installer is not system DPI aware'
                    $area = [Windows.Forms.Screen]::FromControl($script:form).WorkingArea
                    Assert-Fixture ($script:form.Width -le $area.Width -and $script:form.Height -le $area.Height) 'Initial window exceeds working area'
                    Assert-Fixture ($script:resultState -eq 'idle' -and $script:primaryMode -eq 'browse' -and $script:installButton.Enabled -and -not $script:recheckButton.Enabled) 'Initial primary action is not player selection'
                    Save-InstallerSnapshot
                    $script:fixtureChecks.Add('initial DPI awareness and scaled metrics, player selection primary action, disabled recheck, native form snapshot')
                    Set-InstallSelection $script:fixturePlayer
                    Start-AutomaticCheck; $script:fixtureStage++
                }
                1 {
                    Assert-Fixture ($script:resultState -eq 'ready' -and $script:installButton.Enabled -and $script:recheckButton.Enabled) 'Ready state missing'
                    Assert-Fixture ($script:targetBox.Text -eq $script:fixtureTarget.Replace('/', '\') -and $script:targetBox.ReadOnly -and $script:targetBox.Multiline -and $script:targetBox.WordWrap) 'Full selectable target missing'
                    Save-InstallerSnapshot
                    $area=[Windows.Forms.Screen]::FromControl($script:form).WorkingArea
                    $script:form.Top=$area.Bottom-$script:form.Height
                    $collapsedHeight=$script:form.Height
                    Invoke-FixtureClick $script:detailsButton
                    Assert-Fixture (($NoShow -or $script:logBox.Visible) -and $script:detailsExpanded) 'Details did not expand'
                    Assert-Fixture ($script:form.Bottom -le $area.Bottom -and $script:form.Top -ge $area.Top) 'Expanding details pushed actions off screen'
                    $SnapshotPath = Join-Path $script:fixtureRoot 'details.png'; $script:snapshotTaken = $false; Save-InstallerSnapshot
                    Invoke-FixtureClick $script:detailsButton
                    Assert-Fixture (-not $script:logBox.Visible -and $script:form.Height -eq $collapsedHeight) 'Details did not collapse and restore window height'
                    $script:fixtureChecks.Add('ready target, details expand/collapse using real button handlers')
                    Invoke-FixtureClick $script:installButton
                    Assert-Fixture (-not $script:busy -and -not $script:installed -and [FixtureMessageBox]::Confirmations -eq 1) 'Simulated No did not cancel'
                    Assert-Fixture ([FixtureMessageBox]::DefaultCancel -and [FixtureMessageBox]::LastMessage.Contains($script:targetBox.Text) -and [FixtureMessageBox]::LastDetails.Contains($script:fixturePlayer)) 'Real confirmation lost default cancel, target or full details'
                    if($script:expectedNotice) { Assert-Fixture ([FixtureMessageBox]::LastDetails.Replace("`r`n","`n").Contains($script:expectedNotice)) 'Fresh install details lost upgrade notice' }
                    [IO.File]::WriteAllText((Join-Path $script:fixtureTarget 'unknown.txt'), 'preserve unknown fixture')
                    Invoke-FixtureClick $script:recheckButton; $script:fixtureStage++
                }
                2 {
                    Assert-Fixture ($script:resultState -eq 'blocked' -and -not $script:installButton.Enabled -and $script:recheckButton.Enabled) 'Unknown file did not block GUI'
                    Assert-Fixture (-not $script:detailsExpanded -and $script:logBox.Text.Contains('unknown.txt') -and $script:playerBox.Text -eq $script:fixturePlayer) 'Blocked state lost collapsed diagnostics/player'
                    $script:form.Size = $script:form.MinimumSize
                    Save-InstallerSnapshot
                    $script:fixtureChecks.Add('unknown refusal, preserved selection, minimum window, disabled apply')
                    [IO.File]::Move((Join-Path $script:fixtureTarget 'unknown.txt'), (Join-Path $script:fixtureRoot 'preserved-unknown.txt'))
                    Invoke-FixtureClick $script:recheckButton; $script:fixtureStage++
                }
                3 {
                    Assert-Fixture ($script:resultState -eq 'ready') 'Recheck did not recover'
                    $env:MPVNET_HOME = Join-Path $script:fixtureRoot 'other-target'
                    [void][IO.Directory]::CreateDirectory($env:MPVNET_HOME)
                    [FixtureMessageBox]::Answer = [Windows.Forms.DialogResult]::Yes
                    Invoke-FixtureClick $script:installButton; $script:fixtureStage++
                }
                4 {
                    Assert-Fixture ($script:resultState -eq 'blocked' -and $null -eq $script:plan) 'Stale target did not invalidate GUI plan'
                    Assert-Fixture (@([IO.Directory]::EnumerateFileSystemEntries($script:fixtureTarget)).Count -eq 0 -and @([IO.Directory]::EnumerateFileSystemEntries($env:MPVNET_HOME)).Count -eq 0) 'Stale GUI target wrote files'
                    Save-InstallerSnapshot
                    $script:fixtureChecks.Add('changed environment refused through install handler; both targets untouched')
                    $env:MPVNET_HOME = $script:fixtureTarget
                    Assert-Fixture ($script:primaryMode -eq 'check' -and $script:installButton.Enabled) 'Failure primary action did not offer recheck'
                    Invoke-FixtureClick $script:installButton; $script:fixtureStage++
                }
                5 {
                    Assert-Fixture ($script:resultState -eq 'ready') 'Final recheck not ready'
                    Invoke-FixtureClick $script:installButton; $script:fixtureStage++
                }
                6 {
                    Assert-Fixture ($script:installed -and $script:primaryMode -eq 'finish' -and $script:installButton.Enabled -and $script:playerBrowse.Enabled -and $script:restoreButton.Enabled) 'Completion controls invalid'
                    Assert-Fixture ($script:plan.action -eq 'current' -and $script:plan.canRestore) 'Completion did not refresh restore state'
                    Save-InstallerSnapshot
                    $script:fixtureChecks.Add('confirmed install handler, actual isolated install, completed controls')
                    Invoke-FixtureClick $script:restoreButton; $script:fixtureStage++
                }
                7 {
                    Assert-Fixture (-not $script:plan.canRestore -and $script:plan.action -eq 'install' -and $script:installButton.Enabled -and -not $script:restoreButton.Enabled) 'Restore did not refresh install state'
                    Assert-Fixture (@([IO.Directory]::EnumerateFiles($script:fixtureTarget, '*', [IO.SearchOption]::AllDirectories)).Count -eq 0) 'New install rollback left files in target'
                    Save-InstallerSnapshot
                    $script:fixtureChecks.Add('restore confirmation handler, real rollback, preserved completion result and refreshed actions')
                    $script:fixtureTimer.Stop(); Invoke-FixtureClick $script:installButton
                    Assert-Fixture (-not $script:busy -and @([IO.Directory]::EnumerateFiles($script:fixtureTarget, '*', [IO.SearchOption]::AllDirectories)).Count -eq 0) 'Finish started a new write'
                }
            }
        } catch {
            $script:fixtureError = $_.Exception.ToString()
            $script:fixtureUiError = $script:logBox.Text
            if (-not $script:busy) { $script:fixtureTimer.Stop(); $script:form.Close() }
        }
    })
    $script:fixtureTimer.Start()
'@
$needle = '    try { [void]$script:form.ShowDialog() }'
if (-not $source.Contains($needle)) { throw 'Installer test hook missing; review harness against source.' }
$source = $source.Replace($needle, $hook + "`n" + $needle)
if($NoShow) {
    $hiddenRun = @'
    try {
        [void]$script:form.Handle
        $script:fixtureContext = New-Object Windows.Forms.ApplicationContext
        $script:form.Add_FormClosed({ $script:fixtureContext.ExitThread() })
        [Windows.Forms.Application]::Run($script:fixtureContext)
    }
'@
    $source=$source.Replace($needle,$hiddenRun)
}
# Supply source directory because ScriptBlock.Create has no file-backed PSScriptRoot.
$source = $source.Replace('$PSScriptRoot', ("'" + (Join-Path $SourceRoot 'tools').Replace("'", "''") + "'"))
$installerArguments = @{ PackageRoot = $PackageRoot; BackupRoot = (Join-Path $FixtureRoot 'backups') }
if ($Portable) { $installerArguments.InstallDirectory = $script:fixtureConflict }
& ([scriptblock]::Create($source)) @installerArguments
if ($script:fixtureTimer) { $script:fixtureTimer.Dispose() }
if ($script:fixtureContext) { $script:fixtureContext.Dispose() }
$report = [ordered]@{ checks = $script:fixtureChecks.ToArray(); error = $script:fixtureError; uiError=$script:fixtureUiError; noShow=[bool]$NoShow; confirmation = 'real custom confirmation controls with simulated button events'; input = 'in-process control events; no physical input'; source = (Join-Path $SourceRoot 'tools/installer.ps1') }
[IO.File]::WriteAllText((Join-Path $FixtureRoot 'result.json'), ($report | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))
if ($script:fixtureError) { throw $script:fixtureError }
Write-Output ($report | ConvertTo-Json -Depth 8)
