param([string]$SourceRoot, [string]$FixtureRoot, [string]$CopyPath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$source = [IO.File]::ReadAllText((Join-Path $SourceRoot 'tools/installer.ps1'))
$modulePath = Join-Path $FixtureRoot 'installer-home.psm1'
$backend = @'
function Get-KitInstallerDirectory { Join-Path $PSScriptRoot 'Default' }
function Get-KitInstallerPlan([string]$InstallDirectory, [string]$PackageRoot, [string]$BackupRoot, [hashtable]$Selection) {
    $full = @{ ffmpeg=$true; python=$true; ytdlp=$true; web=$true; bilibili=$true; youtube=$true }
    $associate = (Split-Path -Leaf $InstallDirectory) -eq 'Associate'
    $current = (Split-Path -Leaf $InstallDirectory) -in @('Current','Associate')
    $update = (Split-Path -Leaf $InstallDirectory) -eq 'Update'
    $conflict = (Split-Path -Leaf $InstallDirectory) -in @('Current','Update','Associate')
    $saved = if ($current -or $update) { $full.Clone(); } else { $null }
    if ($saved) { $saved.python = $false; $saved.web = $false }
    if (-not $Selection) { $Selection = if ($saved) { $saved.Clone() } else { $full.Clone() } }
    $changed = $false
    if ($saved) { foreach ($key in $saved.Keys) { if ($Selection[$key] -ne $saved[$key]) { $changed = $true } } }
    $action = if ($associate) { 'associate' } elseif ($current) {
            if ($Selection.python) { 'supplement' } elseif ($changed) { 'save' } else { 'close' }
        } elseif ($update) { 'update' } else { 'install-player' }
    $blocked = (Split-Path -Leaf $InstallDirectory) -eq 'Blocked' -and $Selection.web
    if ($blocked) { $action = 'blocked' }
    $mapped = if ($conflict) { Join-Path $PSScriptRoot 'Other\mpvnet.exe' } else { '' }
    $player = Join-Path $InstallDirectory 'player\mpvnet.exe'
    [ordered]@{
        mappedPlayerMissing=$associate
        reason=$(if ($blocked) { 'Deselect web to continue.' })
        action=$action; eligible=$action -notin @('close','blocked'); phase=$(if ($current) { 'current' } elseif ($update) { 'update' } else { 'empty' })
        planToken="$InstallDirectory/$action/$($Selection.ffmpeg)/$($Selection.python)/$($Selection.web)"
        directory=$InstallDirectory; playerPath=$player; launcherPath=(Join-Path $InstallDirectory 'Play.cmd')
        target=(Join-Path $InstallDirectory 'player\portable_config'); targetSource='portable'; targetExists=$current -or $update
        installedVersion=$(if ($current) { '0.7.0' } elseif ($update) { '0.6.0' } else { '' }); packageVersion='0.7.0'
        selection=$Selection; previousSelection=$saved; mappedPlayer=$mapped; mappingConflict=$conflict -and $Selection.web
        components=@{ ffmpeg='ready'; python='missing'; ytdlp=$(if ($current) { 'ready' } else { 'missing' }); deno='ready'; web='ready' }
        releaseNotice=$(if ($update) { 'Version change details.' } else { '' })
        runningProcesses=@(); warnings=@(); files=@(); canRestore=$false
    }
}
function Invoke-KitInstallerPlan([string]$InstallDirectory, [string]$PackageRoot, [string]$BackupRoot, [hashtable]$Selection,
    [string]$ExpectedPlanToken, [string]$MappingChoice, [string]$Operation) {
    $plan = Get-KitInstallerPlan $InstallDirectory $PackageRoot $BackupRoot $Selection
    if ($ExpectedPlanToken -ne $plan.planToken -or $Operation -ne 'Apply') { throw 'Unexpected apply arguments.' }
    if ($plan.mappingConflict -and $MappingChoice -notin @('keep','switch')) { throw 'Expected an explicit mapping decision.' }
    $external = $MappingChoice -eq 'keep'
    [ordered]@{
        action=$plan.action; target=$plan.target; playerPath=$plan.playerPath; launcherPath=$plan.launcherPath
        selection=$Selection; mappingChanged=(-not $external) -and $Selection.web
        mappedPlayer=$(if ($external) { $plan.mappedPlayer } elseif ($Selection.web) { $plan.playerPath })
        guidePath=$(if ($Selection.web) { Join-Path $PSScriptRoot 'guide.html' })
        installedComponents=$(if ($Selection.python) { 'Python' }); reusedComponents=$(if ($Selection.ffmpeg) { 'FFmpeg' })
    }
}
'@
[IO.File]::WriteAllText($modulePath, $backend)
$script:stage = 0; $script:ticks = 0; $script:failure = ''
$script:fixtureRoot = $FixtureRoot
$script:copyLines = New-Object 'System.Collections.Generic.List[string]'
function Assert-State([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
function Invoke-Button([Windows.Forms.Button]$Button) {
    [void][Windows.Forms.Button].GetMethod('OnClick',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($Button,@([EventArgs]::Empty))
}
function Get-Visibility([Windows.Forms.Control]$Control) {
    return [Windows.Forms.Control].GetMethod('GetState',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($Control,@(2))
}
function Read-ControlCopy([Windows.Forms.Control]$Parent) {
    foreach ($control in $Parent.Controls) {
        if (-not (Get-Visibility $control)) { continue }
        if ($control -is [Windows.Forms.CheckBox] -and $control.Parent.GetColumn($control) -eq 0) { continue }
        if ($control -is [Windows.Forms.TextBox] -and $control.Text) { '[' + $control.AccessibleName + '路径]' }
        elseif ($control.Text) { $control.Text.Replace('(&B)', '') }
        Read-ControlCopy $control
    }
}
function Save-ScreenCopy([string]$Name) {
    if (-not $CopyPath) { return }
    $script:copyLines.Add($Name)
    foreach ($line in (Read-ControlCopy $script:componentPage)) { $script:copyLines.Add($line) }
    $script:copyLines.Add('')
}
$hook = @'
    try {
        [void]$script:form.Handle
        $script:context = New-Object Windows.Forms.ApplicationContext
        $script:form.Add_FormClosed({ $script:context.ExitThread() })
        $script:probeTimer = New-Object Windows.Forms.Timer
        $script:probeTimer.Interval = 85
        $script:probeTimer.Add_Tick({
            try {
                if (++$script:ticks -gt 140) { throw 'Timed out waiting for the component installer UI.' }
                if ($script:busy -or $script:componentPlanPending) { return }
                $page = $script:componentPage
                switch ($script:stage) {
                    0 {
                        Assert-State ($page.Browse.Enabled -and $page.Primary.Enabled -and $page.Primary.Text -eq '安装') 'The default directory did not open a ready home.'
                        Assert-State (!$script:form.Visible -and $page.DirectoryPath.ReadOnly -and $page.DirectoryPath.Text.EndsWith('\Default')) 'Default destination mismatch.'
                        foreach ($option in $page.Options.Values) { Assert-State $option.Checked 'First install did not select every option.' }
                        Save-ScreenCopy '首次安装首页'
                        $page.Options['ytdlp'].Checked = $false
                        Assert-State ((Get-Visibility $page.Warning) -and -not $page.Primary.Enabled) 'YouTube warning or pending-plan protection missing.'
                        Save-ScreenCopy '首次安装缺少 yt-dlp 时'
                        $page.Options['youtube'].Checked = $false
                        Assert-State ((Get-Visibility $page.Warning) -and !$page.Warning.Text.Contains('YouTube')) 'Bilibili-only selection should still warn about missing yt-dlp.'
                        $page.Options['bilibili'].Checked = $false
                        Assert-State (!$page.Options['web'].Checked -and !(Get-Visibility $page.Warning)) 'Empty website selection did not deselect web.'
                        $page.Options['web'].Checked = $true
                        Assert-State ($page.Options['bilibili'].Checked -and $page.Options['youtube'].Checked) 'Reenabling web did not restore both sites.'
                    }
                    1 {
                        Assert-State ($script:plan.selection.web -and -not $script:plan.selection.ytdlp -and $page.Primary.Enabled) 'Rapid checkbox changes were lost.'
                        Set-ComponentDirectory (Join-Path $script:fixtureRoot 'Current'); Start-ComponentCheck
                    }
                    2 {
                        Assert-State ($page.Primary.Text -eq '关闭' -and $page.Primary.Enabled -and $page.PreviousSelection.Text -eq '沿用上次选择') 'The current release plus remembered options did not offer Close.'
                        Save-ScreenCopy '同版本沿用上次选择'
                        $page.Options['ffmpeg'].Checked = $false
                        Assert-State (($page.PreviousSelection.Text -eq '') -and $page.Retained.Text.Contains('已安装的组件会保留')) 'Summary did not respond immediately to a changed installed option.'
                    }
                    3 {
                        Assert-State ($page.Primary.Text -eq '保存选择' -and $page.Primary.Enabled) 'Selection-only change did not offer Save.'
                        Save-ScreenCopy '同版本只变更选择'
                        Invoke-Button $page.Primary
                    }
                    4 {
                        Assert-State ($page.ResultTitle.Text -eq '已保存组件选择' -and $page.Primary.Text -eq '完成' -and !(Get-Visibility $page.Guide)) 'Selection-only result is incorrect.'
                        Save-ScreenCopy '保存选择完成'
                        Set-ComponentDirectory (Join-Path $script:fixtureRoot 'Update'); Start-ComponentCheck
                    }
                    5 {
                        Assert-State ($page.Primary.Text -eq '更新' -and $page.DetailText.Text.Contains('Version change details.')) 'Update or version notice missing.'
                        Save-ScreenCopy '更新首页'
                        Set-ComponentDirectory (Join-Path $script:fixtureRoot 'Current'); Start-ComponentCheck
                    }
                    6 {
                        $page.Options['python'].Checked = $true
                        $page.Options['web'].Checked = $true
                    }
                    7 {
                        Assert-State ($page.Primary.Text -eq '补装组件') 'Missing Python did not offer supplementation.'
                        Invoke-Button $page.Primary
                        Assert-State ($script:homeView -eq 'conflict' -and !$page.Primary.Enabled -and $page.CurrentMapping.Text.EndsWith('\Other\mpvnet.exe') -and
                            $page.TargetMapping.Text.EndsWith('\Current\player\mpvnet.exe')) 'Mapping conflict must show the two paths and require a choice.'
                        Save-ScreenCopy '映射冲突'
                        Invoke-Button $page.Back
                        Assert-State ($script:homeView -eq 'home') 'Back did not return to the current draft.'
                        Invoke-Button $page.Primary
                        Assert-State (!$page.KeepMapping.Checked -and !$page.SwitchMapping.Checked) 'Mapping choice was carried into a new decision.'
                        $page.KeepMapping.Checked = $true
                        Assert-State $page.Primary.Enabled 'A mapping decision did not enable confirmation.'
                        Invoke-Button $page.Primary
                    }
                    8 {
                        Assert-State ($page.ResultTitle.Text -eq '组件补装完成' -and $page.ResultSummary.Text.Contains('Python')) 'Supplementation result did not show the installed component.'
                        Assert-State ($page.BrowserPath.Text.EndsWith('\Other\mpvnet.exe') -and (Get-Visibility $page.Guide)) 'Result did not show the actual mapping and guide.'
                        Save-ScreenCopy '补装完成并显示保留的关联'
                        Set-ComponentDirectory (Join-Path $script:fixtureRoot 'Blocked'); Start-ComponentCheck
                    }
                    9 {
                        Assert-State ($script:plan.action -eq 'blocked' -and $page.Options['web'].Enabled) 'A web component conflict must allow deselection.'
                        $page.Options['web'].Checked = $false
                    }
                    10 {
                        Assert-State ($script:plan.action -eq 'install-player' -and $page.Primary.Enabled) 'Deselecting web should unblock installation.'
                        Set-ComponentDirectory (Join-Path $script:fixtureRoot 'Associate')
                        $script:componentSelection = @{ffmpeg=$true; python=$false; ytdlp=$true; web=$true; bilibili=$true; youtube=$true}
                        Start-ComponentCheck
                    }
                    11 {
                        Assert-State ($page.Primary.Text -eq '设置关联播放器') 'A mapping-only change did not describe the operation.'
                        Save-ScreenCopy '单独设置关联播放器'
                        Invoke-Button $page.Primary
                        Assert-State (!$page.KeepMapping.Enabled -and !$page.Primary.Enabled -and $page.SwitchMapping.Enabled) 'Do not auto-switch or keep a missing player.'
                        $page.SwitchMapping.Checked = $true
                        Assert-State ($page.Primary.Text -eq '改用此播放器' -and $page.Primary.Enabled) 'Switching a mapping did not describe the selected operation.'
                        Invoke-Button $page.Primary
                    }
                    12 {
                        Assert-State ($page.ResultTitle.Text -eq '已设置关联播放器' -and $page.BrowserPath.Text.EndsWith('\Associate\player\mpvnet.exe')) 'Mapping result did not reflect the changed player.'
                        Save-ScreenCopy '单独设置关联完成'
                        $script:probeTimer.Stop()
                        Invoke-Button $page.Primary
                    }
                }
                $script:stage++
            } catch {
                $script:failure = "$($_.Exception.Message) $($_.ScriptStackTrace) $($script:logBox.Text)"
                $script:probeTimer.Stop(); $script:busy = $false; $script:form.Close()
            }
        })
        $script:probeTimer.Start()
        Start-Work 'component-check'
        [Windows.Forms.Application]::Run($script:context)
    }
'@
$needle = '    try { [void]$script:form.ShowDialog() }'
if (-not $source.Contains($needle)) { throw 'Installer fixture hook missing.' }
$source = $source.Replace($needle, $hook)
$source = $source.Replace("Join-Path `$PSScriptRoot 'installer-home.psm1'", ("'" + $modulePath.Replace("'", "''") + "'"))
$source = $source.Replace('$PSScriptRoot', ("'" + (Join-Path $SourceRoot 'tools').Replace("'", "''") + "'"))
$source = $source.Replace("try { [void][Windows.Forms.MessageBox]::Show(`$_.Exception.Message, 'mpv.net 配置包安装器', 'OK', 'Error') } catch { [Console]::Error.WriteLine(`$_.Exception.Message) }", 'throw')
try { & ([scriptblock]::Create($source)) -PackageRoot $SourceRoot }
finally {
    if ($script:probeTimer) { $script:probeTimer.Dispose() }
    if ($script:context) { $script:context.Dispose() }
}
if ($script:failure) { throw $script:failure }
Assert-State ($script:stage -eq 13) 'The component installer probe did not finish.'
if ($CopyPath) { [IO.File]::WriteAllLines($CopyPath, $script:copyLines, [Text.UTF8Encoding]::new($false)) }
