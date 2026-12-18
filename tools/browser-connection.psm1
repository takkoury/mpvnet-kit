Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$script:shared = Import-Module (Join-Path $PSScriptRoot 'common.psm1') -PassThru
$script:classes = 'Software\Classes\ush'
$script:checkMachine = $true
$script:webBindings = 'Software\mpvnet-kit\WebPlayer'
# Exact executables shipped in earlier 0.7.1 previews.
$script:previousAdapterHashes = @(
    '8d582f7bffe4e7bd27497ff93b1c3c537fd046ca9f3d0db19b8da555338fda90',
    '1391923214e2c918cd56e72b8d9b2336d61b6908730fda172b559f046e5b8aa5',
    '1f536109683dc8d34094223e33e7858e5863330b3b375d5063a3a6169479c32e'
)
$script:systemRuntime = Join-Path ([Environment]::SystemDirectory) 'vcruntime140.dll'

function Get-WebCommand {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($script:classes)
    if (-not $key -and $script:checkMachine) {
        $key = [Microsoft.Win32.Registry]::ClassesRoot.OpenSubKey('ush')
    }
    if (-not $key) { return '' }
    try {
        $cmdKey = $key.OpenSubKey('shell\open\command')
        if (-not $cmdKey -or $key.GetValueNames() -notcontains 'URL Protocol') { throw 'ush 协议已有其他配置。可取消勾选“从网页打开 mpv.net”，继续安装。' }
        try {
            $line = [string]$cmdKey.GetValue('')
            if (-not $line) { throw '已有 ush 协议缺少打开命令，请先检查现有关联。' }
            return $line
        } finally { $cmdKey.Dispose() }
    } finally { $key.Dispose() }
}

