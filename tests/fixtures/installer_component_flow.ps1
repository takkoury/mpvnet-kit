param([Parameter(Mandatory=$true)][string]$PackageRoot,
      [Parameter(Mandatory=$true)][string]$FixtureRoot)
$ErrorActionPreference='Stop'
if ([IO.Directory]::Exists($FixtureRoot) -or [IO.File]::Exists($FixtureRoot)) { throw 'Use a fresh fixture directory.' }
[void][IO.Directory]::CreateDirectory($FixtureRoot)
$FixtureRoot=(Resolve-Path -LiteralPath $FixtureRoot).Path
$PackageRoot=(Resolve-Path -LiteralPath $PackageRoot).Path
$homeModule=Import-Module (Join-Path $PackageRoot 'tools/installer-home.psm1') -PassThru
$testsKey='Software\mpvnet-kit-fixture-' + [guid]::NewGuid().ToString('N')
$registry=[Microsoft.Win32.Registry]::CurrentUser
$fixtureKey=$registry.CreateSubKey($testsKey)
try {
    & $homeModule { param($fixture,$reg)
        $script:userRoot = Join-Path $fixture 'preferences'
        $web=Get-Module browser-connection
        & $web {
            param($path,$root)
            $script:classes=$path
            $script:webBindings=$path+'-bindings'
            $script:checkMachine=$false
            $script:systemRuntime=Join-Path $root 'no-system-runtime/vcruntime140.dll'
        } ($reg+'\ush') $fixture
    } $FixtureRoot $testsKey
    # Exercise private runtimes even on a developer machine with these tools in PATH.
    $env:Path="$env:SystemRoot\System32;$env:SystemRoot"
    $env:MPVNET_HOME=''
    $argsPlan=@{PackageRoot=$PackageRoot;InstallDirectory=(Join-Path $FixtureRoot 'first');BackupRoot=(Join-Path $FixtureRoot 'backups')}
    function Check($Condition,[string]$Message) { if (-not $Condition) { throw $Message } }
    function Read-Plan($Choice) {
        $v=Get-KitInstallerPlan @argsPlan -Selection $Choice
        Check ($v.action -ne 'blocked') $v.reason
        return $v
    }
    function Apply($Plan, [string]$Choice='') {
        return Invoke-KitInstallerPlan @argsPlan -Selection $Plan.selection -ExpectedPlanToken $Plan.planToken -MappingChoice $Choice
    }
    $fresh=Read-Plan
    Check ($fresh.action -eq 'install-player' -and $null -eq $fresh.previousSelection -and $fresh.selection.web) 'Initial component selection'
    $report=Apply $fresh
    Check (@($report.installedComponents).Count -eq 5 -and $report.mappingChanged -and [IO.File]::Exists($report.guidePath)) 'Fresh component result'
    Check ((Get-KitInstallerDirectory) -eq $argsPlan.InstallDirectory) 'Remember directory'
    $config=$report.target
    $bindings=$registry.OpenSubKey($testsKey+'\ush-bindings',$true)
    try {
        Check ($bindings.GetValue($report.playerPath) -ieq $config) 'Bind web launch to the installed config'
        $bindings.DeleteValue($report.playerPath)
        $repairBinding=Read-Plan
        Check ($repairBinding.action -eq 'supplement') 'Repair missing config binding on an existing association'
        $rebound=Apply $repairBinding
        Check (-not $rebound.mappingChanged -and $bindings.GetValue($report.playerPath) -ieq $config) 'Repair only the binding'
    } finally { $bindings.Dispose() }
    $runtime=Join-Path $FixtureRoot 'preferences/web/vcruntime140.dll'
    $expected=(Get-FileHash (Join-Path $config 'kit-tools/python/vcruntime140.dll')).Hash
    Check ((Get-FileHash $runtime).Hash -eq $expected) 'Private runtime on a fresh Windows install'
    $current=Read-Plan
    Check ($current.action -eq 'close' -and $current.components.web -eq 'ready') 'Rerun same installer'
    $edit=$current.selection.Clone();$edit.python=$false;$edit.youtube=$false
    $save=Read-Plan $edit
    Check ($save.action -eq 'save' -and $save.components.python -eq 'ready') 'Save selection while keeping Python'
    $saved=Apply $save
    Check ([IO.File]::Exists((Join-Path $config 'kit-tools/python/python.exe'))) 'Python retained'
    $scriptText=[IO.File]::ReadAllText((Join-Path ([IO.Path]::GetDirectoryName($saved.guidePath)) 'external-player.user.js'))
    Check ($scriptText -match '(?m)^// @match +https://www\.bilibili\.com/' -and $scriptText -notmatch '(?m)^// @match +https://www\.youtube\.com/') 'Bilibili-only script'
    $shortcutPlan=Read-Plan
    Check ($shortcutPlan.action -eq 'close' -and $shortcutPlan.guidePath -ceq $saved.guidePath) 'Shortcut completion must use the selected guide'
    $root=$argsPlan.InstallDirectory
    $argsPlan.InstallDirectory=Join-Path $root 'player'
    $child=Read-Plan
    Check ($child.action -eq 'close' -and $child.guidePath -ceq $saved.guidePath) 'The player directory must share the root selection'
    $site=$child.selection.Clone(); $site.bilibili=$false; $site.youtube=$true
    $changed=Apply (Read-Plan $site)
    $argsPlan.InstallDirectory=$root
    $prefsPath=Join-Path $FixtureRoot 'preferences/installer.json'
    $prefs=[IO.File]::ReadAllText($prefsPath) | ConvertFrom-Json
    Check ($prefs.installations.Count -eq 1 -and (Read-Plan).guidePath -ceq $changed.guidePath) 'A single selection for both directory spellings'
    # Older builds wrote both directory aliases. Use the active guide even if
    # the other record is last, and consolidate on the next explicit save.
    $prefs.installations=@(@{directory=(Join-Path $root 'player');selection=$site},@{directory=$root;selection=$edit})
    [IO.File]::WriteAllText($prefsPath,($prefs | ConvertTo-Json -Depth 5))
    Check ((Read-Plan).guidePath -ceq $changed.guidePath) 'Resolve legacy records by active guide'
    $pointer=Join-Path $config 'kit-tools/browser/selected.txt'
    [IO.File]::Move($pointer,(Join-Path $FixtureRoot 'legacy-pointer'))
    $ambiguous=Read-Plan
    Check ($ambiguous.selectionConflict -and $ambiguous.action -eq 'save') 'Ask the user to review ambiguous choices'
    $confirmed=Apply (Read-Plan $site)
    Check (([IO.File]::ReadAllText($prefsPath) | ConvertFrom-Json).installations.Count -eq 1) 'Merge legacy aliases'
    $scriptFile=Join-Path ([IO.Path]::GetDirectoryName($confirmed.guidePath)) 'external-player.user.js'
    foreach ($file in @($scriptFile,$confirmed.guidePath,$pointer)) {
        $original=Get-FileHash -LiteralPath $file
        [IO.File]::Move($file,(Join-Path $FixtureRoot ('saved-'+[IO.Path]::GetFileName($file))))
        $retry=Read-Plan
        Check ($retry.action -eq 'supplement') "Repair missing $file"
        $repaired=Apply $retry
        Check ($repaired.guidePath -ceq $confirmed.guidePath -and (Get-FileHash -LiteralPath $file).Hash -ceq $original.Hash) 'Repair the selected site only'
    }
    [IO.File]::Move($scriptFile,($scriptFile+'.original'))
    [IO.File]::WriteAllText($scriptFile,'unknown')
    Check ((Get-KitInstallerPlan @argsPlan).action -eq 'blocked' -and [IO.File]::ReadAllText($scriptFile) -ceq 'unknown') 'Preserve edited script'
    [IO.File]::Move($scriptFile,(Join-Path $FixtureRoot 'unknown-script'))
    [IO.File]::Move(($scriptFile+'.original'),$scriptFile)
    $mapping=Join-Path $FixtureRoot 'preferences/web/config.json'
    $preserved=(Get-FileHash $mapping).Hash
    [IO.File]::Move($runtime,(Join-Path $FixtureRoot 'original-vcruntime140.dll'))
    $webRepair=Read-Plan
    Check ($webRepair.action -eq 'supplement' -and -not $webRepair.selection.python) 'Repair runtime independently of Python selection'
    $webResult=Apply $webRepair
    Check ((Get-FileHash $runtime).Hash -eq $expected -and (Get-FileHash $mapping).Hash -eq $preserved -and
           -not $webResult.mappingChanged) 'Restore the missing runtime without taking over the existing connection'
    $deno=(Join-Path $config 'kit-tools/deno')
    [IO.Directory]::Move($deno,(Join-Path $FixtureRoot 'saved-deno'))
    $repair=Read-Plan
    Check ($repair.action -eq 'supplement' -and -not $repair.selection.python) 'Missing Deno'
    $fixed=Apply $repair
    Check (($fixed.installedComponents -join ',') -ceq 'Deno') 'Report only Deno'
    $firstPlayer=$report.playerPath
    $argsPlan.InstallDirectory=Join-Path $FixtureRoot 'second'
    $secondChoice=@{ffmpeg=$false;python=$false;ytdlp=$false;web=$true;bilibili=$false;youtube=$true}
    # Both the files and the registry live under this unique fixture.
    $fixtureKey.DeleteSubKeyTree('ush')
    $handler=Join-Path $FixtureRoot 'preferences/web/url-scheme-handler.exe'
    [IO.File]::Move($handler,(Join-Path $FixtureRoot 'saved-handler.exe'))
    $another=Read-Plan $secondChoice
    Check ($another.mappingConflict -and $another.mappedPlayer -ieq $firstPlayer) 'Other mapped player'
    $second=Apply $another 'keep'
    Check ($second.mappedPlayer -ieq $firstPlayer -and -not $second.mappingChanged) 'Keep existing mapping'
    $protocol=$fixtureKey.OpenSubKey('ush\shell\open\command')
    try { Check ($protocol -and $protocol.GetValue('') -ceq ('"'+$handler+'" run "%1"')) 'Repair missing protocol when keeping the mapping' }
    finally { if ($protocol) { $protocol.Dispose() } }
    Check ([IO.File]::Exists($handler) -and (Get-FileHash $mapping).Hash -eq $preserved) 'Restore Handler without rewriting a retained mapping'
    Check (-not [IO.File]::Exists((Join-Path ([IO.Path]::GetDirectoryName($second.playerPath)) 'KitWebPlayer.exe'))) 'Keep does not install an adapter into the second player'
    Check (-not [IO.File]::Exists((Join-Path $second.target 'yt-dlp.exe'))) 'Deselected resolver'
    Check ((Read-Plan).action -eq 'close') 'Preserve previously chosen external mapping'
    [IO.File]::Move($handler,(Join-Path $FixtureRoot 'handler-only.exe'))
    $only=Read-Plan
    Check ($only.action -eq 'supplement' -and -not $only.mappingConflict) 'A registered private Handler can be repaired'
    $handlerRepair=Apply $only
    Check (($handlerRepair.installedComponents -join ',') -ceq 'URL Scheme Handler' -and (Read-Plan).action -eq 'close') 'Repair only the Handler'
    [IO.File]::Move($handler,($handler+'.original'))
    [IO.File]::WriteAllText($handler,'unknown')
    Check ((Get-KitInstallerPlan @argsPlan).action -eq 'blocked' -and [IO.File]::ReadAllText($handler) -ceq 'unknown') 'Preserve an unknown Handler'
    [IO.File]::Move($handler,(Join-Path $FixtureRoot 'unknown-handler'))
    [IO.File]::Move(($handler+'.original'),$handler)
    $fixtureKey.DeleteSubKeyTree('ush')
    $protocolOnly=Read-Plan
    Check ($protocolOnly.action -eq 'supplement' -and -not $protocolOnly.mappingConflict) 'A missing protocol should preserve the player choice'
    $protocolRepair=Apply $protocolOnly
    Check ((Read-Plan).action -eq 'close' -and (Get-FileHash $mapping).Hash -eq $preserved) 'Repair just the protocol'
    [IO.File]::Move($firstPlayer,($firstPlayer+'.moved'))
    $unavailable=Read-Plan
    Check ($unavailable.mappingConflict -and $unavailable.mappedPlayerMissing) 'A disappeared player needs a new choice'
    $rejected=$false
    try { [void](Apply $unavailable 'keep') } catch { $rejected=$_.Exception.Message -match '找不到原来关联的播放器' }
    Check ($rejected -and (Get-FileHash $mapping).Hash -eq $preserved) 'Cannot silently keep or switch a missing player'
    $switched=Apply $unavailable 'switch'
    Check ($switched.mappingChanged -and $switched.mappedPlayer -ieq $second.playerPath -and (Read-Plan).action -eq 'close') 'Explicit switch repairs a dead mapping'
    [pscustomobject]@{fresh=$report.installedComponents;rerun=$current.action;preferences=$save.action;repaired=$fixed.installedComponents;
        keptAssociation=$second.mappedPlayer;skippedResolver=$true;guide=$saved.guidePath} | ConvertTo-Json -Depth 4
} finally {
    $fixtureKey.Dispose()
    $registry.DeleteSubKeyTree($testsKey,$false)
}
