Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$script:common = Import-Module (Join-Path $PSScriptRoot 'common.psm1') -PassThru
Import-Module (Join-Path $PSScriptRoot 'portable-install.psm1')
Import-Module (Join-Path $PSScriptRoot 'maintenance.psm1')
Import-Module (Join-Path $PSScriptRoot 'optional-tools.psm1')
Import-Module (Join-Path $PSScriptRoot 'browser-connection.psm1')
. (Join-Path $PSScriptRoot 'installer-location.ps1')
$script:keys = @('ffmpeg','python','ytdlp','web','bilibili','youtube')
$script:labels = @{ ffmpeg='FFmpeg'; python='Python'; ytdlp='yt-dlp'; deno='Deno'; web='URL Scheme Handler' }

function ConvertTo-InstallerSelection($Value) {
    $selection = @{}
    foreach ($key in $script:keys) {
        $flag = if ($null -eq $Value) { $true } else { $Value.$key }
        if ($flag -isnot [bool]) { throw '组件选择无法读取，请重新打开安装器。' }
        $selection[$key] = $flag
    }
    if (-not $selection.web) { $selection.bilibili=$false; $selection.youtube=$false }
    $selection.web = $selection.bilibili -or $selection.youtube
    return $selection
}
function Get-SelectedTools($Selection) {
    if ($Selection.ffmpeg) { 'ffmpeg' }
    if ($Selection.python) { 'python' }
    if ($Selection.ytdlp) { 'deno' }
}
# Old records have only the directory entered in the wizard. The installation
# root and its player subdirectory can refer to the same player. A separate
# mpvnet.exe in the parent takes precedence there, so it is not an alias.
function Get-InstallerRecords($Data, [string]$Player, [string]$Target) {
    $folder = [IO.Path]::GetDirectoryName($Player)
    $aliases = @($folder)
    if ([IO.Path]::GetFileName($folder) -ieq 'player') {
        $parent = [IO.Path]::GetDirectoryName($folder)
        if (-not [IO.File]::Exists((Join-Path $parent 'mpvnet.exe'))) { $aliases += $parent }
    }
    foreach ($record in $Data.installations) {
        if ($record.PSObject.Properties['playerPath']) {
            if ($record.playerPath -ieq $Player -and $record.target -ieq $Target) { $record }
        } elseif ($record.directory -in $aliases) {
            $record
        }
    }
}

