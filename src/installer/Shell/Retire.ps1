# Finalize the retired copy only. No registry, package, profile or arbitrary path input.
param(
    [Parameter(Mandatory)][int]$ParentId,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$Digest,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$ScriptHash,
    [switch]$EmptyParent
)
$ErrorActionPreference = 'Stop'
$leaf = [IO.Path]::GetFileName($PSCommandPath)
if ($leaf -cnotmatch '^mpvnet-kit-[0-9a-f]{32}\.ps1$') { throw 'Wrong cleanup file' }
$copy = [IO.Path]::ChangeExtension($PSCommandPath, '.retired')
function Test-RetiredFile([string]$Path, [string]$Expected) {
    if (![IO.File]::Exists($Path)) { return $false }
    for ($p = $Path; $p; $p = [IO.Path]::GetDirectoryName($p)) {
        if ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) { return $false }
    }
    $stream = [IO.File]::OpenRead($Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') -ieq $Expected }
    finally { $sha.Dispose(); $stream.Dispose() }
}
if (!(Test-RetiredFile $PSCommandPath $ScriptHash) -or !(Test-RetiredFile $copy $Digest)) { throw 'Unexpected bytes' }
$parent = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
[Console]::Out.WriteLine('Ready')
if ($parent) { $parent.WaitForExit() }
$removedCopy = $removedScript = $false
for ($attempt = 0; $attempt -lt 20; $attempt++) {
    try {
        if (Test-RetiredFile $copy $Digest) { [IO.File]::Delete($copy); $removedCopy = $true }
        break
    } catch [IO.IOException] { Start-Sleep -Milliseconds 250 }
}
if (Test-RetiredFile $PSCommandPath $ScriptHash) { [IO.File]::Delete($PSCommandPath); $removedScript = $true }
if ($EmptyParent -and $removedCopy -and $removedScript -and
    !([IO.File]::GetAttributes($PSScriptRoot) -band [IO.FileAttributes]::ReparsePoint) -and
    ![IO.Directory]::EnumerateFileSystemEntries($PSScriptRoot).GetEnumerator().MoveNext()) {
    [IO.Directory]::Delete($PSScriptRoot, $false)
}
