param([Parameter(Mandatory=$true)][string]$SourceRoot, [Parameter(Mandatory=$true)][string]$FixtureRoot, [switch]$Child)
$ErrorActionPreference = 'Stop'
$FixtureRoot = [IO.Path]::GetFullPath($FixtureRoot)
$fixtureProfile = Join-Path $FixtureRoot 'profile'
$local = Join-Path $fixtureProfile 'AppData\Local'
$roaming = Join-Path $fixtureProfile 'AppData\Roaming'
$desktop = Join-Path $fixtureProfile 'Desktop'
$programs = Join-Path $roaming 'Microsoft\Windows\Start Menu\Programs'

if (-not $Child) {
    if (Test-Path -LiteralPath $FixtureRoot) { throw 'A new fixture directory is required.' }
    foreach ($directory in @($local,$programs,$desktop)) { [void][IO.Directory]::CreateDirectory($directory) }
    $env:USERPROFILE = $fixtureProfile
    $env:LOCALAPPDATA = $local
    $env:APPDATA = $roaming
    $command = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    & $command -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -SourceRoot $SourceRoot -FixtureRoot $FixtureRoot -Child
    exit $LASTEXITCODE
}

function Assert-Test([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
$folders = @{ LocalApplicationData=$local; ApplicationData=$roaming; Programs=$programs; DesktopDirectory=$desktop }
foreach ($name in $folders.Keys) {
    Assert-Test ([Environment]::GetFolderPath($name) -ieq $folders[$name]) "The actual $name folder is outside the fixture."
}

Import-Module (Join-Path $SourceRoot 'tools/common.psm1')
Import-Module (Join-Path $SourceRoot 'tools/installer-shortcuts.psm1')
$playerRoot = Join-Path $FixtureRoot 'Program Files\中文和空格 & %TEMP%, kit'
$playerDir = Join-Path $playerRoot 'player'
$config = Join-Path $playerDir 'portable_config'
$unrelated = Join-Path $FixtureRoot 'Unrelated player'
$package = Join-Path $FixtureRoot 'package'
foreach ($folder in @($config,$unrelated,(Join-Path $package 'tools'),(Join-Path $package 'config'))) {
    [void][IO.Directory]::CreateDirectory($folder)
}
$player = Join-Path $playerDir 'mpvnet.exe'
$play = Join-Path $playerRoot 'Play.cmd'
$launchCapture = Join-Path $playerDir 'launch-capture.txt'
$fixtureLauncher = Join-Path $package 'tools\KitPlayerLaunch.exe'
Add-Type -OutputType WindowsApplication -OutputAssembly $player -TypeDefinition @'
using System;
using System.IO;
internal static class FakePlayer {
    private static void Main() {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "launch-capture.txt");
        File.WriteAllLines(path, new[] { Environment.GetEnvironmentVariable("MPVNET_HOME"), Environment.CurrentDirectory });
    }
}
'@
$digest = (Get-KitHash $player)
$source = [IO.File]::ReadAllText((Join-Path $SourceRoot 'src/player-launch/PlayerLaunch.cs'))
$source += 'internal static class PlayerIdentity { internal const string Sha256 = "' + $digest + '"; }'
Add-Type -OutputType WindowsApplication -OutputAssembly $fixtureLauncher -TypeDefinition $source -ReferencedAssemblies System,System.Windows.Forms,System.Web.Extensions
[IO.File]::WriteAllText((Join-Path $package 'config/mpv.conf'), '# test')
$manifest = @{ schema=1; version='test'; files=@(
    @{ path='config/mpv.conf'; sha256=(Get-KitHash (Join-Path $package 'config/mpv.conf')) },
    @{ path='tools/KitPlayerLaunch.exe'; sha256=(Get-KitHash $fixtureLauncher) }
) }
[IO.File]::WriteAllText((Join-Path $package 'manifest.json'), ($manifest | ConvertTo-Json -Depth 4))
$common = Get-Module common | Select-Object -First 1
[IO.File]::WriteAllBytes($play, (& $common { Get-KitLauncherBytes }))
$otherPlayer = Join-Path $unrelated 'mpvnet.exe'
[IO.File]::Copy($player,$otherPlayer)
$env:MPVNET_HOME = $unrelated
$shell = New-Object -ComObject WScript.Shell

try {
    # Occupied names belong to an independent player and must survive.
    $originalLinks = @{}
    foreach ($folder in @($programs,$desktop)) {
        $path = Join-Path $folder 'mpv.net.lnk'
        $link = $shell.CreateShortcut($path)
        $link.TargetPath = $otherPlayer
        $link.Save()
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link)
        $originalLinks[$path] = Get-KitHash $path
    }
    Assert-Test (Test-KitDesktopShortcutPending $package $player $config $play) 'The desktop link was not offered with its exact name occupied.'
    foreach ($invalid in @('', 'relative\portable_config')) {
        try {
            $null = Install-KitLaunchEntries $package $player $invalid $play
            throw 'Test expected an invalid directory refusal.'
        } catch {
            if ($_.Exception.Message -eq 'Test expected an invalid directory refusal.') { throw }
        }
    }
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $local 'mpvnet-kit/launch'))) 'Invalid configuration installed a launcher.'
    $launchOnly = Install-KitLaunchEntries $package $player $config $play
    Assert-Test ($launchOnly.launchPath -and -not $launchOnly.desktopLink -and -not $launchOnly.shortcutWarning) 'Launch-only preparation did not return a usable launcher.'
    foreach ($folder in @($programs,$desktop)) {
        Assert-Test (@(Get-ChildItem -LiteralPath $folder -Filter '*.lnk').Count -eq 1) 'Launch-only preparation added a shell link.'
    }
    $result = Install-KitLaunchEntries $package $player $config $play -CreateDesktopShortcut
    Assert-Test ($result.desktopLink -eq 'mpv.net (mpvnet-kit)' -and -not $result.shortcutWarning) 'The usable desktop fallback name was not reported.'
    Assert-Test (@(Get-ChildItem -LiteralPath $programs -Filter '*.lnk').Count -eq 1) 'Desktop opt-in added a Start menu shortcut.'
    Assert-Test ($result.launchPath.StartsWith($local + '\',[StringComparison]::OrdinalIgnoreCase)) 'Launcher did not stay in current-user writable storage.'
    Assert-Test ((Get-KitHash $result.launchPath) -ceq (Get-KitHash $fixtureLauncher)) 'Staged launcher bytes differ.'
    foreach ($path in $originalLinks.Keys) {
        Assert-Test ((Get-KitHash $path) -ceq $originalLinks[$path]) 'A shortcut for another player was replaced.'
    }
    $fallback = Join-Path $desktop ($result.desktopLink + '.lnk')
    $link = $shell.CreateShortcut($fallback)
    Assert-Test ($link.TargetPath -ieq $result.launchPath -and $link.IconLocation -match ',\s*0$' -and
        ($link.IconLocation -replace ',\s*0$') -ieq $player) 'The shortcut target or actual player icon differs.'
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link)

    # Exercise a real Shell Link rather than launching the helper directly.
    Start-Process -FilePath $fallback
    $wait = [Diagnostics.Stopwatch]::StartNew()
    while (-not [IO.File]::Exists($launchCapture) -and $wait.Elapsed.TotalSeconds -lt 12) { Start-Sleep -Milliseconds 100 }
    $seen = [IO.File]::ReadAllLines($launchCapture)
    Assert-Test ($seen[0] -ceq $config -and $seen[1] -ceq $playerDir) 'The shortcut did not pass the same scoped config as Play.cmd.'

    $hash = Get-KitHash $fallback
    Assert-Test (-not (Test-KitDesktopShortcutPending $package $player $config $play)) 'The existing fallback shortcut was not reused on reopen.'
    $repeat = Install-KitLaunchEntries $package $player $config $play -CreateDesktopShortcut
    Assert-Test ($repeat.desktopLink -eq $result.desktopLink -and (Get-KitHash $fallback) -ceq $hash) 'An unchanged link was rewritten.'
    Assert-Test (@(Get-ChildItem -LiteralPath $desktop -Filter '*.lnk').Count -eq 2) 'An unnecessary duplicate was created.'

    $menuLink = Join-Path $programs 'mpv.net.lnk'
    $menuHash = Get-KitHash $menuLink
    [IO.File]::Move($result.launchPath, (Join-Path $FixtureRoot 'launcher-held.exe'))
    Assert-Test (Test-KitDesktopShortcutPending $package $player $config $play) 'The existing desktop link concealed its missing launcher.'
    $repaired = Install-KitLaunchEntries $package $player $config $play -CreateDesktopShortcut
    Assert-Test ($repaired.launchPath -eq $result.launchPath -and (Get-KitHash $repaired.launchPath) -ceq (Get-KitHash $fixtureLauncher)) 'The original launcher was not recreated.'
    Assert-Test ((Get-KitHash $fallback) -ceq $hash -and (Get-KitHash $menuLink) -ceq $menuHash) 'Restoring the launcher rewrote either existing link.'
    Assert-Test (-not (Test-KitDesktopShortcutPending $package $player $config $play)) 'A repaired launcher still requires shortcut setup.'
    Assert-Test (@(Get-ChildItem -LiteralPath $programs -Filter '*.lnk').Count -eq 1) 'Repair created a Start menu shortcut.'

    # Both Windows paths are distinct even though their encoded arguments
    # differ only in the case of a Base64 character.
    $prefix = $FixtureRoot + '\'
    while ([Text.Encoding]::UTF8.GetByteCount($prefix) % 3) { $prefix += 'a' }
    $expected = $prefix + 'aaa\mpvnet.exe'
    $different = $prefix + 'aaG\mpvnet.exe'
    $expectedArguments = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($expected))
    $differentArguments = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($different))
    Assert-Test ($expectedArguments -ieq $differentArguments -and $expectedArguments -cne $differentArguments) 'The Base64 alignment fixture did not collide.'
    $collision = Join-Path $FixtureRoot 'encoded-collision.lnk'
    $link = $shell.CreateShortcut($collision)
    $link.TargetPath = $result.launchPath
    $link.Arguments = $differentArguments
    $link.Save()
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link)
    $launchSpec = @{ launchPath = $result.launchPath; launchPlayerPath = $expected; arguments = $expectedArguments; allowDirect = $false }
    $shortcutModule = Get-Module installer-shortcuts
    $kind = & $shortcutModule { param($s,$path,$spec) Get-PlayerLinkKind $s $path $spec } $shell $collision $launchSpec
    Assert-Test (-not $kind) 'A different encoded player path was treated as an existing valid link.'
    [Console]::WriteLine('Verified launch-only preparation, optional desktop creation and repair, preserved Start menu links, and actual shell launch with scoped MPVNET_HOME.')
} finally {
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell)
}