function Get-KitWebPlan($Package, [string]$Player, [string]$UserRoot, [string]$Target) {
    $asset = $Package.portableRelease.components.handler
    $command = Get-WebCommand
    $kitHandler = Get-KitPath $UserRoot 'web/url-scheme-handler.exe'
    $handler = $kitHandler
    if ($command) {
        if ($command -notmatch '^"([^"]+\\url-scheme-handler\.exe)" run "%1"$') { throw 'ush 协议由其他程序管理。可取消勾选“从网页打开 mpv.net”，继续安装。' }
        $handler = Get-KitRoot $Matches[1]
    }
    $configFile = Get-KitPath ([IO.Path]::GetDirectoryName($handler)) 'config.json'
    $handlerHash = Get-KitHash $handler
    if ([IO.Directory]::Exists($handler) -or ($handlerHash -and $handlerHash -cne $asset.sha256) -or
        (-not $handlerHash -and $handler -ine $kitHandler)) {
        throw '现有 URL Scheme Handler 与随包版本不同。请保留原配置，或取消勾选网页组件后继续安装。'
    }
    $runtime = Get-KitPath $UserRoot 'web/vcruntime140.dll'
    $needsRuntime = $handler -ieq $kitHandler -and -not [IO.File]::Exists($runtime) -and -not [IO.File]::Exists($script:systemRuntime)
    if ($needsRuntime -and [IO.Directory]::Exists($runtime)) { throw "网页组件所需的运行库位置被目录占用：$runtime" }
    $configHash = Get-KitHash $configFile
    $config = if ($configHash) { [IO.File]::ReadAllText($configFile) | ConvertFrom-Json } else { [pscustomobject]@{ is_registry_added=$false; apps=@() } }
    if ($config.apps -isnot [Array] -or $config.is_registry_added -isnot [bool]) { throw '无法读取 URL Scheme Handler 的 config.json，请检查该文件。' }
    $mapped = @($config.apps | Where-Object { $_.name.Trim() -ceq 'MPVNET' })
    if ($mapped.Count -gt 1) { throw 'URL Scheme Handler 中有多条 MPVNET 记录。请先在 Handler 中保留需要的一条。' }
    $old = if ($mapped.Count) { [string]$mapped[0].path } else { '' }
    $adapter = Get-KitPath ([IO.Path]::GetDirectoryName($Player)) 'KitWebPlayer.exe'
    $adapterHash = Get-KitHash (Get-KitPath $Package.root 'tools/KitWebPlayer.exe')
    $knownAdapters = @($adapterHash) + $script:previousAdapterHashes
    $installedAdapterHash = Get-KitHash $adapter
    $bindingKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($script:webBindings)
    $boundTarget = if ($bindingKey) { try { $bindingKey.GetValue($Player) } finally { $bindingKey.Dispose() } }
    $display = $old
    $ready = $false
    if ($old -ieq $adapter) {
        $display=$Player
        $ready=($installedAdapterHash -ceq $adapterHash -and $boundTarget -ieq $Target -and [IO.File]::Exists($Player))
    } elseif ($old -and [IO.Path]::GetFileName($old) -ieq 'KitWebPlayer.exe' -and (Get-KitHash $old) -in $knownAdapters) {
        $display = Get-KitPath ([IO.Path]::GetDirectoryName($old)) 'mpvnet.exe'
        $ready = [IO.File]::Exists($display)
    } elseif ($old) { $ready = [IO.File]::Exists($old) }
    $conflict = [bool]($old -and $display -ine $Player)
    $adapterOccupied = [IO.Directory]::Exists($adapter) -or ($installedAdapterHash -and $installedAdapterHash -notin $knownAdapters)
    if ($adapterOccupied -and -not $conflict -and (-not $old -or $old -ieq $adapter)) {
        throw "网页启动程序的位置已有其他文件，请保留原文件并检查：$adapter"
    }
    return [pscustomobject]@{ needsMapping = (-not $command -or -not $handlerHash -or -not $ready -or $conflict)
        conflict=$conflict; mapped=$display; mappedPlayerMissing=($conflict -and -not $ready)
        handler=$handler; handlerHash=$handlerHash; config=$config; configFile=$configFile; configHash=$configHash; command=$command;
        adapter=$adapter; adapterHash=$adapterHash; installedAdapterHash=$installedAdapterHash; adapterOccupied=$adapterOccupied
        target=$Target; boundTarget=$boundTarget; old=$old; ready=($ready -and $handlerHash -and -not $needsRuntime)
        runtime=$runtime; needsRuntime=$needsRuntime }
}