function Get-KitInstallerPlan {
    param([string]$InstallDirectory, [string]$PackageRoot, [string]$BackupRoot='', $Selection)
    $previous = ConvertTo-InstallerSelection $null
    $view = [ordered]@{ action='blocked'; phase='blocked'; eligible=$false; reason=''; canRestore=$false; planToken=''; restorePlanToken='';
        target=''; directory=$InstallDirectory; selection=$previous; previousSelection=$null; selectionChanged=$false; playerPath=''; launcherPath='';
        mappingConflict=$false; mappedPlayer=''; components=@{}; files=@(); warnings=@(); runningProcesses=@(); installedVersion=''; packageVersion='';
        selectionConflict=$false; mappedPlayerMissing=$false; targetSource=''; targetSourceLabel=''; targetExists=$false; changedFiles=0; addedFiles=0; releaseNotice=''; guidePath='' }
    try {
        $directory = Get-KitRoot $InstallDirectory
        $view.directory = $directory
        $preferences = Get-InstallerPreferences
        $player = Get-KitPath $directory 'mpvnet.exe'
        $nested = Get-KitPath $directory 'player/mpvnet.exe'
        if (-not [IO.File]::Exists($player)) { $player=$nested }
        $target = if ([IO.File]::Exists($player)) { (Get-KitTargetContext -PlayerPath $player).target }
            else { Get-KitPath $directory 'player/portable_config' }
        $records = @(Get-InstallerRecords $preferences.data $player $target)
        $prior = $records | Select-Object -Last 1
        if ($records.Count -gt 1) {
            # Prefer the active site pair over the order of old directory keys.
            $active = @($records | Where-Object {
                $saved = ConvertTo-InstallerSelection $_.selection
                if ($saved.web) {
                    try { [bool](Get-KitBrowserGuide $target $saved -ExistingOnly) } catch { $false }
                }
            })
            if ($active.Count -eq 1) { $prior = $active[0] }
            else { $view.selectionConflict = $true }
        }
        if ($prior) { $previous = ConvertTo-InstallerSelection $prior.selection }
        $choice = if ($null -eq $Selection) { $previous.Clone() } else { ConvertTo-InstallerSelection $Selection }
        $view.selection=$choice; $view.previousSelection=if ($prior) { $previous } else { $null }
        $view.selectionChanged = $view.selectionConflict -or [bool]@($script:keys | Where-Object { $choice[$_] -ne $previous[$_] }).Count
        $argsKit = @{PackageRoot=$PackageRoot; BackupRoot=$BackupRoot; SkipResolver=(-not $choice.ytdlp)}
        if ([IO.File]::Exists($player)) {
            $base = Get-KitMaintenancePlan @argsKit -PlayerPath $player
            $view.launcherPath = $player
            if ($player -ieq $nested -and $base.targetSource -eq 'portable') {
                $launcher = Get-KitPath $directory 'Play.cmd'
                if ((Get-KitHash $launcher) -ceq (& $script:common { Get-KitHashBytes (Get-KitLauncherBytes) })) { $view.launcherPath=$launcher }
            }
        } else {
            $base = Get-KitPortablePlan @argsKit -InstallDirectory $directory
            $player=$base.playerPath; $view.launcherPath=$base.launcherPath
        }
        foreach ($key in $base.Keys) { $view[$key]=$base[$key] }
        $view.playerPath=$player
        $view['coreAction']=$base.action; $view['coreToken']=$base.planToken
        if ($base.target -and $base.target -ine $target) { throw '配置目录已变化，请重新检查。' }
        if ($base.action -eq 'blocked' -or $base.action -eq 'recover') { $view.phase=$base.action; return $view }
        $package = Get-KitPackage $PackageRoot
        $view.phase = switch ($base.action) {'install-player' {'empty'} 'install' {'bare'} 'update' {'update'} default {'current'}}
        $ids = @(Get-SelectedTools $choice)
        $missing = @()
        $parts = @($base.planToken, $preferences.hash)
        foreach ($key in $script:keys) { $parts += [int]$choice[$key] }
        $states = @{ffmpeg='missing';python='missing';deno='missing';ytdlp='missing';web='missing'}
        foreach ($id in @('ffmpeg','python','deno')) {
            try {
                $tool=Get-KitOptionalToolPlan $package $base.target $player -Ids $id
                if (-not $tool.needed) { $states[$id]='ready' }
                if ($id -in $ids) {
                    $parts += @($id,$tool.path,$tool.needed)
                    if ($tool.needed) { $missing += $id }
                }
            } catch { if ($id -in $ids) { throw }; $states[$id]='missing' }
        }
        try {
            $resolver = & $script:common { param($p,$t,$exe) Get-KitResolverPlan $p $t $exe } $package $base.target $player
            if ($resolver.needed) { if ($choice.ytdlp) { $missing += 'ytdlp' } } else { $states.ytdlp='ready' }
        } catch { if ($choice.ytdlp) { throw } }
        $associate = $false
        try {
            $web=Get-KitWebPlan $package $player $script:userRoot $base.target
            if ($web.command -and $web.ready) { $states.web='ready' }
            if ($choice.web) {
                $view['webPlan']=$web; $view.mappedPlayer=$web.mapped
                $view.mappedPlayerMissing = $web.mappedPlayerMissing
                $remembered = $prior -and $prior.PSObject.Properties['keptMapping'] -and $prior.keptMapping -ieq $web.mapped
                $associate = $web.conflict -and ($web.mappedPlayerMissing -or -not $remembered -or $view.selectionChanged -or $view.phase -ne 'current')
                $view.mappingConflict=$associate
                $parts += @($web.command,$web.handlerHash,$web.configHash,$web.old,$web.adapterHash,$web.installedAdapterHash,$web.boundTarget,$web.needsRuntime,$web.mappedPlayerMissing,$remembered)
                if ($view.phase -eq 'current') {
                    $view.guidePath = Get-KitBrowserGuide $base.target $choice -ExistingOnly
                    $parts += $view.guidePath
                    # A changed choice generates its own guide when saved.
                    if (-not $view.selectionChanged -and -not $view.guidePath) { $states.web='missing' }
                }
                if ($states.web -ne 'ready') { $missing += 'web' }
            }
        } catch { if ($choice.web) { throw } }
        $view.components=$states; $view['missing']=$missing
        if ($view.phase -eq 'current') {
            $view.action = if ($missing.Count) { 'supplement' } elseif ($associate) { 'associate' } elseif ($view.selectionChanged) { 'save' } else { 'close' }
            $view.eligible=($view.action -ne 'close')
        }
        $view.planToken = & $script:common { param($v) Get-KitTokenHash $v } $parts
    } catch {
        $view.action='blocked'; $view.phase='blocked'; $view.eligible=$false; $view.planToken=''
        $view.reason=$_.Exception.Message
    }
    return $view
}
function Save-InstallerSelection($Plan,[string]$KeptMapping) {
    $prefs=Get-InstallerPreferences
    $matching = @(Get-InstallerRecords $prefs.data $Plan.playerPath $Plan.target)
    $records = @($prefs.data.installations | Where-Object { $_ -notin $matching })
    $prefs.data.installations=$records + [pscustomobject]@{
        directory=$Plan.directory; playerPath=$Plan.playerPath; target=$Plan.target
        selection=$Plan.selection; keptMapping=$KeptMapping
    }
    $prefs.data.lastDirectory=$Plan.directory
    & $script:common { param($p,$d,$h) Write-KitFile $p (Get-KitBytes $d) $h } $prefs.path $prefs.data $prefs.hash
}

