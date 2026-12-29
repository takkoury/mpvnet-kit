-- https://github.com/itKelis/MPV-Play-BiliBili-Comments
-- Local compatibility changes 2026-10-07: subtitle ownership and playback-bound callbacks.
-- Local feedback changes 2026-11-06: Chinese messages and generation-owned loading status.
-- Local playback changes 2026-12-29: independent composition, settings and ASS fallback.
-- Local font selection 2026-12-29: share the chosen family across renderers.
-- Local fixes 2026-12-30: confirm display, retry sources and restore previews.
-- Upstream GPLv3 license is retained in LICENSE.

local mp = require 'mp'
local utils = require 'mp.utils'
local options = require 'mp.options'

local o = {
	--是否自动显示弹幕
	autoplay = true,
	--最小弹幕数量
	mincount = 1,
	--弹幕字体
	fontname = "sans-serif",
	--弹幕字体大小
	fontsize = "50",
	--弹幕不透明度(0-1)
	opacity = "0.95",
	--滚动弹幕显示的持续时间 (秒)
	duration_marquee = "10",
	--静止弹幕显示的持续时间 (秒)
	duration_still = "5",
	--保留底部多少高度的空白区域 (取值0.0-1.0)
	percent = "0.75",
	--弹幕屏蔽的关键词文件路径，支持绝对和相对路径
	filter_file = "",
	--兼容旧配置键，弹幕不再修改视频滤镜
	fps_vf = false,
	--是否在osd显示日志
	log_osd = false,
	-- 使用随包的 Python 转换器；关闭后不加载弹幕
	use_python = true,
	-- python可执行文件路径，默认为环境变量的python，若无法运行请指定 python[.exe] 的路径
	python_path = "python",
}

options.read_options(o, "bilibiliAssert")
local feedback_client = dofile(mp.command_native({'expand-path', '~~/script-modules/feedback.lua'})).new(mp)
local paths = dofile(mp.command_native({'expand-path', '~~/script-modules/mpvnet-paths.lua'}))
local function python_path()
    if paths.options.python_path ~= '' then return paths.options.python_path end
    if o.python_path == 'python' or o.python_path == 'python.exe' then
        return paths.private_tool('python') or o.python_path
    end
    return o.python_path
end

local directory = mp.get_script_directory()
local ass = dofile(utils.join_path(directory, 'ass-track.lua'))
local settings = dofile(mp.command_native({'expand-path', '~~/script-modules/user-settings.lua'}))
local root = 'user-data/mpvnet/danmaku/'
local surface = root .. 'surface'
local request = root .. 'request'
local active, intent, pending, preview_timer, startup_timer
local serial, shutting_down = 0, false
local output_prefix = 'bilibili-' .. (mp.get_property('pid') or '0') .. '-' .. os.time()
    .. '-' .. tostring(mp.get_time()):gsub('%D', '') .. '-'

local function number(value, default, min, max)
    local v = tonumber(value)
    if v and v >= min and v <= max then return v end
    return default
end

-- An existing custom ASS appearance keeps its renderer until a user chooses
-- the independent layer. Inherited values never overwrite the options file.
local legacy_style = o.fontname ~= 'sans-serif' or tonumber(o.fontsize) ~= 50 or o.fps_vf
local font_field = settings.field('danmaku.font')
local preferences = {
    autoplay = o.autoplay, renderer = legacy_style and 'ass' or 'independent',
    font = settings.valid(font_field, o.fontname) and o.fontname or font_field.default,
    area = 1 - number(o.percent, .75, 0, 1), opacity = number(o.opacity, .95, 0, 1),
    scale = number(o.fontsize, 50, 1, 500) / 50,
    speed = 10 / number(o.duration_marquee, 10, .1, 120),
    protect = tonumber(o.percent) == nil or tonumber(o.percent) >= .25,
    scroll = true, still = true, color = true, advanced = true,
}

-- During a preview, keep the original field values for finding the
-- previously rendered ASS. Fields without a draft follow the live values.
local saved = setmetatable({}, {__index=preferences})

local function feedback(text, kind)
    if not shutting_down then feedback_client.show(text, kind) end
