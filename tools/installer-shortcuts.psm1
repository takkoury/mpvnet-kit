Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$script:common = Import-Module (Join-Path $PSScriptRoot 'common.psm1') -PassThru
$script:launcherAsset = 'tools/KitPlayerLaunch.exe'

function Get-LaunchContext([string]$PackageRoot, [string]$PlayerPath, [string]$ConfigDirectory, [string]$LauncherPath) {
    $player = Get-KitPlayer $PlayerPath
    $target = Get-KitRoot $ConfigDirectory
    $native = Get-KitTargetContext -PlayerPath $player
    & $script:common { param($item) Assert-KitNoReparse $item } $target
    if ([IO.Path]::GetFileName($player) -ine 'mpvnet.exe' -or -not [IO.Directory]::Exists($target) -or $native.target -ine $target) {
        throw '找不到本次安装使用的播放器或配置目录。'
    }
    $asset = Get-KitPath $PackageRoot $script:launcherAsset
    $digest = Get-KitHash $asset
    if (-not $digest) { throw '离线安装包缺少播放器启动程序。' }
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    $playerArgument = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($player))
    $configArgument = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($target))
    return @{
        launchPath = Get-KitPath $local "mpvnet-kit/launch/$digest/KitPlayerLaunch.exe"
        launchPlayerPath = $player; launchConfigPath = $target; digest = $digest
        arguments = "$playerArgument $configArgument"
        # Leave a previously suitable direct link in place. The scoped
        # launcher is required when Play.cmd or MPVNET_HOME picks the target.
        allowDirect = $LauncherPath -ieq $player -and $native.source -in @('portable','appdata')
    }
}

function Install-LaunchProgram([string]$PackageRoot, $Launch) {
    $package = Get-KitPackage $PackageRoot
    $source = Get-KitPath $PackageRoot $script:launcherAsset
    $expected = $package.fileHashes[$script:launcherAsset]
    if (-not $expected -or $expected -cne $Launch.digest) { throw '播放器启动程序校验失败。' }
    $bytes = [IO.File]::ReadAllBytes($source)
    if ((& $script:common { param($data) Get-KitHashBytes $data } $bytes) -cne $expected) {
        throw '播放器启动程序校验失败。'
    }
    $dest = $Launch.launchPath
    $directory = [IO.Path]::GetDirectoryName($dest)
    $locks = @{}
    try {
        Add-KitExistingDirectoryLocks $directory $locks
        & $script:common { param($folder,$handles) New-KitLockedDirectory $folder $handles } $directory $locks
        if ((Get-KitHash $dest) -cne $expected) {
            try { & $script:common { param($path,$data) Write-KitFile $path $data $null } $dest $bytes }
            catch { if ((Get-KitHash $dest) -cne $expected) { throw } }
        }
    } finally { foreach ($lock in $locks.Values) { $lock.Dispose() } }
}

function Get-PlayerLinkKind($Shell, [string]$Path, $Launch) {
    if (-not [IO.File]::Exists($Path)) { return '' }
    $link = $null
    try {
        $link = $Shell.CreateShortcut($Path)
        if ($link.TargetPath -ieq $Launch.launchPath -and [string]::Equals($link.Arguments, $Launch.arguments, [StringComparison]::Ordinal)) {
            return 'launcher'
        }
        if ($Launch.allowDirect -and $link.TargetPath -ieq $Launch.launchPlayerPath -and -not $link.Arguments) {
            return 'direct'
        }
        return ''
    } catch { return '' }
    finally { if ($link) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link) } }
}

function Find-PlayerLink($Shell, [string]$Desktop, $Launch) {
    $candidate = ''
    for ($number = 0; $number -le 16; $number++) {
        $name = switch ($number) {
            0 { 'mpv.net' }
            1 { 'mpv.net (mpvnet-kit)' }
            default { "mpv.net (mpvnet-kit $number)" }
        }
        try {
            $path = Get-KitPath $Desktop ($name + '.lnk')
            if (& $script:common { param($item) Test-KitEntryExists $item } $path) {
                $kind = Get-PlayerLinkKind $Shell $path $Launch
                if ($kind) { return @{ name = $name; candidate = ''; usesLauncher = ($kind -eq 'launcher') } }
            } elseif (-not $candidate) { $candidate = $path }
        } catch { } # A reparse point or inaccessible entry is not an empty slot.
    }
    return @{ name = ''; candidate = $candidate; usesLauncher = $false }
}

