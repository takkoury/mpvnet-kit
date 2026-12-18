param(
    [Parameter(Mandatory=$true)][ValidateSet('Expand','Default','Plan','Apply','Restore','Recover','Shortcuts')][string]$Mode,
    [Parameter(Mandatory=$true)][string]$ResultPath,
    [string]$PackageRoot, [string]$InstallDirectory, [string]$SelectionCsv,
    [string]$ExpectedPlanToken, [ValidateSet('','keep','switch')][string]$MappingChoice='',
    [string]$PayloadFile, [string]$ExpectedHash, [string]$Destination, [switch]$PrepareLaunch, [switch]$CreateDesktopShortcut
)
$ErrorActionPreference='Stop'
$ids=@('ffmpeg','python','ytdlp','web','bilibili','youtube')

# Expand the same manifest-backed package for both the wizard and --extract.
# The destination must be new and its parent must already exist. Keep existing
# ancestors locked, and create each directory and each file exclusively.
function Expand-WizardPayload {
    if ($ExpectedHash -notmatch '^[a-fA-F0-9]{64}$') { throw '安装包缺少有效的校验信息。' }
    $shared=Import-Module (Join-Path $PSScriptRoot 'common.psm1') -PassThru
    if ($Destination -notmatch '^[a-zA-Z]:[\\/][^\\/]') { throw '请指定尚不存在的本地绝对目录。' }
    $raw=$Destination.TrimEnd('\','/').Substring(3).Replace('\','/')
    & $shared {param($name) Assert-KitRelative $name} $raw
    $root=Get-KitRoot $Destination
    $parent=[IO.Path]::GetDirectoryName($root)
    $locks=@{}
    Add-Type -AssemblyName System.IO.Compression
    $stream=[IO.File]::OpenRead($PayloadFile)
    try {
        $sha=[Security.Cryptography.SHA256]::Create()
        try { $digest=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') } finally { $sha.Dispose() }
        if ($ExpectedHash -ine $digest) { throw '安装文件校验失败，请重新获取安装包。' }
        $stream.Position=0
        $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read)
        try {
            if (-not $archive.GetEntry('manifest.json') -or -not $archive.GetEntry('tools/installer-home.psm1')) { throw '离线安装包不完整。' }
            if (-not [IO.Directory]::Exists($parent)) { throw '解包位置的上级目录不存在。' }
            Add-KitExistingDirectoryLocks $parent $locks
            if ([IO.Directory]::Exists($root) -or [IO.File]::Exists($root)) { throw '解包目录已存在，请选择一个尚不存在的目录。' }
            & $shared {param($path,$handles) New-KitLockedDirectory $path $handles} $root $locks
            foreach ($entry in $archive.Entries) {
                $relative=$entry.FullName.TrimEnd('/')
                $path=Get-KitPath $root $relative
                $folder=if ($entry.FullName.EndsWith('/')) { $path } else { [IO.Path]::GetDirectoryName($path) }
                if (-not $locks.ContainsKey($folder)) {
                    & $shared {param($path,$handles) New-KitLockedDirectory $path $handles} $folder $locks
                }
                if ($entry.FullName.EndsWith('/')) { continue }
                $output=[IO.File]::Open($path,'CreateNew','Write','None')
                try {
                    $inputStream=$entry.Open()
                    try { $inputStream.CopyTo($output) } finally { $inputStream.Dispose() }
                } finally { $output.Dispose() }
            }
        } finally { $archive.Dispose() }
    } finally {
        foreach ($handle in $locks.Values) { $handle.Dispose() }
        $stream.Dispose()
    }
}

function Get-SelectionCsv($Selection) {
    if ($null -eq $Selection) { return '' }
    return (@('core') + @($ids | Where-Object { $Selection[$_] })) -join ','
}
function Get-WizardPlanResult($Plan) {
    $response=[ordered]@{ok=1}
    foreach ($name in @('action','phase','directory','playerPath','mappedPlayer','launcherPath','guidePath','reason',
            'restoreKind')) {
        $response[$name]=$Plan[$name]
    }
    foreach ($name in @('eligible','canRestore','mappingConflict','mappedPlayerMissing','selectionConflict')) { $response[$name]=[int][bool]$Plan[$name] }
    $response.webAssociationPending=$response.mappingConflict
    foreach ($name in @('ffmpeg','python','ytdlp','deno','web')) {
        $response[$name+'Ready']=[int]($Plan.components[$name] -eq 'ready')
    }
    $response.token=$Plan.planToken
    $response.restoreToken=$Plan.restorePlanToken
    $response.selection=Get-SelectionCsv $Plan.selection
    $response.previousSelection=Get-SelectionCsv $Plan.previousSelection
    return $response
}

try {
    $response=[ordered]@{ok=1}
    if ($Mode -eq 'Expand') { Expand-WizardPayload }
    elseif ($Mode -eq 'Default') {
        Import-Module (Join-Path $PSScriptRoot 'common.psm1') -ErrorAction Stop
        . (Join-Path $PSScriptRoot 'installer-location.ps1')
        $response.directory=Get-KitInstallerDirectory
    } else {
        Import-Module (Join-Path $PackageRoot 'tools/installer-home.psm1') -ErrorAction Stop
        $params=@{InstallDirectory=$InstallDirectory; PackageRoot=$PackageRoot}
        if ($PSBoundParameters.ContainsKey('SelectionCsv')) {
            $selected=$SelectionCsv.Split(',')
            if ('core' -notin $selected -or @($selected | Where-Object { $_ -notin ($ids + 'core') }).Count) {
                throw '无法读取组件选择，请返回组件页后重试。'
            }
            $choice=@{}
            foreach ($id in $ids) { $choice[$id]=$id -in $selected }
            $params.Selection=$choice
        }
        if ($Mode -eq 'Plan') {
            $plan=Get-KitInstallerPlan @params
            $response=Get-WizardPlanResult $plan
            if ($PrepareLaunch -and $plan.action -eq 'close') {
                Import-Module (Join-Path $PackageRoot 'tools/installer-shortcuts.psm1')
                $response.desktopShortcutPending=[int](Test-KitDesktopShortcutPending $PackageRoot $plan.playerPath $plan.target $plan.launcherPath)
            }
        } else {
            if ($Mode -eq 'Shortcuts') {
                $plan=Get-KitInstallerPlan @params
                if (-not $CreateDesktopShortcut -or $plan.action -ne 'close' -or -not $ExpectedPlanToken -or $plan.planToken -cne $ExpectedPlanToken) {
                    throw '安装状态已变化，请重新检查。'
                }
                $report=@{action='shortcuts'; target=$plan.target; playerPath=$plan.playerPath; launcherPath=$plan.launcherPath}
                if ($plan.selection.web -and [IO.File]::Exists($plan.guidePath)) { $report.guidePath=$plan.guidePath }
            } else {
                $report=Invoke-KitInstallerPlan @params -Operation $Mode -ExpectedPlanToken $ExpectedPlanToken -MappingChoice $MappingChoice
            }
            foreach ($name in @('action','target','playerPath','mappedPlayer','launcherPath','guidePath')) { $response[$name]=$report[$name] }
            $response.directory=$InstallDirectory
            $response.mappingChanged=[int][bool]$report['mappingChanged']
            $response.installedComponents=$report['installedComponents'] -join '、'
            $response.reusedComponents=$report['reusedComponents'] -join '、'
            $offerLaunch=$PrepareLaunch -and $report.action -in @('install-player','install','update','shortcuts')
            $createDesktop=$CreateDesktopShortcut -and $Mode -in @('Apply','Shortcuts')
            if ($offerLaunch -or $createDesktop) {
                try {
                    Import-Module (Join-Path $PackageRoot 'tools/installer-shortcuts.psm1')
                    $launch=Install-KitLaunchEntries $PackageRoot $report.playerPath $report.target $report.launcherPath -CreateDesktopShortcut:$createDesktop
                    $response.shortcutWarning=$launch.shortcutWarning
                    if ($offerLaunch) {
                        $response.launchPath=$launch.launchPath
                        $response.launchArguments=$launch.launchArguments
                    }
                } catch {
                    $response.shortcutWarning='未能设置启动入口。请从播放器的安装目录启动 mpv.net。'
                    if ($createDesktop) { $response.shortcutWarning += ' 无法创建桌面快捷方式。' }
                }
            }
        }
    }
} catch {
    $response=[ordered]@{ok=0; error=$_.Exception.Message}
}

# GetIniString uses Windows' Unicode INI reader. Serialize only the known scalar
# fields, so directory names and human-readable messages remain data.
$lines=@('[result]')
foreach ($key in $response.Keys) {
    $value=([string]$response[$key] -replace '[\r\n\x00]+',' ').Trim()
    $lines+=$key+'='+$value
}
[IO.File]::WriteAllLines($ResultPath,[string[]]$lines,[Text.Encoding]::Unicode)
if (-not $response.ok) { exit 1 }
exit 0