end

local function loading(on)
    mp.set_property_native('user-data/mpvnet/feedback/danmaku', on and '正在加载弹幕…' or '')
    if on and not feedback_client.is_ready() then feedback('正在加载弹幕…', 'action') end
end

local function status(session)
    mp.set_property_native(root .. 'status', session and {
        mode = session.mode or 'loading', shown = session.shown == true,
        ordinary = session.ordinary or 0, positioned = session.positioned or 0,
        fallback = session.fallback == true or (session.mode == 'ass' and preferences.renderer == 'independent'),
    } or false)
end

local function fresh_id()
    serial = serial + 1
    return serial
end

local function stop_waiting()
    if startup_timer then startup_timer:kill(); startup_timer = nil end
end

local function release_layer(session)
    stop_waiting()
    session.running = false
    if session.layer then
        session.layer = nil
        mp.set_property_native(request, false)
    end
end

local function cancel_worker()
    local old = pending
    pending = nil
    if old then
        old.timer:kill()
        mp.abort_async_command(old.token)
    end
end

local function remove_file(path, attempt)
    if not path then return end
    local ok, _, code = os.remove(path)
    -- Windows may hold the file until an aborted worker closes its handle.
    -- Each output name is unique. Never delay playback or retry indefinitely.
    attempt = attempt or 1
    if not ok and (code == 13 or code == 32) and not shutting_down and attempt <= 3 then
        mp.add_timeout(.1 * 4 ^ (attempt - 1), function() remove_file(path, attempt + 1) end)
    end
end

local function discard_backup(session)
    if session.backup then remove_file(session.backup.ass); session.backup = nil end
end

function Danmaku_terminate()
    if preview_timer then preview_timer:kill(); preview_timer = nil end
    cancel_worker()
    loading(false)
    local session = active
    active = nil
    if not session then return end
    release_layer(session)
    ass.detach()
    remove_file(session.ass)
    discard_backup(session)
    remove_file(session.events)
    status(nil)
    if o.log_osd then feedback('弹幕已清除', 'action') end
end

local function mode_for(session, p)
    local state = mp.get_property_native(surface)
    if (p or preferences).renderer == 'independent' and not session.fallback and
        type(state) == 'string' and (state == 'idle' or state:match('^active:') or state:match('^failed:')) then
        return 'independent'
    end
    return 'ass'
end

local function options_for(session, p)
    p = p or preferences
    local mode = mode_for(session, p)
    local area = p.protect and math.min(p.area, .75) or p.area
    local show = (p.scroll and 's' or '') .. (p.still and 'f' or '')
        .. (p.color and 'c' or '') .. (p.advanced and 'a' or '')
    local scrolling = 10 / p.speed
    local fixed = number(o.duration_still, 5, .1, 120)
    local scale = p.scale
    local key = mode
    if mode == 'ass' then
        key = table.concat({mode, show, scale, area, p.opacity, scrolling, p.font}, ':')
    elseif session.positioned ~= 0 then
        -- Only positioned rows use ASS while the independent layer is active.
        key = mode .. (p.advanced and ((p.color and ':color:' or ':white:') .. p.font) or ':off')
    end
    return {mode=mode, key=key, show=show, area=area, font=p.font, scale=scale, opacity=p.opacity,
        scrolling=scrolling, fixed=fixed, scroll=p.scroll, still=p.still, color=p.color}
end

-- Do not commit a manual enable on request submission. The matching
-- compositor acknowledgement or a selected ASS track confirms it.
local function visibility(session, shown)
    session.shown = shown
    status(session)
    if shown and session.toggle then
        session.toggle, intent = nil, true
        feedback('弹幕已开启', 'action')
    end
end

local function reconcile_subtitles()
    -- Read the current selection even if this notification was queued
    -- before our own detach + attach. Never restore a superseded track ID.
    if active and ass.reconcile() then
        active.displaced = true
        visibility(active, active.running == true)
    end
end
mp.observe_property('secondary-sid', 'native', reconcile_subtitles)
mp.observe_property('current-tracks/sub2/id', 'native', reconcile_subtitles)

