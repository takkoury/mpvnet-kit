-- Own per-load URL preparation and the current input's link to its source page.
-- mpv keeps the original queue; only the current stream and file-local options change.
local M = {}

function M.bind(mp, utils, modules)
    local web_source, youtube_catalog = modules.web, modules.youtube
    local ytdl_result, paths = modules.extraction, modules.paths
    local origin = {}
    -- One in-memory association only; never retain request headers or infer a page from CID/CDN.
    local origin_path, origin_page, origin_active, origin_cid
    local initial_media, inherited_cid = true, nil
    local expanded_short_page

    function origin.capture(loaded)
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

    -- Never infer a shareable page solely from a CDN URL.
    local function address_for(path, parsed)
        if not parsed then return end
        if parsed.kind == 'cdn' then
            return origin_active and origin_path == path and origin_page or nil
        end
        return parsed.kind == 'bilibili' and parsed.page or path
    end

    function origin.address(path)
        return address_for(path, web_source.parse(path))
    end

    function origin.web_target()
        local path = mp.get_property('path')
        local parsed = web_source.parse(path)
        if not parsed then return end
        local address
        if parsed.kind == 'short' then
            address = expanded_short_page
        else
            address = address_for(path, parsed)
        end
        return web_source.resume_target(address, parsed.kind == 'cdn', origin_active and origin_cid)
    end

    function origin.resume_source(kind)
        if kind == 'url' then return true end
        if kind ~= 'page' then return end
        -- A browser-supplied CDN stream can have a page Referer, but reloading
        -- that queue entry would reopen the CDN URL instead of extracting the page.
        local source = web_source.parse(expanded_short_page or mp.get_property('path'))
        if not source or not source.submission then return end
        return ytdl_result.bilibili_part(ytdl_result.read(mp, utils), source.id, source.part or '1')
    end

    -- A later load can have the very same URL. No result belongs to it by URL alone.
    local attempt
    local function current(opened, input)
        return attempt == opened and mp.get_property('stream-open-filename') == input
    end

    local function retire()
        attempt, expanded_short_page, origin_active = nil, nil, false
    end
    mp.register_event('start-file', retire)
    mp.register_event('end-file', function()
        initial_media = false
        retire()
    end)
    mp.register_event('shutdown', retire)

    mp.add_hook('on_before_start_file', 50, function()
        -- Per-file options have not been applied yet. A process-wide CID belongs
        -- to the launching input, not to every later item in the same instance.
        inherited_cid = mp.get_opt('cid')
    end)

    local function apply_share_start(start_time)
        if not start_time or mp.get_property('file-local-options/start', 'none') ~= 'none'
            or mp.get_property_native('option-info/start/set-from-commandline')
            or mp.get_property_native('option-info/start/set-locally') then return end
        mp.set_property('file-local-options/start', start_time)
    end

    -- Resolve at open time so a queued item uses the current Windows proxy.
    -- An explicitly configured route (including yt-dlp's empty direct proxy) wins.
    local function use_youtube_system_proxy(hook, input, opened)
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
        local timer, timed_out
        local handle = mp.command_native_async({name='subprocess', playback_only=true,
            capture_stdout=true, capture_stderr=true, capture_size=2048,
            args={paths.powershell(), '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
                '-File', helper, input}}, function(ok, result)
            timer:kill()
            if not timed_out and ok and result and result.status == 0 and current(opened, input) then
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
        timer = mp.add_timeout(4, function()
            timed_out = true
            mp.abort_async_command(handle)
        end)
    end

    -- Apply the shared position before mpv's ytdl_hook (priority 10).
    -- The queue keeps the supplied link. Only this playback attempt changes source.
    mp.add_hook('on_load', 5, function(hook)
        local opened = {}
        attempt, expanded_short_page = opened, nil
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
            use_youtube_system_proxy(hook, input, opened)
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
                if ok and result and result.status == 0 and current(opened, input) then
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

    return origin
end

return M