function Test-KitDesktopShortcutPending([string]$PackageRoot, [string]$PlayerPath, [string]$ConfigDirectory, [string]$LauncherPath) {
    $shell = $null
    try {
        $desktop = [Environment]::GetFolderPath('DesktopDirectory')
        if (-not $desktop) { return $true }
        $launch = Get-LaunchContext $PackageRoot $PlayerPath $ConfigDirectory $LauncherPath
        $shell = New-Object -ComObject WScript.Shell
        $launcherMissing = -not (& $script:common { param($path) Test-KitEntryExists $path } $launch.launchPath)
        $slot = Find-PlayerLink $shell $desktop $launch
        return (-not $slot.name -or ($slot.usesLauncher -and $launcherMissing))
    } catch {
        # An explicit request still runs the operation so it can report a failure.
        return $true
    }
    finally { if ($shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) } }
}

function Save-PlayerLink($Shell, [string]$Desktop, $Launch) {
    $locks = @{}; $temporary = ''; $link = $null
    try {
        Add-KitExistingDirectoryLocks $Desktop $locks
        & $script:common { param($folder,$handles) New-KitLockedDirectory $folder $handles } $Desktop $locks
        $slot = Find-PlayerLink $Shell $Desktop $Launch
        if ($slot.name -or -not $slot.candidate) { return $slot.name }
        $temporary = Get-KitPath $Desktop ('.mpvnet-kit-' + [Guid]::NewGuid().ToString('N') + '.lnk')
        $link = $Shell.CreateShortcut($temporary)
        $link.TargetPath = $Launch.launchPath
        $link.Arguments = $Launch.arguments
        $link.WorkingDirectory = [IO.Path]::GetDirectoryName($Launch.launchPath)
        $link.IconLocation = $Launch.launchPlayerPath + ',0'
        $link.Description = 'mpv.net'
        $link.Save()
        & $script:common { param($item) Assert-KitNoReparse $item } $temporary
        # The move is exclusive. If another installer claimed the name,
        # inspect what it left in place rather than replacing it.
        for ($attempt = 0; $attempt -lt 2; $attempt++) {
            try {
                [IO.File]::Move($temporary, $slot.candidate)
                return [IO.Path]::GetFileNameWithoutExtension($slot.candidate)
            } catch [IO.IOException] {
                if (-not (& $script:common { param($item) Test-KitEntryExists $item } $slot.candidate)) { throw }
                $slot = Find-PlayerLink $Shell $Desktop $Launch
                if ($slot.name -or -not $slot.candidate) { return $slot.name }
            }
        }
        return ''
    } finally {
        if ($link) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link) }
        if ($temporary -and [IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
        foreach ($lock in $locks.Values) { $lock.Dispose() }
    }
}

function Install-KitLaunchEntries([string]$PackageRoot, [string]$PlayerPath, [string]$ConfigDirectory, [string]$LauncherPath,
    [switch]$CreateDesktopShortcut) {
    $launch = Get-LaunchContext $PackageRoot $PlayerPath $ConfigDirectory $LauncherPath
    Install-LaunchProgram $PackageRoot $launch
    $result = [ordered]@{ launchPath = $launch.launchPath; launchPlayerPath = $launch.launchPlayerPath; launchArguments = $launch.arguments
        launchConfigPath = $launch.launchConfigPath; desktopLink = ''; shortcutWarning = '' }
    if (-not $CreateDesktopShortcut) { return $result }
    $shell = $null
    try {
        $desktop = [Environment]::GetFolderPath('DesktopDirectory')
        if ($desktop) {
            $shell = New-Object -ComObject WScript.Shell
            $result.desktopLink = Save-PlayerLink $shell $desktop $launch
        }
    } catch { }
    finally { if ($shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) } }
    if (-not $result.desktopLink) { $result.shortcutWarning = '无法创建桌面快捷方式。' }
    return $result
}

Export-ModuleMember -Function Test-KitDesktopShortcutPending,Install-KitLaunchEntries
