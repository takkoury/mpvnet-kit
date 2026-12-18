param([Parameter(Mandatory=$true)][string]$RequestPath,[switch]$ValidateOnly,[switch]$NoShow)
$ErrorActionPreference='Stop'
$utf8=New-Object Text.UTF8Encoding($false)
$writer=New-Object IO.StreamWriter([Console]::OpenStandardOutput(),$utf8)
$writer.AutoFlush=$true
$window=$null;$parentProcess=$null
Add-Type -AssemblyName System.Web.Extensions
$json=New-Object Web.Script.Serialization.JavaScriptSerializer
function Test-AbsoluteConfigPath($Path) {
    return $Path -is [string] -and $Path -match '\A(?:[A-Za-z]:[\\/]|\\\\[^?.\\/][^\\/]*[\\/][^\\/]+)'
}
function Test-ReceiptTarget($Receipt, [string]$ConfigDirectory) {
    if ($Receipt.ContainsKey('portableInstance')) {
        # "." refers to this copy's config, independent of the process working directory.
        return $Receipt.target -is [string] -and $Receipt.target -ceq '.' -and $Receipt.Count -eq 7 -and
            $ConfigDirectory.EndsWith('\portable_config',[StringComparison]::OrdinalIgnoreCase) -and
            $Receipt.portableInstance -is [string] -and $Receipt.portableInstance -cmatch '\A(?!0{32})[0-9a-f]{32}\z' -and
            $Receipt.packageManifestSha256 -is [string] -and $Receipt.packageManifestSha256 -cmatch '\A[0-9a-f]{64}\z'
    }
    return (Test-AbsoluteConfigPath $Receipt.target) -and
        [string]::Equals([IO.Path]::GetFullPath($Receipt.target).TrimEnd('\','/'),$ConfigDirectory,[StringComparison]::OrdinalIgnoreCase)
}
try {
    if(-not [IO.Path]::IsPathRooted($RequestPath)){throw '关于窗口请求路径无效。'}
    $file=Get-Item -LiteralPath $RequestPath
    if($file.Length -gt 65536){throw '关于窗口请求过大。'}
    $data=$json.DeserializeObject([IO.File]::ReadAllText($file.FullName,$utf8))
    if($data.schema -ne 1 -or -not ($data.token -is [string]) -or $data.token.Length -gt 128 -or -not $data.token){throw '关于窗口请求无效。'}
    if($data.activation_path -cne ($RequestPath+'.activate')){throw '关于窗口会话路径不匹配。'}
    foreach($field in @('host_version','mpv_version','ffmpeg_version')){
        if(-not ($data[$field] -is [string]) -or $data[$field].Length -gt 2048){throw '关于窗口版本字段无效。'}
    }
    # Display identity only: no backup-chain or installed-file verification. The
    # bounded read tolerates missing/invalid receipts without hiding host data.
    $data['package_version']=''
    if(Test-AbsoluteConfigPath $data.config_directory){
        $receiptStream=$null
        try {
            $configDirectory=[IO.Path]::GetFullPath($data.config_directory).TrimEnd('\','/')
            $receiptPath=[IO.Path]::Combine($configDirectory,'.mpvnet-kit-install.json')
            $receiptStream=New-Object IO.FileStream($receiptPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
            if($receiptStream.Length -gt 0 -and $receiptStream.Length -le 1048576){
                $bytes=New-Object byte[] ([int]$receiptStream.Length)
                $count=0
                while($count -lt $bytes.Length){$read=$receiptStream.Read($bytes,$count,$bytes.Length-$count);if($read -eq 0){break};$count+=$read}
                if($count -eq $bytes.Length){
                    $receipt=$json.DeserializeObject($utf8.GetString($bytes).TrimStart([char]0xFEFF))
                    if($receipt -is [Collections.IDictionary] -and $receipt.schema -is [int] -and $receipt.schema -eq 1 -and
                       $receipt.owner -is [string] -and $receipt.owner -ceq 'mpvnet-kit' -and $receipt.kind -is [string] -and $receipt.kind -ceq 'receipt' -and
                       (Test-ReceiptTarget $receipt $configDirectory) -and
                       $receipt.packageVersion -is [string] -and $receipt.packageVersion -cmatch '\A[0-9A-Za-z][0-9A-Za-z._+\-]{0,127}\z'){
                        $data['package_version']=$receipt.packageVersion
                    }
                }
            }
        } catch { } finally { if($receiptStream){$receiptStream.Dispose()} }
    }
    $parentProcess=[Diagnostics.Process]::GetProcessById([int]$data.parent_pid)
    if($parentProcess.HasExited){throw '播放器已退出。'}
    Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
    $references=@('System.Core','System.Xaml', [Windows.Window].Assembly.Location,
        [Windows.Media.Brushes].Assembly.Location,[Windows.Threading.Dispatcher].Assembly.Location)
    Add-Type -ReferencedAssemblies $references -Path (Join-Path $PSScriptRoot 'about-window.cs')
    $window=New-Object AboutWindow($data,$parentProcess,[bool]($ValidateOnly -or $NoShow))
    if($ValidateOnly -or $NoShow){$writer.WriteLine($json.Serialize($window.Snapshot()))}
    else {
        $window.Run()
        $writer.WriteLine($json.Serialize(@{ok=$true;last_seen_serial=$window.LastSeenSerial}))
    }
} catch {
    $writer.WriteLine($json.Serialize(@{ok=$false;error=$_.Exception.Message}))
    exit 1
} finally {
    if($window){$window.Dispose()}
    if($parentProcess){$parentProcess.Dispose()}
}
