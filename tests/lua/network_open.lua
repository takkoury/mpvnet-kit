-- The real URL hooks with one controlled proxy/redirect request per open.
local props, hooks, events = {}, {}, {}
local pending, deferred, continued
local mp = {
    get_property=function(name, default) return props[name] or default end,
    get_property_number=function(name, default) return props[name] or default end,
    get_property_native=function(name, default) if props[name] == nil then return default end; return props[name] end,
    set_property=function(name, value) props[name]=value; return true end,
    set_property_native=function(name, value) props[name]=value; return true end,
    command_native=function(command) assert(command[1]=='expand-path'); return command[2] end,
    get_property_bool=function(k) return props[k] end,
    get_opt=function(k) return props[k] end,
    register_event=function(name, fn) events[name]=fn end,
    add_hook=function(name, priority, callback) hooks[name]=hooks[name] or {}; hooks[name][priority]=callback end,
    command_native_async=function(command, callback) pending={command=command, done=callback}; return 7 end,
    add_timeout=function(_, fn)
        local request = pending
        request.timeout=fn
        return {kill=function() request.stopped=true end}
    end,
    abort_async_command=function(handle) assert(handle==7); pending.aborted=true end,
}
local deno_option
local paths = {powershell=function() return 'powershell.exe' end, deno_option=function() return deno_option end}
os.getenv=function() return 'Windows' end
local utils = {join_path=function(a,b) return a..'/'..b end}

local function module(name) return dofile(root..'/script-modules/'..name..'.lua') end
local origin=module('network-open').bind(mp, utils, {
    web=module('web-source'), youtube=module('youtube-catalog'),
    extraction=module('ytdl-result'), paths=paths,
})

local start = 'file-local-options/start'
local stream = 'stream-open-filename'
local short = 'https://b23.tv/Short12'
local page = 'https://www.bilibili.com/video/BV1Qgyfz1ERa/'
local episode = 'https://www.bilibili.com/bangumi/play/ep2687638'
local season = 'https://www.bilibili.com/bangumi/play/ss129142'

local function open(url, enabled, options)
    props = options or {} -- mpv restores per-file options when a file ends.
    events['start-file']()
    props.path = props.path or url
    props[stream], props['options/ytdl'] = url, enabled
    pending, deferred, continued = nil, 0, 0
    hooks.on_load[5]({
        defer=function() deferred=deferred+1 end,
        cont=function() continued=continued+1 end,
    })
    assert(deferred == (pending and 1 or 0) and continued == 0)
end

local function finish(redirect)
    assert(pending.command.playback_only)
    assert(pending.command.args[#pending.command.args] == short)
    pending.done(redirect ~= nil, redirect and {status=0, stdout=redirect})
    assert(continued == 1)
end
