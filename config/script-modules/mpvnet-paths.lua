-- Optional machine-local path data. Keep mpvnet-local.conf out of public exports.
local mp = require('mp')
local utils = require('mp.utils')
local options = {capture_root = '', ffmpeg_path = '', python_path = '', mpv_path = ''}
require('mp.options').read_options(options, 'mpvnet-local')
local paths = {options = options}
local max_config_bytes = 256*1024

-- Only absence is a missing file. Preserve an existing empty file for CAS
-- and leave the meaning of empty content to the caller's parser.
function paths.read_config(path)
    local file,_,errno=io.open(path,'rb')
    if not file then
        if errno==2 and not utils.file_info(path) then return '',false end
        return nil,nil,'无法读取配置；请检查文件权限'
    end
    local raw,read_error=file:read(max_config_bytes+1)
    local closed=file:close()
    if read_error or not closed then return nil,nil,'读取配置失败' end
    -- A positive-length read at EOF returns nil without an error in Lua 5.1.
    raw=raw or ''
    if #raw>max_config_bytes then return nil,nil,'配置文件超过 256 KiB 限制' end
    return raw,true
end

-- Match mp.options line semantics. Preserve the source file in the storage
-- helper; this reader only exposes the four supported machine-local values.
function paths.parse_local(raw)
    if type(raw)~='string' or #raw>max_config_bytes then return nil,'本机路径配置无效或超过 256 KiB' end
    local values,seen={capture_root='',ffmpeg_path='',python_path='',mpv_path=''},{}
    for line in (raw..'\n'):gmatch('(.-)\n') do
        line=line:gsub('\r$','')
        if line:sub(1,1)~='#' then
            local name,value=line:match('^([^=]+)=(.*)$')
            if values[name]~=nil then
                if seen[name] then return nil,'本机路径配置有重复项目；未覆盖原配置' end
                seen[name]=true;values[name]=value
            end
        end
    end
    return values
end

function paths.capture_root()
    local path=mp.command_native({'expand-path','~~/script-opts/mpvnet-local.conf'})
    local raw=paths.read_config(path)
    local values=paths.parse_local(raw)
    return values and values.capture_root or options.capture_root
end

function paths.temp_directory()
    -- Helpers using .NET GetTempPath() expect TMP before TEMP on Windows.
    for _, name in ipairs({'TMP', 'TEMP'}) do
        local dir = os.getenv(name)
        if dir and dir ~= '' then return dir end
    end
end

function paths.powershell()
    local root = os.getenv('SystemRoot') or os.getenv('WINDIR')
    return root and utils.join_path(root, 'System32/WindowsPowerShell/v1.0/powershell.exe') or 'powershell.exe'
end

local function executable(path)
    if type(path) ~= 'string' or path == '' or path:find('%z') then return nil end
    local info = utils.file_info(path)
    return info and info.is_file and path or nil
end

function paths.private_tool(name)
    return executable(mp.command_native({'expand-path', '~~/kit-tools/' .. name .. '/' .. name .. '.exe'}))
end

function paths.ffmpeg()
    return options.ffmpeg_path ~= '' and options.ffmpeg_path or paths.private_tool('ffmpeg')
end

local function http_input(value)
    return value and value:sub(1, 8):lower():match('^https?://')
end

-- libmpv applies stream-lavf-o after http-proxy. The bundled ytdl_hook
-- records its route there. Preserve an explicit empty override as well.
-- nil leaves FFmpeg's defaults alone; false blocks unsafe forwarding.
function paths.ffmpeg_proxy(input, other)
    if not http_input(input) and not http_input(other) then return end
    local stream = mp.get_property_native('stream-lavf-o', {})
    local proxy = stream.http_proxy
    if proxy == nil then
        proxy = mp.get_property_native('http-proxy', '')
        if proxy == '' then return end
    end
    if proxy == '' then return '' end
    if type(proxy) ~= 'string' or not proxy:lower():match('^http://[^%s%c/@?#\\]+/?$') then return false end
    return 'http://' .. proxy:sub(8)
end

function paths.deno_option()
    local deno = paths.private_tool('deno')
    return deno and 'deno:' .. deno
end

function paths.capture_payload(payload)
    local root=paths.capture_root()
    if root~='' then payload.capture_root=root end
    local ffmpeg=paths.ffmpeg()
    if ffmpeg then payload.ffmpeg_path=ffmpeg end
    return payload
end

function paths.thumbnail_backend(configured)
    if options.mpv_path ~= '' then return options.mpv_path, 'local-config' end
    if configured ~= 'mpv' and configured ~= '' then return configured, 'thumbfast-config' end
    local frontend = executable(mp.get_property_native('user-data/frontend/process-path'))
    if frontend then return frontend, 'frontend' end
    -- mpv.net can omit frontend/process-path at script startup. Query only our
    -- numeric PID, with fixed code; no media, paths or settings become shell code.
    local pid = tonumber(mp.get_property_number('pid', 0))
    if pid and pid > 0 and pid == math.floor(pid) then
        local result = mp.command_native({name = 'subprocess', playback_only = false,
            capture_stdout = true, capture_stderr = true, args = {paths.powershell(),
                '-NoProfile', '-NonInteractive', '-Command',
                '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false);' ..
                '[Diagnostics.Process]::GetProcessById(' .. string.format('%.0f', pid) .. ').MainModule.FileName'}})
        local own = result and result.status == 0 and executable((result.stdout or ''):gsub('[\r\n]+$', ''))
        if own then return own, 'current-process' end
    end
    local config = mp.command_native({'expand-path', '~~/'})
    local parent = type(config) == 'string' and config:gsub('[/\\]+$', ''):match('^(.*)[/\\][^/\\]+$')
    local portable = parent and executable(utils.join_path(parent, 'mpvnet.exe'))
    if portable then return portable, 'portable-parent' end
    return configured, 'unresolved'
end

return paths
