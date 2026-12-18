Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$script:Common = Import-Module (Join-Path $PSScriptRoot 'common.psm1') -PassThru
$script:Labels = @{ ffmpeg = 'FFmpeg'; python = 'Python'; deno = 'Deno' }

function Get-OptionalPathOption([string]$Target, [string]$File, [string]$Key) {
    $path = Get-KitPath $Target "script-opts/$File"
    if (-not [IO.File]::Exists($path)) { return '' }
    $prefix = "$Key="
    $value = ''
    foreach ($line in [IO.File]::ReadLines($path, [Text.Encoding]::UTF8)) {
        if ($line.StartsWith($prefix, [StringComparison]::Ordinal)) { $value = $line.Substring($prefix.Length) }
    }
    return $value
}

function Find-OptionalExecutable([string]$Name) {
    $command = Get-Command -Name $Name -CommandType Application -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -notmatch '[\\/]Microsoft[\\/]WindowsApps[\\/]' } | Select-Object -First 1
    if ($command) { return $command.Path }
}

function Get-OptionalToolFiles([string]$Id, $Asset) {
    if ($Id -eq 'python') {
        $parts = $Asset.version.Split('.')
        $abi = 'python' + $parts[0] + $parts[1]
        return @('python.exe', "$abi.dll", "$abi.zip", "$abi._pth")
    }
    return "$Id.exe"
}

function Get-KitOptionalToolPlan {
    param($Package, [string]$Target, [string]$Player, [ValidateSet('ffmpeg','python','deno')][string[]]$Ids = @())
    $release = $Package.portableRelease
    if (-not $Ids -or -not $release -or -not $release.PSObject.Properties['components']) { return }
    foreach ($id in $Ids) {
        $label = $script:Labels[$id]
        $property = $release.components.PSObject.Properties[$id]
        if (-not $property) { throw "安装包缺少 $label 的版本记录。" }
        $asset = $property.Value
        $relative = "kit-tools/$id"
        $folder = Get-KitPath $Target $relative
        $path = Get-KitPath $folder "$id.exe"
        $configured = ''
        if ($id -in @('ffmpeg','python')) {
            $configured = Get-OptionalPathOption $Target 'mpvnet-local.conf' ($id + '_path')
            if (-not $configured -and $id -eq 'python') {
                $legacy = Get-OptionalPathOption $Target 'bilibiliAssert.conf' 'python_path'
                if ($legacy -and $legacy -cnotin @('python','python.exe')) { $configured = $legacy }
            }
        }
        if ($configured) {
            $existing = if ([IO.File]::Exists($configured) -and [IO.Path]::IsPathRooted($configured)) { $configured }
                elseif ($configured -match '^[a-zA-Z0-9_.-]+$') { Find-OptionalExecutable $configured }
            if ($existing) {
                [pscustomobject]@{ id = $id; needed = $false; path = $existing; message = "沿用已指定的 $label：$existing" }
                continue
            }
        }
        $files = @(Get-OptionalToolFiles $id $asset)
        $private = @($files | Where-Object { -not [IO.File]::Exists((Get-KitPath $folder $_)) }).Count -eq 0
        if ($private) {
            $message = "沿用此配置目录中的 $label：$path"
            if ($configured) { $message += "。现有本机路径仍有优先权，请检查其指向：$configured" }
            [pscustomobject]@{ id = $id; needed = $false; path = $path; message = $message }
            continue
        }
        if ($id -eq 'deno') {
            $resolver = & $script:Common { param($Bundle,$Config,$Exe) Get-KitResolverPlan $Bundle $Config $Exe } $Package $Target $Player
            if ($resolver) {
                $alongside = Join-Path ([IO.Path]::GetDirectoryName($resolver.path)) 'deno.exe'
                if ([IO.File]::Exists($alongside)) {
                    [pscustomobject]@{ id = $id; needed = $false; path = $alongside; message = "沿用网页播放组件旁的 $label：$alongside" }
                    continue
                }
            }
        }
        $existing = if (-not $configured) { Find-OptionalExecutable "$id.exe" }
        if ($existing) {
            [pscustomobject]@{ id = $id; needed = $false; path = $existing; message = "沿用 PATH 中的 $label：$existing" }
            continue
        }
        if ([IO.Directory]::Exists($folder) -or [IO.File]::Exists($folder)) {
            throw "$label 的安装位置已被占用。请检查保留的文件后重试：$folder"
        }
        $message = "将离线补装 $label：$path"
        if ($configured) { $message += "。现有本机路径仍有优先权，请检查其指向：$configured" }
        [pscustomobject]@{ id = $id; needed = $true; path = $path; message = $message }
    }
}

