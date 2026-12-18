-- Focused playback actions shared by input.conf and ModernZ.
-- Explicit actions use short messages. Cache waits publish a persistent status.
local mp = require("mp")
local feedback_client = dofile(mp.command_native({'expand-path', '~~/script-modules/feedback.lua'})).new(mp)
local utils = require("mp.utils")
local web_source = dofile(mp.command_native({'expand-path', '~~/script-modules/web-source.lua'}))
local ytdl_result = dofile(mp.command_native({'expand-path', '~~/script-modules/ytdl-result.lua'}))
local live_room = dofile(mp.command_native({'expand-path', '~~/script-modules/live-playback.lua'})).new(mp, utils, feedback_client, ytdl_result)
local paths = dofile(mp.command_native({'expand-path', '~~/script-modules/mpvnet-paths.lua'}))
-- The Windows host enables defaults before mpv_initialize; enforce the user whitelist at runtime too.
mp.set_property_bool("input-default-bindings", false)
mp.set_property("osd-playing-msg", "")
-- mpv.net keeps _ as its menu placeholder; the menu command stays callable without a player key.
mp.add_forced_key_binding("_", "menu-placeholder", function() end)
local held, hold_timer
local seek_pending = false
local frame_pending = false
local reload_pending = false
local saved_video
local saved_video_revision
local mark
local reload_marks
local window_scale_timer
local path_requests = {}
local path_sequence = 0
-- One in-memory association only; never retain request headers or infer a page from CID/CDN.
local origin_path, origin_page, origin_active, origin_cid
local initial_media, inherited_cid = true, nil
local playback_entry_id, failure_source
local youtube_live_hint
local expanded_short_page

local function capture_media_origin(loaded)
    origin_active = false
    local path = mp.get_property('path')
    local source = web_source.parse(path)
    if not source then return end
    if source.kind == 'youtube' or source.kind == 'live' then return source.kind, source.id end
    if source.kind == 'bilibili' or (source.kind == 'short' and expanded_short_page) then return 'page' end
    if source.kind ~= 'cdn' then return 'url' end

    local function referrer(address)
        local page = web_source.parse(address)
        if page and page.kind == 'bilibili' then return page.page, page.id end
    end
    local option = 'referrer'
    local page, id = referrer(mp.get_property('file-local-options/referrer'))
    if not page then
        option = 'http-header-fields'
        local headers = mp.get_property_native('file-local-options/http-header-fields', {})
        for _, header in ipairs(type(headers) == 'table' and headers or {}) do
            if type(header) == 'string' and (header:match('^%s*([^:]+):') or ''):lower() == 'referer' then
                page, id = referrer(header:match('^[^:]+:%s*(.-)%s*$'))
                if page then break end
            end
        end
    end
    if not page then return 'url' end
    local cid = mp.get_opt('cid')
    local local_cid = cid ~= nil and cid ~= inherited_cid
        and mp.get_property_bool('option-info/script-opts/set-locally', false)
    -- A second episode can legitimately carry the same season Referer when
    -- both it and a new CID were supplied for that file.
    local explicit_season = id:sub(1, 2) == 'ss' and local_cid
        and mp.get_property_bool('option-info/' .. option .. '/set-locally', false)
    if not origin_page or page ~= origin_page or path == origin_path or explicit_season then
        local same = path == origin_path and page == origin_page and cid == origin_cid
        origin_cid = (initial_media or local_cid or same) and cid or nil
        origin_path, origin_page, origin_active = path, page, loaded
        return 'page'
    end
    return 'url'
end

local function media_address()
    local path = mp.get_property("path")
    if not path or path == "" then return nil, "PATH" end
    if path:find("://", 1, true) then
        local source = web_source.parse(path)
        if not source then return nil, 'URL' end
        if source.kind == 'cdn' then
            return origin_active and origin_path == path and origin_page or nil, 'URL'
        end
        return source.kind == 'bilibili' and source.page or path, 'URL'
    end
    local file = utils.file_info(path)
    if not file or not file.is_file then return nil, "PATH" end
    local normalized = mp.command_native({"normalize-path", path})
    return normalized and normalized:gsub("/", "\\"), "PATH"