local apply
local function fallback(session)
    if session ~= active or session.fallback then return end
    release_layer(session)
    session.fallback = true
    visibility(session, ass.selected())
    apply(session)
end

mp.observe_property(surface, 'native', function(_, value)
    local session = active
    if not session or type(value) ~= 'string' then return end
    if session.waiting and not session.hidden and mode_for(session) == 'independent' then
        apply(session)
        return
    end
    if not session.layer then return end
    if value == 'failed:' .. session.layer or value == 'unavailable' then
        fallback(session)
    elseif value:match('^active:(%d+):') == tostring(session.layer) then
        stop_waiting()
        if not session.running then
            session.running = true
            visibility(session, true)
        end
    end
end)

local function activate_layer(session, opts)
    stop_waiting()
    session.layer = fresh_id()
    local id = session.layer
    startup_timer = mp.add_timeout(3, function()
        if startup_timer and active == session and session.layer == id then fallback(session) end
    end)
    local ok = mp.set_property_native(request, {
        serial=id, file=session.file, area=opts.area, scale=opts.scale, opacity=opts.opacity,
        font=opts.font == 'sans-serif' and 'Microsoft YaHei' or opts.font,
        scrolling=opts.scrolling, fixed=opts.fixed, scroll=opts.scroll, still=opts.still, color=opts.color,
    })
    if not ok then fallback(session) end
    return ok
end

local function present(session, opts)
    local count = 0
    if opts.mode == 'independent' and opts.area > 0 and opts.opacity > 0 then
        if opts.scroll then count = count + session.scroll + (opts.color and session.color_scroll or 0) end
        if opts.still then count = count + session.still + (opts.color and session.color_still or 0) end
    end
    local enabled = session.toggle or (not session.hidden and (intent == true or
        (intent == nil and preferences.autoplay and count + session.written >= o.mincount)))
    local independent = enabled and count > 0
    if not independent then release_layer(session) end
    local attached, err
    if enabled and session.ass and not session.displaced then
        attached, err = ass.attach(session.ass, session.reloadable)
    else
        ass.detach()
    end
    if independent and not activate_layer(session, opts) then return end
    local manual = session.toggle
    visibility(session, session.running == true or attached == true)
    if manual then
        if not session.shown and not independent then
            session.toggle = nil
            feedback(err or '无可用弹幕', err and 'error' or 'notice')
            return
        end
    elseif err then
        feedback(independent and '保留原字幕，已跳过高级弹幕' or err, independent and 'notice' or 'error')
        return
    elseif session.fallback and attached and not session.notified then
        session.notified = true
        feedback('独立弹幕不可用，已切换到兼容模式', 'notice')
    end
    return true
end

local function fail(session, message)
    if session ~= active then return end
    session.toggle = nil
    if not session.ready then Danmaku_terminate() end
    feedback(message, 'error')
end

-- A preview can produce several different ASS files. Keep at most one
-- previous result, the saved appearance that Cancel must be able to restore.
local function use_output(session, opts, path, written)
    if session.ass then ass.detach() end
    if session.ready and session.key == options_for(session, saved).key then
        discard_backup(session)
        session.backup = {key=session.key, ass=session.ass, written=session.written}
    else
        remove_file(session.ass)
    end
    session.ass, session.written = path, written
    session.mode, session.ready = opts.mode, true
    session.key = opts.mode == 'independent' and session.positioned == 0 and opts.mode or opts.key
end