function Copy-OptionalToolAsset($Package, [string]$Id, $Asset, [string]$Stage) {
    $source = Get-KitPath $Package.root $Asset.path
    $stream = [IO.File]::OpenRead($source)
    try {
        $hash = [Security.Cryptography.SHA256]::Create()
        try { $digest = [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','').ToLowerInvariant() } finally { $hash.Dispose() }
        if ($digest -cne $Asset.sha256) { throw "$($script:Labels[$Id]) 附件校验失败，请重新获取完整安装包。" }
        $stream.Position = 0
        if ($Id -eq 'ffmpeg') {
            $file = [IO.File]::Open((Get-KitPath $Stage 'ffmpeg.exe'), 'CreateNew', 'Write', 'None')
            try { $stream.CopyTo($file) } finally { $file.Dispose() }
            return
        }
        Add-Type -AssemblyName System.IO.Compression
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        try {
            $entries = if ($Id -eq 'deno') { @($archive.GetEntry('deno.exe')) } else { @($archive.Entries) }
            foreach ($entry in $entries) {
                # Both supported archives contain only flat, regular files.
                if (-not $entry -or $entry.FullName -cne $entry.Name -or -not $entry.Name) {
                    throw '随包工具压缩包结构不符合预期。'
                }
                $file = [IO.File]::Open((Get-KitPath $Stage $entry.Name), 'CreateNew', 'Write', 'None')
                try {
                    $entryStream = $entry.Open()
                    try { $entryStream.CopyTo($file) } finally { $entryStream.Dispose() }
                } finally { $file.Dispose() }
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
}

function Install-KitOptionalTools {
    param($Package, [string]$Target, [string]$Player, [ValidateSet('ffmpeg','python','deno')][string[]]$Ids = @())
    $plan = @(Get-KitOptionalToolPlan -Package $Package -Target $Target -Player $Player -Ids $Ids)
    foreach ($tool in $plan) {
        if (-not $tool.needed) { continue }
        $asset = $Package.portableRelease.components.PSObject.Properties[$tool.id].Value
        $folder = [IO.Path]::GetDirectoryName($tool.path)
        $stage = Get-KitPath $Target ('kit-tools/.incoming-' + [guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($stage)
        try {
            Copy-OptionalToolAsset $Package $tool.id $asset $stage
            foreach ($file in @(Get-OptionalToolFiles $tool.id $asset)) {
                if (-not [IO.File]::Exists((Get-KitPath $stage $file))) { throw "随包工具缺少文件：$file" }
            }
            $current = Get-KitOptionalToolPlan -Package $Package -Target $Target -Player $Player -Ids $tool.id
            if ($current.needed) {
                # Directory.Move publishes the full tool at once and refuses an existing destination.
                [IO.Directory]::Move($stage, $folder)
                $tool.id
            }
        } finally {
            if ([IO.Directory]::Exists($stage)) {
                [void](Get-KitPath $Target ('kit-tools/' + [IO.Path]::GetFileName($stage)))
                [IO.Directory]::Delete($stage, $true)
            }
        }
    }
}

Export-ModuleMember -Function Get-KitOptionalToolPlan,Install-KitOptionalTools