end

local function time_text(value, hours)
    if not value then return hours and "--:--:--" or "--:--" end
    value = math.max(0, math.floor(value))
    if hours then
        return string.format("%02d:%02d:%02d", math.floor(value / 3600), math.floor(value / 60) % 60, value % 60)
    end
    return string.format("%02d:%02d", math.floor(value / 60), value % 60)
end

local function show_time()
    local current = mp.get_property_number("time-pos")
    local total = mp.get_property_number("duration")
    local hours = (current or 0) >= 3600 or (total or 0) >= 3600
    feedback_client.show(time_text(current, hours) .. " / " .. time_text(total, hours), 'action')
end

local function show_speed()
    local speed = mp.get_property_number("speed", 1)
    local number = string.format(speed % 1 == 0 and "%.1f" or "%g", speed)
    feedback_client.show("倍速 ×" .. number, 'action')
end

local function set_speed(value, quiet)
    value = tonumber(value)
    if not value then return end
    mp.commandv("no-osd", "set", "speed", value)
    if not quiet then show_speed() end
end

local function add_speed(value)
    value = tonumber(value)
    if not value then return end
    mp.commandv("no-osd", "add", "speed", value)
    show_speed()
end

local seek_timer = mp.add_timeout(0.15, function()
    -- A slow network seek must report its resolved time at playback-restart.
    if seek_pending and not mp.get_property_bool("seeking", false) then
        seek_pending = false
        show_time()
    end
end)
seek_timer:kill()

local function seek(value, flags)
    seek_pending = true
    seek_timer:kill()
    seek_timer:resume()
    mp.commandv("script-message-to", "modernz", "osc-show")
    mp.commandv("no-osd", "seek", value, flags or "relative+exact")
end

local function toggle_pause()
    local paused = not mp.get_property_bool("pause", false)
    mp.set_property_bool("pause", paused)
    feedback_client.show(paused and "已暂停" or "继续播放", 'action')
end

local function release_hold()
    if hold_timer then hold_timer:kill(); hold_timer = nil end
    if held and held.active then
        mp.set_property_number("speed", held.speed)
        mp.set_property_bool("pause", held.pause)
    end
    held = nil
end

local function space(event)
    if event.canceled then release_hold(); return end
    if event.event == "down" then
        if held then return end
        held = {speed = mp.get_property_number("speed", 1), pause = mp.get_property_bool("pause", false)}
        hold_timer = mp.add_timeout(0.25, function()
            if not held then return end
            held.active = true
            set_speed(2)
            mp.set_property_bool("pause", false)
        end)
    elseif event.event == "up" then
        local short = held and not held.active
        release_hold()
        if short then toggle_pause() end
    elseif event.event == "press" then
        toggle_pause()
    end
end

