$script:userRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'mpvnet-kit'

function Get-InstallerPreferences {
    $path = Get-KitPath $script:userRoot 'installer.json'
    $hash = Get-KitHash $path
    $data = if ($hash) { [IO.File]::ReadAllText($path) | ConvertFrom-Json }
        else { [pscustomobject]@{schema=1; lastDirectory=''; installations=@()} }
    if ($data.schema -ne 1 -or $data.installations -isnot [array]) { throw '安装目录记录无法读取，请检查 installer.json。' }
    return @{path=$path;hash=$hash;data=$data}
}
function Get-KitInstallerDirectory {
    $last = (Get-InstallerPreferences).data.lastDirectory
    if ($last) { return Get-KitRoot $last }
    return Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\mpvnet-kit'
}
