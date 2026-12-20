-- Loaded as feedback-osd.lua in the isolated core. Observe the public
-- feedback channel and hold a real reload open until the test acts.
local scenario = os.getenv('MPVNET_RELOAD_CASE')
local online = scenario == 'online' or scenario == 'fallback'
local network = scenario:match('^network%-')
local count, gate = 0, nil

local function publish(key, value)
    mp.set_property_native('user-data/probe-' .. key, value)
end

mp.register_script_message('show', function(text)
    if text:find('已标记', 1, true) then publish('mark', 'saved') end
    if text == '尚无播放标记' then publish('mark', 'empty') end
end)
mp.set_property_native('user-data/mpvnet/feedback/ready', true)
mp.add_hook('on_load', 1, function(hook)
    count = count + 1
    if count == 2 and not online and not network and scenario ~= 'normal' then
        hook:defer()
        gate = hook
        publish('gate', 'waiting')
    end
end)
if network then
    mp.add_hook('on_unload', 51, function()
        if count == 1 then publish('stopped', mp.get_property_number('time-pos')) end
    end)
    mp.add_hook('on_load', 45, function()
        if scenario == 'network-reopen' and count == 2 then
            mp.commandv('no-osd', 'playlist-play-index', 'current')
        end
    end)
    mp.add_hook('on_preloaded', 90, function()
        publish('start', tonumber(mp.get_property('file-local-options/start')) or -1)
    end)
    local function check_progress(_, seconds)
        if count > 1 and seconds and seconds > 4.5 then
            publish('progressed', 'yes')
            mp.unobserve_property(check_progress)
        end
    end
    mp.observe_property('time-pos', 'number', check_progress)
end
mp.register_script_message('release', function()
    gate:cont()
    gate = nil
end)

if online then
    -- Only extraction and video height are synthetic. The audio decoder,
    -- playlist, reopens and one failed stream open belong to libmpv.
    local hd = {format_id='a', height=1080, vcodec='av1', acodec='none', protocol='https'}
    local sd = {format_id='b', height=720, vcodec='av1', acodec='none', protocol='https'}
    local audio = {format_id='en', language='en-US', acodec='opus', vcodec='none', protocol='https'}
    local data = {id='EFGHabcdefg', extractor_key='Youtube', formats={hd,sd,audio}}
    local heights = {}
    local proxy = setmetatable({}, {__index=mp})
    function proxy.get_property_native(key, ...)
        if key == 'user-data/mpv/ytdl/json-subprocess-result/stdout' then return 'fixture' end
        return mp.get_property_native(key, ...)
    end
    function proxy.get_property_number(key, ...)
        if key == 'video-params/h' then return data.requested_formats[1].height end
        return mp.get_property_number(key, ...)
    end
    mp.add_hook('on_load', 10, function()
        local format = mp.get_property('file-local-options/ytdl-format', '')
        local selected = format:find('b[height=720]', 1, true) and sd or hd
        data.requested_formats = {selected, audio}
        heights[count] = selected.height
        publish('heights', heights)
        if scenario == 'fallback' and count == 4 then
            mp.set_property('stream-open-filename', mp.command_native({'expand-path','~~/missing.wav'}))
        end
    end)
    local path = mp.command_native({'expand-path','~~/script-modules/online-tracks.lua'})
    local tracks = dofile(path).new(proxy, {parse_json=function() return data end})
    mp.register_script_message('choose', function()
        local ok, why = tracks.switch('video', tracks.catalog().video[2].row_id)
        assert(ok, why)
    end)
end

mp.register_event('playback-restart', function()
    publish('position', mp.get_property_number('time-pos'))
    publish('playing', count)
end)
publish('ready', 'yes')