local function convert(session, opts)
    local reuse = session.ready
    if not reuse then
        session.file = output_prefix .. fresh_id()
        session.events = utils.join_path(session.dir, session.file .. '.events')
        session.waiting, session.mode = nil, nil
        status(session)
    end
    -- A cancelled first load can be retried in the same media session.
    -- Its callback must retain the old path even after a new load starts.
    local events = session.events
    local output = utils.join_path(session.dir, output_prefix .. fresh_id() .. '.ass')
    local width, height = 1920, 1080
    local aspect = mp.get_property_number('width', 16) / mp.get_property_number('height', 9)
    if aspect > width / height then height = math.max(1, math.floor(width / aspect))
    elseif aspect > 0 then width = math.max(1, math.floor(height * aspect)) end
    local args = {
        python_path(), '-B', utils.join_path(directory, 'Danmu2Ass.py'),
        '-o', output, '-s', width .. 'x' .. height, '--font=' .. opts.font,
        '-fs', tostring(50 * opts.scale), '-a', tostring(opts.opacity),
        '-dm', tostring(opts.scrolling), '-ds', tostring(opts.fixed),
        '-flf', mp.command_native({'expand-path', o.filter_file}),
        '-p', tostring(math.floor((1 - opts.area) * height)),
        '--events', events, '--display', opts.mode, '--show=' .. opts.show, '-r',
    }
    if reuse then args[#args + 1] = '--reuse' end
    args[#args + 1] = session.cid
    local job = {key=opts.key, manual=session.toggle}
    pending = job
    if not reuse then loading(true) end
    job.timer = mp.add_timeout(18, function()
        if pending ~= job then return end
        cancel_worker()
        loading(false)
        fail(session, '弹幕加载超时')
    end)
    job.token = mp.command_native_async({
        name='subprocess', playback_only=true, capture_stdout=true, capture_stderr=true,
        capture_size=4096, args=args,
    }, function(ok, result)
        job.timer:kill()
        local current = pending == job
        if current then pending = nil; loading(false) end
        if not current or session ~= active or session.media ~= mp.get_property('path') then
            -- A cancelled worker may finish creating its output after end-file.
            remove_file(output)
            -- A superseded preview shares its cache with the new preview.
            -- Once the media is retired no later worker can need this file.
            if not reuse or session ~= active then remove_file(events) end
            return
        end
        local scroll, color_scroll, still, color_still, positioned, written
        if ok and result and result.status == 0 then
            scroll, color_scroll, still, color_still, positioned, written = (result.stdout or ''):match(
                '^KitDanmaku/1 (%d+) (%d+) (%d+) (%d+) (%d+) (%d+)%s*$')
        end
        local meta = written and tonumber(written) > 0 and utils.file_info(output)
        if not scroll or (tonumber(written) > 0 and not (meta and meta.is_file)) then
            remove_file(output)
            local init = result and result.error_string == 'init'
            mp.msg.info(init and 'DANMAKU LOAD FAILED: python-start' or 'DANMAKU LOAD FAILED: worker')
            fail(session, init and '弹幕加载失败\n请检查 Python 路径' or '弹幕加载失败')
            return
        end
        session.scroll, session.color_scroll = tonumber(scroll), tonumber(color_scroll)
        session.still, session.color_still = tonumber(still), tonumber(color_still)
        session.ordinary = session.scroll + session.color_scroll + session.still + session.color_still
        session.positioned = tonumber(positioned)
        if session.ordinary + session.positioned == 0 then
            Danmaku_terminate()
            feedback('无可用弹幕', 'notice')
            return
        end
        use_output(session, opts, meta and output or nil, tonumber(written))
        local manual = session.toggle
        if apply(session) and not reuse and not manual and not session.hidden then
            feedback('弹幕已加载', 'success')
        end
    end)
end

apply = function(session)
    if active ~= session then return end
    local opts = options_for(session)
    if pending and (not session.ready or pending.key == opts.key) then return end
    cancel_worker()
    if session.key ~= opts.key then
        if opts.mode == 'ass' and not ass.available() then
            release_layer(session)
            session.toggle = nil
            if not session.ready then
                -- Retain only this media's source until we can display it.
                session.waiting, session.mode = true, 'waiting'
            end
            visibility(session, false)
            feedback(session.fallback and '独立弹幕不可用，次字幕已占用' or '次字幕已占用，无法加载弹幕', 'error')
            return
        end
        if session.backup and session.backup.key == opts.key then
            local restore = session.backup
            session.backup = nil
            use_output(session, opts, restore.ass, restore.written)
        elseif session.ready and opts.mode == 'independent' and
               (session.positioned == 0 or not preferences.advanced) then
            -- The ordinary layer consumes the existing events directly.
            use_output(session, opts, nil, 0)
        else
            convert(session, opts)
            return
        end
    end
    if not next(saved) then discard_backup(session) end
    return present(session, opts)
end

local function schedule()
    if not active or active.hidden then return end
    if not active.ready and not (active.waiting and mode_for(active) == 'independent') then return end
    if preview_timer then preview_timer:kill() end
    local session = active
    preview_timer = mp.add_timeout(mode_for(session) == 'ass' and .20 or .045, function()
        preview_timer = nil
        apply(session)
    end)
end

for _, field in ipairs(settings.fields) do
    local key = field.id:match('^danmaku%.(.+)$')
    if key then
        settings.owner(mp, {
            id=field.id, default_source='弹幕配置', initialize_on_ready=key == 'autoplay',
            read=function() return preferences[key] end,
            write=function(value, reason)
                if reason == 'preview' then
                    if rawget(saved, key) == nil then saved[key] = preferences[key] end
                else
                    saved[key] = nil
                end
                if value ~= preferences[key] then preferences[key] = value; schedule() end
                return true
            end,
        })
    end
end

local function valid_cid(value)
    return type(value) == 'string' and #value <= 18 and value:match('^[1-9]%d*$')
end

function Danmaku_process(cid, reloadable)
    if not valid_cid(cid) then return end
    if not o.use_python then feedback('弹幕加载失败', 'error'); return end
    local dir = paths.temp_directory()
    if not dir then feedback('弹幕加载失败', 'error'); return end
    local session = {media=mp.get_property('path'), cid=cid, reloadable=reloadable, dir=dir}
    if active then Danmaku_terminate() end
    active = session
    apply(session)
end

function Danmaku_toggle()
    local session = active
    if not session or session.media ~= mp.get_property('path') or
       not (session.ready or session.waiting or session.toggle) then
        feedback('无可用弹幕', 'error')
        return
    end
    reconcile_subtitles()
    if session.toggle or session.layer or ass.selected() then
        local cancelling = session.toggle
        session.toggle, session.hidden = nil, true
        if not cancelling then intent = false end
        if cancelling and pending and pending.manual then
            cancel_worker()
            if not session.ready then
                loading(false)
                remove_file(session.events)
                session.file, session.events = nil, nil
                session.waiting, session.mode = true, 'waiting'
            end
        end
        release_layer(session)
        ass.detach()
        visibility(session, false)
        feedback(cancelling and '已取消开启弹幕' or '弹幕已关闭', 'action')
        return
    end
    -- An existing user subtitle always wins. A later D can retry after
    -- releasing the slot or switching back to the independent renderer.
    session.hidden, session.displaced = nil, nil
    session.toggle = true
    apply(session)
end

-- Browser hand-off can set a process-wide cid. Pin it to its original
-- media instead of accidentally carrying it into every subsequent file.
local initial_cid, initial_path
local function check_source()
    local path = mp.get_property('path')
    local cid = mp.get_opt('cid')
    if not path then return end
    if cid ~= initial_cid then initial_cid, initial_path = cid, path end
    if path:find('^%a[%w.+-]-://') then
        for _, row in ipairs(mp.get_property_native('track-list') or {}) do
            local file = row['external-filename']
            if row.type == 'sub' and row.lang == 'danmaku' and type(file) == 'string' then
                local track_cid = file:match('/(%d+)%.xml$')
                if row.id and valid_cid(track_cid) then
                    mp.commandv('sub-remove', row.id)
                    Danmaku_process(track_cid, true)
                    return
                end
            end
        end
    end
    if path == initial_path then Danmaku_process(cid, true) end
end

mp.register_event('file-loaded', check_source)
-- At end-file the track list may already be empty even though mpv has
-- retained the secondary slot's visibility and ASS override options.
mp.add_hook('on_unload', 80, function()
    if active then Danmaku_terminate() end
end)
mp.register_event('end-file', Danmaku_terminate)
mp.register_event('shutdown', function() shutting_down = true; Danmaku_terminate() end)
mp.register_script_message('load-danmaku', function(cid) Danmaku_process(cid) end)
mp.add_key_binding(nil, 'toggle', Danmaku_toggle)