# Only the private Handler uses this app-local copy. The official embeddable
# ZIP is always in the offline bundle, independently of the Python checkbox.
function Install-WebRuntime($Package, [string]$Path) {
    $components=$Package.portableRelease.components
    $bytes=[IO.File]::ReadAllBytes((Get-KitPath $Package.root $components.python.path))
    & $script:shared {
        param($data,$assets,$dest)
        if ((Get-KitHashBytes $data) -cne $assets.python.sha256) { throw '网页组件的运行库压缩包校验失败。' }
        Add-Type -AssemblyName System.IO.Compression
        $stream=[IO.MemoryStream]::new($data, $false)
        try {
            $zip=[IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
            try {
                $entry=$zip.GetEntry('vcruntime140.dll')
                if (-not $entry) { throw '安装包缺少网页组件所需的运行库。' }
                $inputStream=$entry.Open()
                $output=[IO.MemoryStream]::new()
                try { $inputStream.CopyTo($output); $dll=$output.ToArray() }
                finally { $output.Dispose(); $inputStream.Dispose() }
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
        if ((Get-KitHashBytes $dll) -cne $assets.handler.runtimeSha256) { throw '网页组件的运行库校验失败。' }
        Write-KitFile $dest $dll $null
    } $bytes $components $Path
}

function Copy-WebAsset([string]$Source, [string]$Destination, [string]$Hash, [string]$ReplaceHash='') {
    $existing = Get-KitHash $Destination
    if ($Hash -and $existing -ceq $Hash) { return }
    if ($existing -and $existing -cne $ReplaceHash) { throw "已有其他文件占用 $Destination。请保存原文件后再试。" }
    $bytes = [IO.File]::ReadAllBytes($Source)
    & $script:shared { param($Data,$Path,$Hash,$Expected)
        if (-not $Hash -or (Get-KitHashBytes $Data) -cne $Hash) { throw '网页组件的文件已更改，请重新运行安装包。' }
        Write-KitFile $Path $Data $Expected
    } $bytes $Destination $Hash $existing
}

# Publish a complete per-user association in one registry rename. A competing
# registration keeps its key; a failed write never leaves a half-usable ush key.
function Register-KitWebCommand([string]$Handler) {
    if (-not ('KitWebRegistry' -as [type])) {
        Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class KitWebRegistry {
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
    public static extern int RegRenameKey(SafeRegistryHandle parent, string oldName, string newName);
}
"@
    }
    $parentPath=[IO.Path]::GetDirectoryName($script:classes)
    $leaf=[IO.Path]::GetFileName($script:classes)
    $parent=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($parentPath)
    $stage='mpvnet-kit-stage-' + [guid]::NewGuid().ToString('N')
    try {
        $key=$parent.CreateSubKey($stage)
        try {
            $key.SetValue('', 'URL: USH Protocol')
            $key.SetValue('URL Protocol', '')
            $sub=$key.CreateSubKey('shell\open\command')
            try { $sub.SetValue('', ('"' + $Handler + '" run "%1"')) } finally { $sub.Dispose() }
        } finally { $key.Dispose() }
        if ((Get-WebCommand) -or [KitWebRegistry]::RegRenameKey($parent.Handle,$stage,$leaf) -ne 0) {
            throw '网页关联未能保存。请检查当前用户的协议设置后重试。'
        }
        $stage=''
    } finally {
        try { if ($stage) { $parent.DeleteSubKeyTree($stage,$false) } } finally { $parent.Dispose() }
    }
}

function Install-KitWebConnection($Package, [string]$Player, [string]$UserRoot, $Expected, [string]$Choice) {
    $plan = Get-KitWebPlan $Package $Player $UserRoot $Expected.target
    foreach ($field in @('command','handlerHash','configHash','old','adapterHash','installedAdapterHash','boundTarget','needsRuntime','mappedPlayerMissing')) {
        if ($plan.$field -cne $Expected.$field) { throw '网页关联已更改，请重新检查。' }
    }
    if ($plan.conflict -and $Choice -notin @('keep','switch')) { throw '请选择网页按钮要打开的播放器。' }
    if ($plan.mappedPlayerMissing -and $Choice -ne 'switch') { throw '找不到原来关联的播放器，请重新选择关联。' }
    if ($plan.needsRuntime) { Install-WebRuntime $Package $plan.runtime }
    if (-not $plan.needsMapping) { return @{mapped=$plan.mapped; changed=$false; installed=$false} }

    $keep = $plan.conflict -and $Choice -eq 'keep'
    $asset = $Package.portableRelease.components.handler
    Copy-WebAsset (Get-KitPath $Package.root $asset.path) $plan.handler $asset.sha256
    if (-not $keep) {
        $replace = if ($plan.installedAdapterHash -in $script:previousAdapterHashes) { $plan.installedAdapterHash } else { '' }
        Copy-WebAsset (Get-KitPath $Package.root 'tools/KitWebPlayer.exe') $plan.adapter $plan.adapterHash $replace
        if ($plan.boundTarget -ine $plan.target) {
            $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($script:webBindings)
            try { $key.SetValue($Player, $plan.target, [Microsoft.Win32.RegistryValueKind]::String) } finally { $key.Dispose() }
        }
    }

    $config = $plan.config
    $changeMapping = -not $keep -and $plan.old -ine $plan.adapter
    if ($changeMapping) {
        $entry = @($config.apps | Where-Object { $_.name.Trim() -ceq 'MPVNET' })
        if ($entry.Count) { $entry[0].path = $plan.adapter } else { $config.apps = @($config.apps) + [pscustomobject]@{name='MPVNET';path=$plan.adapter} }
    }
    if ($changeMapping -or (-not $plan.command -and -not $config.is_registry_added)) {
        $config.is_registry_added = $true
        & $script:shared { param($Path,$Value,$Hash) Write-KitFile $Path (Get-KitBytes $Value) $Hash } $plan.configFile $config $plan.configHash
    }
    if (-not $plan.command) { Register-KitWebCommand $plan.handler }
    $mapped = if ($keep) { $plan.mapped } else { $Player }
    return @{mapped=$mapped; changed=$changeMapping; installed=(-not $plan.handlerHash)}
}

function Get-KitBrowserGuide([string]$Target,$Selection,[switch]$ExistingOnly) {
    $sites = @()
    if ($Selection.bilibili) { $sites += 'bilibili' }
    if ($Selection.youtube) { $sites += 'youtube' }
    if (-not $sites) { throw '请至少选择一个网页站点。' }
    $scriptFile = Get-KitPath $Target 'browser/external-player.user.js'
    $guideFile = Get-KitPath $Target 'browser/guide.html'
    $source = [IO.File]::ReadAllText($scriptFile)
    if (-not $Selection.bilibili) { $source = $source -replace '(?m)^// @match +https://www\.bilibili\.com/\*\r?\n','' }
    if (-not $Selection.youtube) { $source = $source -replace '(?m)^// @match +https://www\.youtube\.com/\*\r?\n','' }
    $guide = [IO.File]::ReadAllText($guideFile).Replace('data-sites="bilibili youtube"', ('data-sites="' + ($sites -join ' ') + '"'))
    $utf8 = [Text.UTF8Encoding]::new($false)
    $revision = & $script:shared { param($Fields) Get-KitTokenHash $Fields } @($source,$guide)
    $relative = 'kit-tools/browser/' + $revision
    $guidePath = Get-KitPath $Target ($relative + '/guide.html')
    $pointer = Get-KitPath $Target 'kit-tools/browser/selected.txt'
    $old = Get-KitHash $pointer
    $selected = if ($old) { [IO.File]::ReadAllText($pointer) }
    if ([IO.Directory]::Exists($pointer) -or ($old -and $selected -cnotmatch '^[a-f0-9]{64}$')) {
        throw '网页指南的站点记录无法读取，请保留原文件并检查 selected.txt。'
    }
    # Check both destinations before publishing either file. Only a missing file
    # may be recreated. The menu pointer is published last.
    $missing = @()
    foreach ($file in @(@{name='guide.html';body=$guide},@{name='external-player.user.js';body=$source})) {
        $path = Get-KitPath $Target ($relative + '/' + $file.name)
        $hash = Get-KitHash $path
        $bytes = $utf8.GetBytes($file.body)
        if ([IO.Directory]::Exists($path) -or ($hash -and $hash -cne (& $script:shared {param($b) Get-KitHashBytes $b} $bytes))) {
            throw "网页指南或脚本已被修改，请保留原文件并检查：$path"
        }
        if (-not $hash) { $missing += @{path=$path;bytes=$bytes} }
    }
    if ($ExistingOnly) {
        if ($missing.Count -or $selected -cne $revision) { return '' }
        return $guidePath
    }
    foreach ($file in $missing) {
        & $script:shared { param($f) Write-KitFile $f.path $f.bytes $null } $file
    }
    if ($selected -cne $revision) {
        & $script:shared { param($p,$bytes,$old) Write-KitFile $p $bytes $old } $pointer ($utf8.GetBytes($revision)) $old
    }
    return $guidePath
}

Export-ModuleMember -Function Get-KitWebPlan,Install-KitWebConnection,Get-KitBrowserGuide