local function cycle_speed(values)
    local current = mp.get_property_number("speed", 1)
    local next_speed = 1
    for i, value in ipairs(values) do
        if current == value then next_speed = values[i % #values + 1]; break end
    end
    -- A value outside this particular cycle (including the other cycle) returns to 1.
    set_speed(next_speed)
end

mp.add_key_binding(nil, "space", space, {complex = true})
mp.add_key_binding(nil, "toggle-pause", toggle_pause)
mp.add_key_binding(nil, "frame-forward", function(event)
    if event.canceled or event.event == "up" then return end
    if event.event == "down" or event.event == "press" then frame_pending = false end
    -- Native repeated frame-step switches to continuous playback. Every forwarded
    -- command is fresh; allow at most one unfinished step, including on slow video.
    if frame_pending and not mp.get_property_bool("pause", false) then return end
    if not mp.get_property_native("current-tracks/video") or mp.get_property_bool("eof-reached", false) then return end
    frame_pending = mp.commandv("no-osd", "frame-step") == true
end, {complex = true})
for name, amount in pairs({["seek-back"] = -3, ["seek-forward"] = 3,
    ["seek-back-small"] = -1, ["seek-forward-small"] = 1,
    ["seek-back-large"] = -10, ["seek-forward-large"] = 10}) do
    mp.add_key_binding(nil, name, function() seek(amount) end, {repeatable = true})
end
mp.add_key_binding(nil, "speed-down", function() cycle_speed({1, 0.75, 0.5}) end)
mp.add_key_binding(nil, "speed-up", function() cycle_speed({1, 1.25, 1.5, 2}) end)
mp.add_key_binding(nil, "speed-reset", function() set_speed(1) end)
mp.add_key_binding(nil, "fullscreen", function()
    mp.set_property_bool("fullscreen", not mp.get_property_bool("fullscreen", false))
end)
mp.add_key_binding(nil, "ontop", function()
    local enabled = not mp.get_property_bool("ontop", false)
    mp.set_property_bool("ontop", enabled)
    feedback_client.show(enabled and "窗口已置顶" or "已取消置顶", 'action')
end)
mp.add_key_binding(nil, "window-100", function()
    if window_scale_timer then window_scale_timer:kill() end
    mp.set_property_bool("fullscreen", false)
    mp.set_property_bool("window-maximized", false)
    -- Force a changed property even after a manual resize left window-scale at 1.
    -- The tiny intermediate scale rounds to the same pixels for ordinary video sizes.
    mp.set_property_number("window-scale", 1.000001)
    window_scale_timer = mp.add_timeout(0.05, function()
        window_scale_timer = nil
        mp.set_property_number("window-scale", 1)
    end)
    feedback_client.show("窗口缩放 100%", 'action')
end)
mp.add_key_binding(nil, "media-info", function()
    mp.commandv('script-message-to', 'media_info', 'open')
end)
mp.add_key_binding(nil, "osc-visibility", function()
    local mode = mp.get_property_native("user-data/osc/visibility") == "never" and "auto" or "never"
    mp.commandv("script-message-to", "modernz", "osc-visibility", mode, "yes")
    if mode == "auto" then mp.commandv("script-message-to", "modernz", "osc-show") end
end)
mp.add_key_binding(nil, "copy-time", function()
    local current = mp.get_property_number("time-pos")
    if not current or current < 0 or current ~= current or current == math.huge then
        feedback_client.show("无可复制的时间", 'error')
        return
    end
    -- Round the full timestamp before splitting so milliseconds carry across minutes/hours.
    local milliseconds = math.floor(current * 1000 + 0.5)
    local seconds = math.floor(milliseconds / 1000)
    local text = time_text(seconds, true) .. string.format(".%03d", milliseconds % 1000)
    local ok = mp.set_property("clipboard/text", text)
    feedback_client.show(ok and "时间已复制" or "时间复制失败", ok and 'success' or 'error')
end)
mp.add_key_binding(nil, "copy-media-path", function()
    local address, kind = media_address()
    local ok = address and mp.set_property("clipboard/text", address)
    feedback_client.show((kind == "URL" and "网址" or "路径") .. (ok and "已复制" or "复制失败"), ok and 'success' or 'error')
end)
local function open_address(address, kind, done)
    local function finish(ok)
        if done then done(ok)
        elseif not ok then feedback_client.show(kind == "URL" and "网址打开失败" or "文件定位失败", 'error') end
    end
    if not address then finish(false); return end
    -- Windows mpv subprocess stdin_data is unreliable; transport data in one owned UTF-8 JSON file.
    path_sequence = path_sequence + 1
    local directory = os.getenv("TEMP") or os.getenv("TMP")
    local absolute = directory and (directory:match("^%a:[\\/]") or directory:match("^\\\\"))
    local metadata = absolute and utils.file_info(directory)
    if not metadata or not metadata.is_dir then finish(false); return end
    local request_path = utils.join_path(directory, "mpvnet-path-" .. tostring(mp.get_property_number("pid")) .. "-" .. tostring(mp.get_time()):gsub("%W", "") .. "-" .. path_sequence .. ".json")
    local file = io.open(request_path, "wb")
    if not file then finish(false); return end
    local written = file:write(utils.format_json({operation = kind == "URL" and "url" or "reveal", address = address}))
    local closed = file:close()
    if not written or not closed then os.remove(request_path); finish(false); return end
    local helper = mp.command_native({"expand-path", "~~/helpers/media-path-action.ps1"})
    path_requests[request_path] = mp.command_native_async({name = "subprocess", args = {
        paths.powershell(), "-NoProfile", "-NonInteractive", "-STA", "-ExecutionPolicy", "Bypass", "-File", helper, "-RequestPath", request_path,
    }, capture_stderr = true, playback_only = done ~= nil}, function(success, result)
        path_requests[request_path] = nil
        os.remove(request_path)
        finish(success and result and result.status == 0)
    end)
    return path_requests[request_path]
end
mp.add_key_binding(nil, "open-media-path", function()
    open_address(media_address())
end)

local web_resume = dofile(mp.command_native({'expand-path', '~~/script-modules/web-resume.lua'}))
local bili_catalog = dofile(mp.command_native({'expand-path', '~~/script-modules/bilibili-catalog.lua'}))
local youtube_catalog = dofile(mp.command_native({'expand-path', '~~/script-modules/youtube-catalog.lua'}))
local publish_web_resume = web_resume.bind(mp, utils, feedback_client, function()
    local source = web_source.parse(mp.get_property('path'))
    if not source then return end
    local address
    if source.kind == 'short' then address = expanded_short_page else address = media_address() end
    return web_source.resume_target(address, source.kind == 'cdn', origin_active and origin_cid)
end, open_address, web_source, bili_catalog)
mp.add_key_binding(nil, "clipboard-url", function()
    mp.commandv("script-message-to", "playlist_controls", "open-clipboard-url")
end)
mp.add_key_binding(nil, "save-mark", function()
    local current = mp.get_property_number("time-pos")
    if not current or not mp.get_property("path") then return end
    mark = current
    feedback_client.show("已标记 " .. time_text(mark, true), 'success')
end)
mp.add_key_binding(nil, "jump-mark", function()
    if mark == nil then feedback_client.show("尚无播放标记", 'error'); return end
    seek(mark, "absolute+exact")
end)
mp.add_key_binding(nil, "ab-loop", function()
    if not mp.get_property("path") then return end
    local a = mp.get_property_number("ab-loop-a")
    local b = mp.get_property_number("ab-loop-b")
    if a and b then
        mp.commandv("no-osd", "set", "ab-loop-a", "no")
        mp.commandv("no-osd", "set", "ab-loop-b", "no")
        feedback_client.show("A–B 循环已关闭", 'action')
        return
    end
    local current = mp.get_property_number("time-pos")
    if not current then return end
    if a then
        if current <= a then
            feedback_client.show("循环终点要晚于起点", 'error')
            return
        end
        mp.commandv("no-osd", "set", "ab-loop-count", "inf")
        mp.commandv("no-osd", "set", "ab-loop-b", current)
        feedback_client.show("A–B 循环已开启", 'action')
    else
        mp.commandv("no-osd", "set", "ab-loop-b", "no")
        mp.commandv("no-osd", "set", "ab-loop-a", current)
        feedback_client.show("循环起点 A  " .. time_text(current, true), 'action')
    end
end)
mp.add_key_binding(nil, "file-loop", function()
    local value = mp.get_property("loop-file", "no")
    local enabled = value ~= "no" and value ~= "0"
    mp.commandv("no-osd", "set", "loop-file", enabled and "no" or "inf")
    feedback_client.show(enabled and "单文件循环已关闭" or "单文件循环已开启", 'action')
end)
local function show_resume_position(position)
    feedback_client.show('播放停在 ' .. time_text(position, position >= 3600) .. '\n重新加载当前媒体可从这里继续', 'error')
end
local function network_resume_source()
    if failure_source == 'url' then return true end
    if failure_source ~= 'page' then return end
    -- A browser-supplied CDN stream can have a page Referer, but reloading
    -- that queue entry would reopen the CDN URL instead of extracting the page.
    local source = web_source.parse(expanded_short_page or mp.get_property('path'))
    if not source or not source.submission then return end
    return ytdl_result.bilibili_part(ytdl_result.read(mp, utils), source.id, source.part or '1')
end
local network_resume = dofile(mp.command_native({'expand-path', '~~/script-modules/network-resume.lua'})).new(
    mp, network_resume_source, show_resume_position, function()
        feedback_client.show('未能确认原分 P，沿用网页起点', 'notice')
    end, live_room.can_rejoin)

mp.add_key_binding(nil, "reload", function()
    local path = mp.get_property("path")
    local index = network_resume.prepare_reload()
    if index == false or (not path and not index) then return end
    release_hold()
    reload_pending = true
    -- Preserve only this explicit Reload of the same input; no media history/cache.
    reload_marks = path and {path = path, mark = mark, a = mp.get_property_number("ab-loop-a"),
        b = mp.get_property_number("ab-loop-b"), count = mp.get_property("ab-loop-count", "inf")}
    -- Reuse the playlist entry, including its external audio and per-entry options.
    if mp.commandv("no-osd", "playlist-play-index", index or "current") then
        mp.set_property_bool("pause", false)
    else
        reload_pending, reload_marks = false, nil
        network_resume.reload_rejected()
    end
end)
-- Callable without allocating an unspecified physical shortcut.
mp.add_key_binding(nil, "revert-seek", function()
    seek_pending = true
    seek_timer:kill(); seek_timer:resume()
    mp.commandv("script-message-to", "modernz", "osc-show")
    mp.commandv("no-osd", "revert-seek")
end)
mp.add_key_binding(nil, "audio-only", function()
    local revision=mp.get_property_native('user-data/mpvnet/video-selection-revision',0)
    if saved_video_revision ~= revision then saved_video=nil end
    local vid = mp.get_property_native("vid")
    local has_video = vid ~= nil and vid ~= "no" and vid ~= false and mp.get_property_native("current-tracks/video")
    if has_video then
        saved_video, saved_video_revision = vid, revision
        mp.commandv("no-osd", "set", "vid", "no")
    elseif saved_video ~= nil then
        local restore = saved_video
        saved_video = nil
        for _, track in ipairs(mp.get_property_native("track-list", {})) do
            if track.type == "video" and (restore == "auto" or tostring(track.id) == tostring(restore)) then
                mp.commandv("no-osd", "set", "vid", restore)
                return
            end
        end
    else
        if vid == "no" or vid == false then
            -- A new file has no saved selection; an explicit Restore uses auto.
            for _, track in ipairs(mp.get_property_native("track-list", {})) do
                if track.type == "video" then
                    mp.commandv("no-osd", "set", "vid", "auto")
                    return
                end
            end
        end
    end
end)
mp.register_script_message("seek", function(value, flags) seek(tonumber(value) or 0, flags) end)
mp.register_script_message("show-time", show_time)
mp.register_script_message("set-speed", function(value, mode) set_speed(value, mode == "quiet") end)
mp.register_script_message("add-speed", add_speed)
mp.register_event("playback-restart", function()
    if seek_pending then seek_pending = false; seek_timer:kill(); show_time() end
end)
mp.register_event("seek", function() frame_pending = false end)
mp.add_hook('on_before_start_file', 50, function()
    -- Per-file options have not been applied yet. A process-wide CID belongs
    -- to the launching input, not to every later item in the same instance.
    inherited_cid = mp.get_opt('cid')
end)
mp.register_event("start-file", function(event)
    playback_entry_id, failure_source, youtube_live_hint = event.playlist_entry_id, nil, nil
    expanded_short_page = nil
    origin_active = false
    frame_pending = false
    release_hold()
    saved_video = nil
    mark = nil
    mp.commandv("no-osd", "set", "ab-loop-a", "no")
    mp.commandv("no-osd", "set", "ab-loop-b", "no")
    seek_pending = false
    seek_timer:kill()
end)

local function apply_share_start(start_time)
    if not start_time or mp.get_property('file-local-options/start', 'none') ~= 'none'
        or mp.get_property_native('option-info/start/set-from-commandline')
        or mp.get_property_native('option-info/start/set-locally') then return end
    mp.set_property('file-local-options/start', start_time)
end

-- Resolve at open time so a queued item uses the current Windows proxy.
-- An explicitly configured route (including yt-dlp's empty direct proxy) wins.
local function use_youtube_system_proxy(hook, input)
    local raw_key = 'file-local-options/ytdl-raw-options'
    local http_key = 'file-local-options/http-proxy'
    local function available_options()
        local raw = mp.get_property_native(raw_key, {})
        if type(raw) == 'table' and raw.proxy == nil and mp.get_property(http_key, '') == ''
            and not mp.get_property_native('option-info/http-proxy/set-from-commandline')
            and not mp.get_property_native('option-info/http-proxy/set-locally') then return raw end
    end
    if not available_options() then return end
    local helper = mp.command_native({'expand-path', '~~/helpers/system-http-proxy.ps1'})
    hook:defer()
    local timer
    local handle = mp.command_native_async({name='subprocess', playback_only=true,
        capture_stdout=true, capture_stderr=true, capture_size=2048,
        args={paths.powershell(), '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
            '-File', helper, input}}, function(ok, result)
        timer:kill()
        if ok and result and result.status == 0 and mp.get_property('stream-open-filename') == input then
            local proxy = (result.stdout or ''):match('^(http://[^%s/@?#]+)[\r\n]*$')
            local raw = proxy and available_options()
            if raw then
                raw.proxy = proxy
                if mp.set_property_native(raw_key, raw) and not mp.set_property(http_key, proxy) then
                    raw.proxy = nil
                    mp.set_property_native(raw_key, raw)
                end
            end
        end
        hook:cont()
    end)
    timer = mp.add_timeout(4, function() mp.abort_async_command(handle) end)
end

-- Apply the shared position before mpv's ytdl_hook (priority 10).
-- The queue keeps the supplied link. Only this playback attempt changes source.
mp.add_hook('on_load', 5, function(hook)
    local input = mp.get_property('stream-open-filename', '')
    if not mp.get_property_native('options/ytdl') then return end
    local source = web_source.parse(input)
    if not source then return end
    if source.kind == 'youtube' then
        local deno = paths.deno_option()
        if deno then
            local key = 'file-local-options/ytdl-raw-options'
            local raw = mp.get_property_native(key, {})
            if type(raw) == 'table' and raw['js-runtimes'] == nil and raw['no-js-runtimes'] == nil then
                raw['js-runtimes'] = deno
                mp.set_property_native(key, raw)
            end
        end
        use_youtube_system_proxy(hook, input)
        return
    end
    if source.kind ~= 'short' then
        if source.stream_url then mp.set_property('stream-open-filename', source.stream_url) end
        apply_share_start(source.start)
        return
    end
    local code = source.code
    local windows = os.getenv('SystemRoot') or os.getenv('WINDIR')
    if not code or not windows then return end
    hook:defer()
    mp.command_native_async({name='subprocess', playback_only=true, capture_stdout=true,
        args={utils.join_path(windows, 'System32/curl.exe'), '--disable', '--silent', '--head',
            '--output', 'NUL', '--max-time', '4', '--write-out', '%{redirect_url}', 'https://b23.tv/' .. code}},
        function(ok, result)
            if ok and result and result.status == 0 and mp.get_property('stream-open-filename') == input then
                local target = web_source.parse(result.stdout, input)
                if target and target.kind == 'bilibili' and
                    mp.set_property('stream-open-filename', web_source.url_at_time(target.page, target.start)) then
                    expanded_short_page = target.page
                    apply_share_start(target.start)
                end
            end
            hook:cont()
        end)
end)
mp.add_hook('on_load', 7, function()
    local key = 'user-data/mpvnet/web-queue-source'
    mp.set_property_native(key, false)
    if not mp.get_property_native('options/ytdl') then return end
    local standalone = mp.get_property_number('playlist-count') == 1 and not mp.get_property('playlist/0/playlist-path')
    local input = mp.get_property('path')
    local source = web_source.parse(expanded_short_page or input)
    if not source then return end
    if source.kind == 'youtube' and source.page then
        local list, index, single = youtube_catalog.watch_list(source.id, source.rest)
        if not list or mp.get_property('stream-open-filename') ~= input then return end
        if not mp.set_property('stream-open-filename', single) then return end
        local raw = mp.get_property_native('file-local-options/ytdl-raw-options', {})
        if standalone and raw['no-playlist'] == nil then
            mp.set_property_native(key, {provider='youtube', id=mp.get_property_native('playlist/0/id'),
                content_id=source.id, playlist_id=list, index=index})
        end
        return
    end
    if not standalone or source.kind ~= 'bilibili' or source.id:sub(1, 2) == 'ss' then return end
    local id = mp.get_property_native('playlist/0/id')
    if id then
        local part = source.submission and (tonumber(source.part) or 1) or nil
        mp.set_property_native(key, {provider='bilibili', id=id, content_id=source.id, part=part})
    end
end)

-- File-local source metadata is available here even if opening the stream fails.
mp.add_hook('on_load', 50, function()
    local source, room_id = capture_media_origin(false)
    failure_source = source
    live_room.open(source == 'live' and room_id or nil)
end)
local function youtube_live_error(id)
    local delay = ytdl_result.match_error(mp, 'youtube', id, '^This live event will begin in (.+)%.$')
    if not delay then
        if ytdl_result.match_error(mp, 'youtube', id, '^This live stream recording is not available%.$') then
            return '这场 YouTube 直播的回放暂不可用'
        end
        return
    end
    local title = '这场 YouTube 直播尚未开始\n'
    local count, unit = delay:match('^(%d+) ([a-z]+)$')
    local units = {second='秒', minute='分钟', hour='小时', day='天', week='周', month='个月', year='年'}
    local label = unit and units[(unit:gsub('s$', ''))]
    if label and #count <= 4 then
        return title .. '约 ' .. count .. ' ' .. label .. '后开播'
    elseif delay == 'a few moments' then
        return title .. '即将开播，请稍后再打开'
    end
    return title .. '请按原网页的预告时间再打开'
end

mp.add_hook('on_unload', 60, function()
    if failure_source ~= 'youtube' then return end
    local source = web_source.parse(mp.get_property('path'))
    if source and source.kind == 'youtube' then youtube_live_hint = youtube_live_error(source.id) end
end)
mp.register_event("end-file", function(event)
    initial_media = false
    origin_active = false
    frame_pending = false
    release_hold()
    if event.reason ~= "stop" then reload_pending = false; reload_marks = nil end
    local resume_position, live_target = network_resume.ended(event)
    local retry_hint = live_target and '直播暂时无法连接\n网络恢复后请选择“重新加载当前媒体”'
    local source = playback_entry_id and playback_entry_id == event.playlist_entry_id and failure_source
    if source == 'live' then
        live_room.finish(event.reason, retry_hint)
    elseif resume_position then
        if event.reason == 'error' then
            feedback_client.show('暂时无法续播\n连接恢复后，请重新加载当前媒体', 'error')
        else
            show_resume_position(resume_position)
        end
    elseif event.reason == "error" then
        -- Never echo backend errors: they may contain private paths or URLs.
        local message
        if source == 'youtube' then
            message = youtube_live_hint or retry_hint or "无法播放此 YouTube 视频\n请检查 yt-dlp 和网络代理"
        elseif source == 'page' then
            message = "播放失败\n请回到原网页，再用外部播放器播放"
        elseif source == 'url' then
            message = "无法播放此网址\n请重新获取媒体直链后打开"
        elseif (event.error or event.file_error) == "unrecognized file format" then
            message = "不支持此格式\n请换一个文件"
        else
            message = "播放失败\n请检查文件或网址"
        end
        feedback_client.show(message, 'error')
    end
    playback_entry_id, failure_source, youtube_live_hint = nil, nil, nil
end)
mp.register_event("file-loaded", function()
    local source, id = capture_media_origin(true)
    failure_source = source
    if live_room.loaded(source == 'youtube' and id, youtube_catalog) then failure_source = 'live' end
    publish_web_resume(failure_source == 'page' or failure_source == 'youtube')
    if reload_marks and mp.get_property("path") == reload_marks.path then
        mark = reload_marks.mark
        mp.commandv("no-osd", "set", "ab-loop-count", reload_marks.count)
        mp.commandv("no-osd", "set", "ab-loop-a", reload_marks.a or "no")
        mp.commandv("no-osd", "set", "ab-loop-b", reload_marks.b or "no")
    end
    reload_marks = nil
    if reload_pending then reload_pending = false; mp.set_property_bool("pause", false) end
end)
mp.observe_property("focused", "bool", function(_, focused)
    if focused == false then release_hold() end
end)
mp.register_event("shutdown", function()
    release_hold()
    if window_scale_timer then window_scale_timer:kill(); window_scale_timer = nil end
    for path, request in pairs(path_requests) do mp.abort_async_command(request); os.remove(path) end
end)
capture_media_origin(true)

-- Report sustained underruns after a network stream with a known duration starts.
local buffering_key = 'user-data/mpvnet/feedback/buffering'
local buffering_eligible, buffering_visible = false, false

local function waiting_for_cache()
    return buffering_eligible and mp.get_property_bool('paused-for-cache') and not mp.get_property_bool('pause')
end

local buffering_timer = mp.add_timeout(1, function()
    if waiting_for_cache() then
        buffering_visible = true
        mp.set_property_native(buffering_key, '正在缓冲…')
    end
end)
buffering_timer:kill()

local function update_buffering()
    if waiting_for_cache() then
        if not buffering_visible and not buffering_timer:is_enabled() then buffering_timer:resume() end
    else
        buffering_timer:kill()
        if buffering_visible then
            buffering_visible = false
            mp.set_property_native(buffering_key, '')
        end
    end
end

local function clear_buffering()
    buffering_eligible = false
    update_buffering()
end

mp.register_event('playback-restart', function()
    buffering_eligible = mp.get_property_bool('demuxer-via-network') and mp.get_property_number('duration', 0) > 0
    update_buffering()
end)
mp.observe_property('paused-for-cache', 'bool', update_buffering)
mp.observe_property('pause', 'bool', update_buffering)
mp.register_event('end-file', clear_buffering)
mp.register_event('shutdown', clear_buffering)

mp.add_key_binding(nil, 'browser-guide', function()
    local function missing()
        feedback_client.show('网页指南或脚本不完整\n请重新运行安装程序，补装网页组件', 'error')
    end
    local directory = mp.command_native({'expand-path', '~~/kit-tools/browser'})
    if utils.file_info(directory) then
        -- An incomplete site selection must not silently broaden the script to both sites.
        local pointer = io.open(utils.join_path(directory, 'selected.txt'), 'rb')
        if not pointer then return missing() end
        local revision = pointer:read(65)
        pointer:close()
        if not revision or #revision ~= 64 or not revision:match('^%x+$') then return missing() end
        directory = utils.join_path(directory, revision)
    else
        directory = mp.command_native({'expand-path', '~~/browser'})
    end
    local guide = utils.join_path(directory, 'guide.html')
    local html = utils.file_info(guide)
    local script = utils.file_info(utils.join_path(directory, 'external-player.user.js'))
    if not (html and html.is_file and script and script.is_file) then return missing() end
    mp.commandv('script-message-to', 'mpvnet', 'shell-execute', guide)
end)