function Invoke-KitInstallerPlan {
    param([string]$InstallDirectory,[string]$PackageRoot,[string]$BackupRoot='', $Selection,[string]$ExpectedPlanToken,
        [ValidateSet('','keep','switch')][string]$MappingChoice='', [ValidateSet('Apply','Recover','Restore')][string]$Operation='Apply')
    $mutex=Enter-KitMaintenanceMutex (Get-KitPath $script:userRoot 'installer.json')
    try {
        $plan=Get-KitInstallerPlan $InstallDirectory $PackageRoot $BackupRoot $Selection
        $choice=$plan.selection
        $argsKit=@{PackageRoot=$PackageRoot; BackupRoot=$BackupRoot; SkipResolver=(-not $choice.ytdlp)}
        if ($Operation -eq 'Restore' -or $Operation -eq 'Recover') {
            return Invoke-KitMaintenance @argsKit -PlayerPath $plan.playerPath -ExpectedPlanToken $ExpectedPlanToken -Operation $Operation
        }
        if (-not $plan.eligible -or -not $ExpectedPlanToken -or $plan.planToken -cne $ExpectedPlanToken) { throw ('安装状态已变化，请重新检查。' + $plan.reason) }
        if ($plan.mappingConflict -and -not $MappingChoice) { throw '请选择网页按钮要打开的播放器。' }
        if ($plan.mappedPlayerMissing -and $MappingChoice -ne 'switch') { throw '找不到原来关联的播放器，请重新选择关联。' }
        if ($choice.web -and $plan.webPlan.adapterOccupied -and $MappingChoice -eq 'switch') {
            throw "网页启动程序的位置已有其他文件，请保留原文件并检查：$($plan.webPlan.adapter)"
        }
        $report = [ordered]@{mode='applied';action=$plan.action;target=$plan.target;playerPath=$plan.playerPath;launcherPath=$plan.launcherPath;
            installedComponents=@(); reusedComponents=@(); mappingChanged=$false; mappedPlayer=$plan.mappedPlayer; guidePath=''; selection=$choice}
        $coreResult=$null
        if ($plan.coreAction -eq 'install-player') {
            $coreResult = Invoke-KitPortableInstall @argsKit -InstallDirectory $InstallDirectory -ExpectedPlanToken $plan.coreToken
        } elseif ($plan.coreAction -in @('install','update','install-resolver')) {
            $coreResult = Invoke-KitMaintenance @argsKit -PlayerPath $plan.playerPath -ExpectedPlanToken $plan.coreToken
        }
        $targetMutex=Enter-KitMaintenanceMutex $plan.target
        try {
            $package=Get-KitPackage $PackageRoot
            $ids=@(Get-SelectedTools $choice)
            $installed=@()
            if ($ids.Count -and $plan.action -notin @('save','associate')) {
                $installed=@(Install-KitOptionalTools $package $plan.target $plan.playerPath -Ids $ids)
            }
            if ($coreResult -and $coreResult.installedResolver) { $installed += 'ytdlp' }
            foreach ($id in @('ffmpeg','python','ytdlp','deno')) {
                if ($id -notin $ids -and -not ($id -eq 'ytdlp' -and $choice.ytdlp)) { continue }
                if ($id -in $installed) { $report.installedComponents += $script:labels[$id] } else { $report.reusedComponents += $script:labels[$id] }
            }
            if ($choice.web) {
                if ($plan.webPlan.conflict -and -not $plan.mappingConflict) { $MappingChoice='keep' }
                $web=Install-KitWebConnection $package $plan.playerPath $script:userRoot $plan.webPlan $MappingChoice
                $report.mappedPlayer=$web.mapped; $report.mappingChanged=$web.changed
                if ($web.installed) { $report.installedComponents+='URL Scheme Handler' } else { $report.reusedComponents+='URL Scheme Handler' }
                if ($plan.webPlan.needsRuntime -and -not $web.installed) {
                    $report.installedComponents+='网页播放所需的 Visual C++ 运行库'
                }
                $report.guidePath=Get-KitBrowserGuide $plan.target $choice
            }
            $kept=if ($MappingChoice -eq 'keep') { $report.mappedPlayer } else { '' }
            Save-InstallerSelection $plan $kept
        } finally { Exit-KitMaintenanceMutex $targetMutex }
        return $report
    } finally { Exit-KitMaintenanceMutex $mutex }
}

Export-ModuleMember -Function Get-KitInstallerDirectory,Get-KitInstallerPlan,Invoke-KitInstallerPlan
