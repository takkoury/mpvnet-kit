-- One selector session owns track, chapter, subtitle line, device, binding, property, playlist, saved media and menu submissions.
-- mpv normalizes this filename to the script name track_selection.
local mp = require('mp')
local selector
local active_session = {}
local history_data, watch_later_data, subtitle_lines
local bindings_data, binding_labels
local properties_data
local menu_data, playlist_data
local online_module, online_state
local kinds = {
    all = {label='全部轨道'},
    audio = {property='aid', type='audio', label='音轨'},
    video = {property='vid', type='video', label='视频轨'},
    subtitle = {property='sid', type='sub', label='字幕'},
    primary = {property='sid', type='sub', label='主字幕', other='secondary-sid', other_label='次字幕'},
    secondary = {property='secondary-sid', type='sub', label='次字幕', other='sid', other_label='主字幕'},
    chapter = {property='chapter', label='章节'},
    lines = {label='字幕行'},
    edition = {property='edition', label='媒体版本'},
    device = {property='audio-device', label='音频设备'},
    history = {label='播放历史'},
    watchlater = {label='稍后继续播放'},
    bindings = {label='快捷键'},
    properties = {label='播放器属性', open_error='无法打开播放器属性选择器，请重试。'},
    menu = {label='屏幕内主菜单', open_error='无法打开屏幕内主菜单，请重试。', closed='菜单已关闭，请重新打开。'},
    playlist = {label='播放列表', open_error='无法打开播放列表选择器，请重试。', closed='播放列表已关闭，请重新打开。'},
}

local function valid_device_name(name)
    return type(name) == 'string' and name:match('%S') and not name:find('[%z\1-\31\127]')
end

-- Walk backward over UTF-8 continuation bytes, so a short identifier never
-- starts in the middle of a character. Raw names remain unchanged for submit.
local function name_suffix(name, count)
    local start = #name + 1
    for _ = 1, count do
        if start <= 1 then break end
        start = start - 1
        while start > 1 and name:byte(start) >= 128 and name:byte(start) < 192 do start = start - 1 end
    end
    return name:sub(start)
end

local function output_devices(session)
    local device_ids, device_names = session.device_ids, session.device_names
    local source = mp.get_property_native('audio-device-list', {})
    local rows, seen, bases = {}, {}, {}
    for _, device in ipairs(type(source) == 'table' and source or {}) do
        local name = type(device) == 'table' and device.name
        if valid_device_name(name) and not seen[name] then
            seen[name] = true
            if not device_ids[name] then
                local id = #device_names + 1
                device_ids[name] = id
                device_names[id] = name
            end
            local description = type(device.description) == 'string' and device.description:match('%S') and device.description or name
            local title = name == 'auto' and '自动选择' or description
            title = title:gsub('[%z\1-\31\127]', ' ')
            rows[#rows + 1] = {id=device_ids[name], title=title, device_name=name, detail_title=description}
            bases[title] = (bases[title] or 0) + 1
        end
    end
    -- Reserve all readable names before adding suffixes. This also prevents a
    -- generated suffix from colliding with another device's literal description.
    local ordered, used = {}, {}
    for _, row in ipairs(rows) do ordered[#ordered + 1] = row end
    table.sort(ordered, function(a, b) return a.id < b.id end)
    for _, row in ipairs(ordered) do
        local base = row.title
        if bases[base] > 1 and row.device_name ~= 'auto' then
            local count, title = 6
            while true do
                local suffix = name_suffix(row.device_name, count)
                title = base .. ' · ' .. suffix
                local collision = bases[title] or used[title]
                for _, other in ipairs(rows) do
                    if other ~= row and other.title == base and
                        name_suffix(other.device_name, count) == suffix then collision = true end
                end
                if not collision then break end
                if suffix == row.device_name then
                    title = title .. ' #' .. row.id
                    while bases[title] or used[title] do title = title .. ' #' .. row.id end
                    break
                end
                count = count + 1
            end
            row.title = title
        end
        used[row.title] = true
    end
    session.device_rows = rows
    return rows
end

local function chapter_list()
    local source = mp.get_property_native('chapter-list', {})
    local snapshot = {}
    for index, chapter in ipairs(type(source) == 'table' and source or {}) do
        snapshot[index] = {
            time=type(chapter) == 'table' and chapter.time or nil,
            title=type(chapter) == 'table' and type(chapter.title) == 'string' and chapter.title or '',
        }
    end
    return snapshot
end

local function same_chapters(left, right)
    if not left or #left ~= #right then return false end
    for index, chapter in ipairs(left) do
        local other = right[index]
        local same_time = chapter.time == other.time or
            (type(chapter.time) == 'number' and chapter.time ~= chapter.time and
                type(other.time) == 'number' and other.time ~= other.time)
        if not same_time or chapter.title ~= other.title then return false end
    end
    return true
end

local function valid_time(value)
    return type(value) == 'number' and value >= 0 and value < math.huge
end

local function chapter_tracks(chapter_snapshot)
    local duration = mp.get_property_native('duration')
    local hours = valid_time(duration) and duration >= 3600
    for _, chapter in ipairs(chapter_snapshot or {}) do
        if valid_time(chapter.time) and chapter.time >= 3600 then hours = true end
    end
    local tracks = {}
    for index, chapter in ipairs(chapter_snapshot or {}) do
        if valid_time(chapter.time) then
            local seconds = math.floor(chapter.time)
            tracks[#tracks + 1] = {id=index, title=chapter.title,
                time_text=hours and string.format('%02.0f:%02d:%02d',
                    math.floor(seconds / 3600), math.floor(seconds / 60) % 60, seconds % 60) or
                    string.format('%02d:%02d', math.floor(seconds / 60), seconds % 60)}
        end
    end
    return tracks
end

local function edition_list()
    local list=mp.get_property_native('edition-list',{})
    local out={}
    for index,item in ipairs(type(list)=='table' and list or {}) do
        out[index]={edition_id=type(item)=='table' and item.id or nil,
            title=type(item)=='table' and type(item.title)=='string' and item.title or ''}
    end
    return out
end
local function same_editions(left,right)
    if not left or #left~=#right then return false end
    for index,item in ipairs(left) do
        if item.edition_id~=right[index].edition_id or item.title~=right[index].title then return false end
    end
    return true
end
local function edition_tracks(edition_snapshot)
    local out={}
    for index,item in ipairs(edition_snapshot or {}) do
        local number=type(item.edition_id)=='number' and item.edition_id>=0 and item.edition_id<math.huge and
            item.edition_id==math.floor(item.edition_id) and item.edition_id+1 or index
        out[#out+1]={id=index,title=item.title:match('%S') and item.title or '版本 '..number,number_text=tostring(number)}
    end
    return out
end
local function subtitle_slot_id(property)
    local current=mp.get_property_native(property)
    if current=='auto' then
        current=mp.get_property_native(property=='sid' and 'current-tracks/sub/id' or 'current-tracks/sub2/id')
    end
    local id=tonumber(current)
    return id and id>0 and id<math.huge and id==math.floor(id) and id or 0
end
local function current_id(session, kind)
    if kind=='all' then return 0 end
    if kinds[kind].other then return subtitle_slot_id(kinds[kind].property) end
    if kind=='edition' then
        local current=mp.get_property_native('current-edition')
        return type(current)=='number' and current>=0 and current==math.floor(current) and
            current<#(session.edition_snapshot or {}) and current+1 or 0
    end
    local definition = kinds[kind]
    local current = mp.get_property_native(definition.property)
    if current == 'auto' and definition.type then
        return mp.get_property_native('current-tracks/' .. definition.type .. '/id')
    end
    if kind == 'device' then
        for _, row in ipairs(session.device_rows or {}) do if row.device_name == current then return row.id end end
        return 0
    end
    if kind ~= 'chapter' then return current end
    current = tonumber(current)
    return current and current >= 0 and current < math.huge and current == math.floor(current) and current + 1 or 0
end

-- UI identities are session-local and never shared across native track types.
local track_kinds={video='video',audio='audio',sub='primary'}
local function all_tracks(session)
    local track_ids, track_targets = session.track_ids, session.track_targets
    local source=mp.get_property_native('track-list',{})
    local rows,seen={},{}
    for _,type_name in ipairs({'video','audio','sub'}) do
        local kind=track_kinds[type_name]
        for _,track in ipairs(type(source)=='table' and source or {}) do
            local real_id=type(track)=='table' and track.id
            if type(track)=='table' and track.type==type_name and type(real_id)=='number' and
                real_id>0 and real_id<math.huge and real_id==math.floor(real_id) then
                local key=type_name..':'..real_id
                if not seen[key] then
                    seen[key]=true
                    if not track_ids[key] then
                        local id = #track_targets + 1
                        track_ids[key] = id
                        track_targets[id] = {kind=kind,id=real_id}
                    end
                    local row={};for name,value in pairs(track) do row[name]=value end
                    row.id=track_ids[key];row.number_text=tostring(real_id)
                    row.display_kind=kind;row.current=real_id==tonumber(current_id(session, kind))
                    if kind=='primary' and real_id==subtitle_slot_id('secondary-sid') then
                        row.blocked_reason='该轨道已用于次字幕，不能同时用于主字幕。'
                        row.slot_label='已用于次字幕'
                    end
                    rows[#rows+1]=row
                end
            end
        end
    end
    return rows
end
local function invalidate_video_restore()
    local property='user-data/mpvnet/video-selection-revision'
    local revision=mp.get_property_native(property,0)
    if type(revision)~='number' or revision~=revision or revision<0 or revision>=math.huge then revision=0 end
    mp.set_property_native(property,revision+1)
end

local function online_catalog()
    local path = mp.get_property_native('path')
    if type(path) ~= 'string' or not (path:match('^https?://') or path:match('^ytdl://')) then return end
    if not online_state then
        if not mp.get_property_native('user-data/mpv/ytdl/path') then return end
        online_module = dofile(mp.command_native({'expand-path', '~~/script-modules/online-tracks.lua'}))
        online_state = online_module.new(mp, require('mp.utils'))
    end
    return online_state.catalog()
end

local function tracks_for(session, kind)
    if kind=='all' then return all_tracks(session) end
    if kind == 'chapter' then return chapter_tracks(session.chapter_snapshot) end
    if kind == 'device' then return output_devices(session) end
    if kind == 'edition' then return edition_tracks(session.edition_snapshot) end
    local tracks = {}
    local source = mp.get_property_native('track-list', {})
    for _, track in ipairs(type(source) == 'table' and source or {}) do
        if track.type == kinds[kind].type and
            (kind ~= 'subtitle' or track.title ~= 'Bilibili Danmaku') then
            -- Preserve native metadata for the renderer; never rewrite the track.
            if kinds[kind].other then
                local row={};for key,value in pairs(track) do row[key]=value end
                if tonumber(track.id)==subtitle_slot_id(kinds[kind].other) then
                    row.blocked_reason='该轨道已用于'..kinds[kind].other_label..'，不能同时用于'..kinds[kind].label..'。'
                    row.slot_label='已用于'..kinds[kind].other_label
                end
                tracks[#tracks+1]=row
            else tracks[#tracks + 1] = track end
        end
    end
    if kind == 'video' or kind == 'audio' then
        local catalog = online_catalog()
        if catalog then return online_module.rows(catalog, kind, tracks) end
    end
    return tracks
end

local function selection_notice(kind,tracks,selected)
    if kind=='all' and mp.get_property_native('sub-visibility')==false then
        for _,track in ipairs(tracks) do
            if track.display_kind=='primary' then return '主字幕当前隐藏，选择轨道不会开启显示。' end
        end
    end
    if kind=='device' and #tracks>0 and selected==0 then return '已选设备不在列表中，可重新选择。' end
    if kind=='secondary' then
        for _,track in ipairs(tracks) do
            if tonumber(track.id)==selected and track.title=='Bilibili Danmaku' then
                return '次字幕槽正用于弹幕，改选可能影响弹幕。'
            end
        end
    end
    if kinds[kind].other and #tracks>0 then
        local property=kind=='primary' and 'sub-visibility' or 'secondary-sub-visibility'
        if mp.get_property_native(property)==false then return kinds[kind].label..'当前隐藏，选择轨道不会开启显示。' end
    end
    return ''
end

local function load_history_data()
    if history_data then return true end
    local ok, module = pcall(dofile,
        mp.command_native({'expand-path', '~~/script-modules/history-data.lua'}))
    if not ok or type(module) ~= 'table' then return false end
    for _, method in ipairs({'options', 'parse', 'source', 'same_source', 'matches', 'run'}) do
        if type(module[method]) ~= 'function' then return false end
    end
    history_data = module
    return true
end

local function load_selector(kind)
    if selector then return true end
    local ok, module = pcall(dofile,
        mp.command_native({'expand-path', '~~/script-modules/track-selector.lua'}))
    if ok and type(module) == 'table' and type(module.open) == 'function' and
        type(module.update) == 'function' and type(module.close) == 'function' and
        type(module.is_open) == 'function' then
        selector = module
        return true
    end
    mp.osd_message('无法打开' .. kinds[kind].label .. '选择器，请检查配置包文件。', 3)
    return false
end

-- Even a closed panel has a unique identity. A media event or an intervening
-- open/close must invalidate a pending action while the renderer releases input.
local function retire_session()
    local previous, idle = active_session, {}
    active_session = idle
    if previous.on_retire then previous.on_retire() end
    return idle
end

local function still_idle(idle)
    return active_session == idle and not selector.is_open()
end

-- Only return a continuation token if the same close actually freed input.
local function close_selector()
    local idle = retire_session()
    if not selector or active_session ~= idle then return end
    selector.close()
    if still_idle(idle) then return idle end
end

local function begin_session(kind)
    if not load_selector(kind) then return end
    local session = close_selector()
    if not session then return end
    session.kind = kind
    return session
end

local function live(session)
    return active_session == session and selector.is_open()
end

local function update_selector(session, ...)
    if live(session) then selector.update(...) end
end

local function open_selector(session, options)
    -- Snapshot reads, open and close can each reenter the controller.
    if active_session ~= session then return false end
    local definition = kinds[session.kind]
    local submit, retry = options.submit, options.retry
    options.kind = session.kind
    options.close = function()
        if active_session == session then retire_session() end
    end
    options.submit = function(id)
        if not live(session) then return false, definition.closed or '选择已失效，请重新打开选择器。' end
        return submit(id)
    end
    if retry then
        options.retry = function()
            if live(session) then retry() end
        end
    end
    local opened, err = selector.open(options)
    if opened then return live(session) end
    if active_session == session and close_selector() then
        mp.osd_message(definition.open_error or err or '无法打开' .. definition.label .. '选择器，请重试。', 3)
    end
    return false
end

local function select_playlist()
    local session = begin_session('playlist')
    if not session then return end
    local platform = mp.get_property_native('platform')
    local snapshot
    local function read()
        if not playlist_data then
            local ok, module = pcall(function()
                return dofile(mp.command_native({'expand-path', '~~/script-modules/playlist-selector-data.lua'}))
            end)
            if ok and type(module) == 'table' and type(module.new) == 'function' and
                type(module.resolve) == 'function' then playlist_data = module end
        end
        if not playlist_data then
            return {rows={}, targets={}, current_id=0, status='missing-module'}
        end
        snapshot = snapshot or playlist_data.new()
        local mode = mp.get_property_native('osd-playlist-entry')
        return snapshot(mp.get_property_native('playlist'), mode, platform)
    end
    local function presentation(view, first)
        local state, notice = {}, ''
        if view.status == 'empty' then
            state.empty_title, state.empty_hint = '播放列表为空', '打开媒体后，即可在这里选择播放条目。'
        elseif view.status == 'partial' then
            notice = '部分播放列表条目无法识别，已跳过。'
        elseif view.status ~= 'ready' then
            state.empty_title = '未能读取播放列表'
            state.empty_hint = view.status == 'missing-module' and '请检查配置包文件，然后重试。'
                or '请重试，或关闭后重新打开。'
            state.can_retry = true
        end
        if first and view.current_id ~= 0 then state.reveal_id = view.current_id end
        return notice, state
    end
    local view = read()
    local function update(next_view)
        local changed = view.status ~= next_view.status or view.current_id ~= next_view.current_id or
            #view.rows ~= #next_view.rows
        if not changed then
            for index, row in ipairs(view.rows) do
                local other = next_view.rows[index]
                if row.id ~= other.id or row.title ~= other.title or row.time_text ~= other.time_text then
                    changed = true
                    break
                end
            end
        end
        view = next_view
        if changed then
            local notice, state = presentation(view)
            update_selector(session, view.rows, view.current_id, notice, state)
        end
    end
    local function refresh()
        if not live(session) then return end
        local latest = read()
        if live(session) then update(latest) end
    end
    local notice, state = presentation(view, true)
    local opened = open_selector(session, {tracks=view.rows, current_id=view.current_id, notice=notice, state=state,
        submit=function(id)
            local target = type(id) == 'number' and view.targets[id]
            local latest = read()
            if not live(session) then return false end
            if not target or latest.targets[id] ~= target then
                update(latest)
                return false, '该播放条目已不可用，请重新选择。'
            end
            -- Release input before playback can trigger start-file/end-file.
            local idle = close_selector()
            if not idle then return false end
            -- Re-resolve after releasing input; another queue control may have
            -- changed the order during close. mpv accepts an index, not an ID.
            local position = playlist_data.resolve(mp.get_property_native('playlist'), target)
            if not still_idle(idle) then return false end
            if position == nil then
                mp.osd_message('该播放条目已不可用，请重新打开播放列表选择。', 3)
                return false
            end
            local ok, applied = pcall(mp.commandv, 'playlist-play-index', position)
            if not ok or applied ~= true then
                if still_idle(idle) then mp.osd_message('未能播放该条目，请重试。', 3) end
                return false
            end
            return true
        end,
        retry=refresh,
    })
    if opened then
        session.on_retire = function() mp.unobserve_property(refresh) end
        mp.observe_property('playlist', 'native', refresh)
        if live(session) then mp.observe_property('osd-playlist-entry', 'native', refresh) end
    end
end

local function read_menu()
    if not menu_data then
        local ok, module = pcall(function()
            return dofile(mp.command_native({'expand-path', '~~/script-modules/selector-menu.lua'}))
        end)
        if ok and type(module) == 'table' and type(module.snapshot) == 'function' then menu_data = module end
    end
    if menu_data then
        local ok, rows, targets = pcall(menu_data.snapshot, mp.get_property_native, online_catalog())
        if ok and type(rows) == 'table' and type(targets) == 'table' then return rows, targets, {} end
    end
    return {}, {}, {empty_title='未能读取屏幕内主菜单', empty_hint='请检查配置包文件，然后重试。', can_retry=true}
end

local function select_menu()
    local session = begin_session('menu')
    if not session then return end
    local rows, targets, state = read_menu()

    local function update(next_rows, next_targets, next_state)
        local changed = #rows ~= #next_rows or state.can_retry ~= next_state.can_retry
        if not changed then
            for index, row in ipairs(rows) do
                if row.id ~= next_rows[index].id or row.title ~= next_rows[index].title then
                    changed = true
                    break
                end
            end
        end
        rows, targets, state = next_rows, next_targets, next_state
        -- An initial observer notification or irrelevant property change must
        -- not reset list focus or disturb an in-progress click.
        if changed then update_selector(session, rows, 0, '', state) end
    end
    local refreshing = false
    session.refresh = function()
        if refreshing or not live(session) then return end
        refreshing = true
        local next_rows, next_targets, next_state = read_menu()
        if live(session) then update(next_rows, next_targets, next_state) end
        refreshing = false
    end
    open_selector(session, {tracks=rows, current_id=0, notice='', state=state,
        submit=function(id)
            local target = type(id) == 'number' and targets[id]
            local next_rows, next_targets, next_state = read_menu()
            if not live(session) then return false end
            if not target or next_targets[id] ~= target then
                update(next_rows, next_targets, next_state)
                return false, '该菜单项当前不可用，请重新选择。'
            end
            -- Release the shared input before the binding can open its target.
            local idle = close_selector()
            if not idle then return false end
            local ok, applied = pcall(mp.commandv, 'script-binding', target)
            if not ok or applied ~= true then
                if still_idle(idle) then mp.osd_message('未能执行该菜单项，请重试。', 3) end
                return false
            end
            return true
        end,
        retry=session.refresh,
    })
end

local function effective_bindings()
    if not bindings_data then
        local ok, module = pcall(dofile,
            mp.command_native({'expand-path', '~~/script-modules/bindings-data.lua'}))
        if not ok or type(module) ~= 'table' or type(module.effective) ~= 'function' or
            type(module.rows) ~= 'function' then return nil end
        bindings_data = module
    end
    local ok, source = pcall(mp.get_property_native, 'input-bindings')
    if ok then return bindings_data.effective(source) end
end

local function binding_catalog()
    if not binding_labels then
        -- Use the built-in action labels only. The live binding snapshot is the
        -- sole source for commands; no input or preference file is read here.
        local ok, labels = pcall(function()
            local model = dofile(mp.command_native({'expand-path', '~~/script-modules/user-shortcuts.lua'}))
            return model.catalog('').by_command
        end)
        binding_labels = ok and type(labels) == 'table' and labels or {}
    end
    return binding_labels
end

local function select_bindings()
    local session = begin_session('bindings')
    if not session then return end
    -- Read outside the panel's exclusive input section. Reuse this snapshot
    -- until closing; our own temporary inputs must never trigger a refresh.
    local effective = effective_bindings()
    local rows, targets, state = {}, {}, {}
    if effective then
        rows, targets = bindings_data.rows(effective, binding_catalog())
        if #rows == 0 then
            state = {empty_title='没有可执行的快捷键', empty_hint='生效的快捷键会出现在这里。'}
        end
    else
        state = {empty_title='未能读取快捷键', empty_hint='请检查配置包文件，然后重试。', can_retry=true}
    end
    open_selector(session, {tracks=rows, current_id=0, state=state,
        submit=function(id)
            local target = targets[tonumber(id)]
            if not target then return false, '该快捷键已失效，请重新选择。' end

            -- Retire before restoring input and rechecking the command. The
            -- command itself can open a selector, change media, or quit.
            local idle = close_selector()
            if not idle then return false end
            local latest = effective_bindings()
            if not still_idle(idle) then return false end
            if not latest then
                mp.osd_message('未能核对快捷键，请重新打开选择器。', 3)
                return false
            end
            if not latest[target.key] or latest[target.key].cmd ~= target.cmd then
                mp.osd_message('该快捷键已变化，请重新打开选择器。', 3)
                return false
            end
            -- Keep quoting, flags and multi-command sequences exactly as mpv
            -- supplied them. Do not include native errors in our OSD or logs.
            local ok, applied = pcall(mp.command, target.cmd)
            if not ok or applied ~= true then
                if still_idle(idle) then mp.osd_message('未能执行该快捷键，请重试。', 3) end
                return false
            end
            return true
        end,
        retry=select_bindings,
    })
end

local function read_properties()
    if not properties_data then
        local ok, module = pcall(function()
            return dofile(mp.command_native({'expand-path', '~~/script-modules/properties-data.lua'}))
        end)
        if not ok or type(module) ~= 'table' or type(module.snapshot) ~= 'function' then return nil end
        properties_data = module
    end
    return properties_data.snapshot()
end

local function select_properties()
    local session = begin_session('properties')
    if not session then return end
    -- Capture before installing the selector's temporary input section. Never
    -- observe values or replace the snapshot while the user is inspecting it.
    local ok, rows, targets, code = pcall(read_properties)
    local state = {}
    if not ok or not rows then
        rows, targets = {}, {}
        local hint = code == 'limit' and '属性数据超过读取上限，请减少加载的内容后重试。' or
            code == 'cycle' and '属性数据包含循环引用，无法完整读取。' or
            code == 'restore' and '未能确认日志级别已恢复，请检查播放器设置后重试。' or
            '请检查播放器状态和配置包文件，然后重试。'
        state = {empty_title='未能读取播放器属性', empty_hint=hint, can_retry=true}
    elseif #rows == 0 then
        state = {empty_title='暂无播放器属性', empty_hint='播放器提供的属性会出现在这里。', can_retry=true}
    end
    open_selector(session, {tracks=rows, current_id=0, notice='', state=state,
        submit=function(id)
            local target = targets[tonumber(id)]
            if not target then return false, '该属性已失效，请重新选择。' end

            local idle = close_selector()
            if not idle then return false end
            local shown, success = pcall(function()
                local vo = mp.get_property_native('vo-configured')
                if not still_idle(idle) then return false end
                local text = target.title .. ': ' .. target.value
                if not vo then
                    mp.msg.info(text)
                    return true
                end
                local escaped = mp.command_native({'escape-ass', text})
                if type(escaped) ~= 'string' or not still_idle(idle) then return false end
                -- Expand only the trusted ASS switch, then treat the escaped
                -- snapshot literally; ${...} inside a value must stay text.
                local prefix = '${osd-ass-cc/0}' .. (#text > 100 and '{\\fs9}' or '')
                return mp.commandv('expand-properties', 'show-text', prefix .. '$>' .. escaped, 20000)
            end)
            if shown and success == true then return true end
            if still_idle(idle) then mp.osd_message('未能显示该属性，请重试。', 3) end
            return false
        end,
        retry=select_properties,
    })
end

local history_loading = {empty_title='正在读取播放历史…', empty_hint=''}
local history_changed = '播放历史已变化，请重新选择。'

local function select_history()
    local session = begin_session('history')
    if not session then return end
    local history_snapshot, phase, opts
    local next_id = 0
    -- Drop the byte snapshot without aborting a Clear already in progress.
    session.on_retire = function() history_snapshot = nil end
    local function no_rows(title, hint, can_retry, notice)
        history_snapshot = nil
        update_selector(session, {}, 0, notice or '', {empty_title=title, empty_hint=hint, can_retry=can_retry})
    end
    local function read(notice, first)
        if not live(session) or phase == 'reading' or phase == 'clearing' then return end
        phase = 'reading'
        if not first then update_selector(session, {}, 0, '', history_loading) end
        local source
        if load_history_data() then
            if not opts then
                local ok, values = pcall(history_data.options)
                if ok and type(values) == 'table' then opts = values end
            end
            if opts then source = history_data.source() end
        end
        if not source then
            phase = 'ready'
            no_rows('未能读取播放历史', '请检查历史文件设置后重试。', true, notice)
            return
        end
        if not live(session) then return end
        history_data.run('Read', source, nil, function(reply)
            if not live(session) then return end
            phase = 'ready'
            if not history_data.same_source(source, history_data.source()) then
                no_rows('播放历史文件位置已变化', '请重试读取。', true, notice)
            elseif reply.ok ~= true then
                local hint = reply.code == 'too_large' and '历史文件超过 2 MiB，未能载入。' or
                    reply.code == 'encoding' and '历史文件不是可读取的 UTF-8 文本。' or
                    '请检查历史文件是否可访问，然后重试。'
                no_rows('未能读取播放历史', hint, true, notice)
            elseif reply.missing == true and mp.get_property_native('save-watch-history') == false then
                no_rows('尚未启用播放历史', '启用播放历史记录后，新播放的媒体会出现在这里。', true, notice)
            elseif reply.missing == true or reply.content == '' then
                no_rows('没有播放历史', '播放过的媒体会出现在这里。', false, notice)
            else
                local previous = history_snapshot
                if not previous or not history_data.same_source(source, previous.source) or
                    previous.content ~= reply.content then
                    local rows, warning = history_data.parse(reply.content, opts)
                    local targets = {}
                    for _, row in ipairs(rows) do
                        next_id = next_id + 1
                        row.id = next_id
                        targets[next_id] = row.history_path
                    end
                    history_snapshot = {source=source, content=reply.content, hash=reply.hash,
                        rows=rows, targets=targets, warning=warning}
                end
                local snapshot = history_snapshot
                local warning = snapshot.warning
                if notice then warning = notice .. (warning == '' and '' or ' ' .. warning) end
                if #snapshot.rows == 0 then
                    no_rows('没有有效的播放历史', '历史文件没有可播放的记录。', true, warning)
                else
                    update_selector(session, snapshot.rows, 0, warning, {can_clear=true})
                end
            end
        end)
    end
    local opened = open_selector(session, {tracks={}, current_id=0, notice='', state=history_loading,
        submit=function(id)
            local snapshot = phase == 'ready' and history_snapshot
            local path = snapshot and snapshot.targets[tonumber(id)]
            if not path then return false, '这条记录已失效，请重新选择。' end
            local source = history_data.source()
            local matches = history_data.same_source(snapshot.source, source) and history_data.matches(source, snapshot.content)
            if not live(session) then return false end
            if not matches then
                local notice = matches == nil and '未能核对播放历史，请重试。' or history_changed
                read(notice)
                return false, notice
            end
            -- Match the built-in history's plain loadfile (replace) behavior.
            -- A media-open error after acceptance is still reported by mpv.
            local _, err = mp.command_native({'loadfile', path})
            if err then return false, '未能打开该记录，请重试。' end
            return true
        end,
        clear=function(done)
            if not live(session) then done(false, '操作已失效，请重新打开播放历史。'); return end
            local snapshot = phase == 'ready' and history_snapshot
            if not snapshot then done(false, '播放历史正在更新或没有可清空的记录。'); return end
            local source = history_data.source()
            if not live(session) then return end
            if not history_data.same_source(snapshot.source, source) then
                local notice = '历史文件位置已变化，本次未清空。请核对后重试。'
                read(notice)
                done(false, notice)
                return
            end
            phase = 'clearing'
            history_data.run('Clear', source, snapshot.hash, function(reply)
                if not live(session) then return end
                phase = 'ready'
                if reply.ok == true then
                    history_snapshot = nil
                    read('播放历史已清空。')
                    done(true)
                elseif reply.code == 'conflict' or reply.code == 'too_large' then
                    local notice = '播放历史已变化，本次未清空。请核对后重试。'
                    read(notice)
                    done(false, notice)
                elseif reply.code == 'io' then
                    done(false, '未能清空播放历史，记录已保留。请检查文件是否被占用。')
                else
                    local notice = '未能确认清空结果，请查看重新读取的记录。'
                    read(notice)
                    done(false, notice)
                end
            end)
        end,
        retry=function() read() end,
    })
    if opened then read(nil, true) end
end

local function load_watch_later_data()
    if watch_later_data then return true end
    local ok, module = pcall(dofile,
        mp.command_native({'expand-path', '~~/script-modules/watch-later-data.lua'}))
    if not ok or type(module) ~= 'table' then return false end
    for _, method in ipairs({'parse', 'source', 'matches', 'run'}) do
        if type(module[method]) ~= 'function' then return false end
    end
    watch_later_data = module
    return true
end

local watch_later_loading = {empty_title='正在读取保存记录…', empty_hint=''}
local watch_later_changed = '保存记录已变化，请重新选择。'
local resume_disabled = '已关闭进度恢复，将按播放器当前设置打开。'

local function select_watch_later()
    local session = begin_session('watchlater')
    if not session then return end
    local directory, reading, next_id = nil, false, 0
    local rows, targets, state, warning = {}, {}, watch_later_loading, ''
    local function notice()
        if mp.get_property_native('resume-playback') ~= false then return warning end
        return warning == '' and resume_disabled or warning .. ' ' .. resume_disabled
    end
    local function render()
        update_selector(session, rows, 0, notice(), state)
    end
    local function no_rows(title, hint, can_retry)
        state = {empty_title=title, empty_hint=hint, can_retry=can_retry}
    end
    local function read(reason, first)
        if not live(session) or reading then return end
        directory = load_watch_later_data() and watch_later_data.source() or nil
        rows, targets, state, warning = {}, {}, watch_later_loading, ''
        if not first then render() end
        warning = reason or ''
        if not directory then
            no_rows('未能读取保存记录', '请检查保存目录和配置包文件，然后重试。', true)
            render()
            return
        end
        if not live(session) then return end
        reading = true
        watch_later_data.run(directory, function(reply)
            if not live(session) then return end
            reading = false
            if directory ~= watch_later_data.source() then
                read(watch_later_changed)
                return
            elseif reply.ok ~= true then
                local hint = reply.code == 'too_many' and '保存目录中的文件超过 2048 个，未能载入。' or
                    '请检查保存目录是否可访问，然后重试。'
                no_rows('未能读取保存记录', hint, true)
            elseif reply.missing == true then
                no_rows('没有可继续播放的记录', '保存进度后，播放器会创建保存目录。', false)
            else
                local records, status = watch_later_data.parse(reply)
                if status.notice ~= '' then
                    warning = warning == '' and status.notice or warning .. ' ' .. status.notice
                end
                for _, record in ipairs(records) do
                    next_id = next_id + 1
                    record.row.id = next_id
                    rows[#rows+1] = record.row
                    targets[next_id] = record
                end
                if #rows > 0 then
                    state = {}
                elseif status.unreadable then
                    no_rows('未能读取保存记录', '请检查保存记录是否可访问，然后重试。', true)
                elseif status.no_path then
                    no_rows('记录未包含媒体路径',
                        '启用 write-filename-in-watch-later-config 后重新保存进度。', false)
                else
                    no_rows('没有可继续播放的记录', '可通过“保存进度并退出”留存播放位置。', false)
                end
            end
            render()
        end)
    end
    local opened = open_selector(session, {tracks=rows, current_id=0, notice=notice(), state=state,
        submit=function(id)
            local record = targets[tonumber(id)]
            if not record then return false, '这条记录已失效，请重新选择。' end
            local source = watch_later_data.source()
            if source ~= directory or not watch_later_data.matches(source, record) then
                read(watch_later_changed)
                return false, watch_later_changed
            end
            if not live(session) then return false end
            -- Leave the core in charge of resuming and consuming the record.
            local _, err = mp.command_native({'loadfile', record.row.history_path})
            if err then return false, '未能打开该记录，请重试。' end
            return true
        end,
        retry=function() read() end,
    })
    if not opened then return end
    session.refresh = function(property)
        if not live(session) then return end
        if property == 'resume-playback' then
            render()
        elseif not reading and watch_later_data and directory ~= watch_later_data.source() then
            read(watch_later_changed)
        end
    end
    read(nil, true)
end

local function load_subtitle_lines()
    if subtitle_lines then return true end
    local ok, module = pcall(dofile,
        mp.command_native({'expand-path', '~~/script-modules/subtitle-lines.lua'}))
    if not ok or type(module) ~= 'table' then return false end
    for _, method in ipairs({'source', 'same_source', 'run'}) do
        if type(module[method]) ~= 'function' then return false end
    end
    subtitle_lines = module
    return true
end

local lines_loading = {empty_title='正在读取字幕行…', empty_hint=''}
local lines_changed = '主字幕来源已变化，请重新选择。'
local lines_empty = {
    no_subtitle={empty_title='当前没有主字幕', empty_hint='选择主字幕轨后即可查找字幕行。'},
    bitmap={empty_title='当前主字幕为图形字幕', empty_hint='图形字幕不含可提取的文字。'},
    source={empty_title='无法读取当前主字幕', empty_hint='请检查媒体与字幕来源，然后重试。', can_retry=true},
    failed={empty_title='未能提取字幕行', empty_hint='请确认媒体与字幕来源可读取，然后重试。', can_retry=true},
    unsupported_proxy={empty_title='未能提取字幕行', empty_hint='仅支持无需身份验证的 HTTP 代理。', can_retry=true},
    ffmpeg={empty_title='无法启动 FFmpeg', empty_hint='请检查 FFmpeg 路径，或将 FFmpeg 加入 PATH，然后重试。', can_retry=true},
    timeout={empty_title='读取字幕行超时', empty_hint='请检查媒体与字幕来源，然后重试。', can_retry=true},
    too_large={empty_title='字幕内容超过读取限制', empty_hint='最多读取 8 MiB、显示 10000 行字幕。'},
    empty={empty_title='没有可选择的字幕行', empty_hint='当前主字幕没有可提取的文字行。'},
    module={empty_title='无法读取字幕行', empty_hint='请检查配置包文件，然后重试。', can_retry=true},
}

local function subtitle_delay()
    local delay = mp.get_property_native('sub-delay')
    return type(delay) == 'number' and delay > -math.huge and delay < math.huge and delay or 0
end

local function select_subtitle_line()
    local session = begin_session('lines')
    if not session then return end
    local rows, targets, current, next_id = {}, {}, 0, 0
    local snapshot, pending, notice = nil, nil, ''
    local function cancel_read()
        local job = pending
        pending = nil
        if job and job.cancel then job.cancel() end
    end
    local function marker()
        local position = mp.get_property_native('time-pos')
        if not valid_time(position) then return 0 end
        local time, left, right = position - subtitle_delay(), 1, #rows
        -- The last row at or before playback time is a reference, even in a gap.
        while left <= right do
            local middle = math.floor((left + right) / 2)
            if targets[rows[middle].id] <= time then left = middle + 1 else right = middle - 1 end
        end
        return right > 0 and rows[right].id or 0
    end
    local function update_marker()
        if not live(session) or #rows == 0 then return end
        local selected = marker()
        if current == selected then return end
        current = selected
        update_selector(session, rows, current, notice)
    end
    local function read(source, reason, first)
        if not live(session) then return end
        cancel_read()
        rows, targets, current, notice = {}, {}, 0, reason or ''
        snapshot = source or (load_subtitle_lines() and subtitle_lines.source() or nil)
        if not snapshot or snapshot.problem then
            update_selector(session, rows, current, notice, lines_empty[snapshot and snapshot.problem or 'module'])
            return
        end
        if not first then update_selector(session, rows, current, notice, lines_loading) end
        if not live(session) then return end
        local job = {}
        pending = job
        job.cancel = subtitle_lines.run(snapshot, function(lines, problem)
            if not live(session) or pending ~= job then return end
            pending = nil
            local latest = subtitle_lines.source()
            if not subtitle_lines.same_source(snapshot, latest) then
                read(latest, lines_changed)
            elseif not lines or #lines == 0 then
                update_selector(session, rows, current, notice, lines_empty[problem or 'empty'])
            else
                local duration = mp.get_property_native('duration')
                local hours = (valid_time(duration) and duration >= 3600) or lines[#lines].time >= 3600
                for _, line in ipairs(lines) do
                    next_id = next_id + 1
                    local seconds = line.time
                    rows[#rows+1] = {id=next_id, title=line.title, time_text=hours and
                        string.format('%02.0f:%02d:%02d', math.floor(seconds/3600), math.floor(seconds/60)%60, seconds%60)
                        or string.format('%02d:%02d', math.floor(seconds/60), seconds%60)}
                    targets[next_id] = seconds
                end
                current = marker()
                update_selector(session, rows, current, notice, {reveal_id=current > 0 and current or nil})
            end
        end)
        -- Cancellation can arrive while the extractor is still returning its handle.
        if pending ~= job and job.cancel then job.cancel() end
    end
    local opened = open_selector(session, {tracks=rows, current_id=0, notice=notice, state=lines_loading,
        submit=function(id)
            local time = targets[tonumber(id)]
            if time == nil then return false, '该字幕行已失效，请重新选择。' end
            local latest = subtitle_lines.source()
            if not subtitle_lines.same_source(snapshot, latest) then
                read(latest, lines_changed)
                return false, lines_changed
            end
            local position = time + subtitle_delay()
            if mp.get_property_native('current-tracks/video/image') ~= false then position = position + 0.1 end
            if not live(session) then return false end
            -- A negative absolute mpv seek would count backwards from EOF.
            local _, seek_error = mp.command_native({'seek', math.max(0, position), 'absolute'})
            if seek_error then return false, '未能跳转到该字幕行，请重试。' end
            return true
        end,
        retry=function() if not pending then read() end end,
    })
    if not opened then return end
    session.on_retire = function()
        cancel_read()
        mp.unobserve_property(update_marker)
    end
    session.refresh = function()
        if not live(session) or not subtitle_lines then return end
        local latest = subtitle_lines.source()
        if not subtitle_lines.same_source(snapshot, latest) then read(latest, lines_changed) end
    end
    mp.observe_property('time-pos', 'native', update_marker)
    if live(session) then mp.observe_property('sub-delay', 'native', update_marker) end
    read(nil, nil, true)
end

local function select_tracks(kind)
    local session = begin_session(kind)
    if not session then return end
    local definition = kinds[kind]
    -- The reverse maps are append-only so removed UI IDs are never reassigned.
    if kind == 'all' then session.track_ids, session.track_targets = {}, {} end
    if kind == 'device' then session.device_ids, session.device_names = {}, {} end
    -- A refresh must not remap pending chapter or edition clicks. Only a
    -- rejected submit below may replace the session's original index snapshot.
    if kind == 'chapter' then session.chapter_snapshot = chapter_list() end
    if kind == 'edition' then session.edition_snapshot = edition_list() end
    local function read()
        local tracks = tracks_for(session, kind)
        local selected = current_id(session, kind)
        return tracks, selected, selection_notice(kind, tracks, selected)
    end
    local function refresh()
        if not live(session) then return end
        local tracks, selected, notice = read()
        update_selector(session, tracks, selected, notice)
    end
    local function apply(property, value)
        if live(session) then return mp.set_property(property, value) end
    end
    session.refresh = refresh
    local tracks, selected, notice = read()
    open_selector(session, {tracks=tracks, current_id=selected, notice=notice,
        submit=function(id)
            if kind=='all' then
                local target=session.track_targets[tonumber(id)]
                if not target then return false,'该轨道已失效，请重新选择。' end
                local target_kind=target.kind
                local target_definition=kinds[target_kind]
                local present=false
                for _,track in ipairs(tracks_for(session, target_kind)) do
                    if track.id==target.id then present=true;break end
                end
                if not present then refresh();return false,'该轨道已移除，请重新选择。' end
                if target_kind=='primary' and target.id==subtitle_slot_id('secondary-sid') then
                    refresh();return false,'该轨道已用于次字幕，不能同时用于主字幕。'
                end
                local value=tonumber(current_id(session, target_kind))==target.id and 'no' or tostring(target.id)
                local ok=apply(target_definition.property,value)
                if not ok or (tonumber(current_id(session, target_kind)) or 0)~=(value=='no' and 0 or target.id) then
                    refresh();return false,'未能应用'..target_definition.label..'，请重试。'
                end
                if online_state then online_state.forget(target_kind) end
                if target_kind=='video' then invalidate_video_restore() end
                return true
            end
            if kind=='subtitle' and tonumber(id) and tonumber(id)>0 and tonumber(id)==subtitle_slot_id('secondary-sid') then
                return false,'该轨道已用于次字幕，不能同时用于主字幕。'
            end
            if definition.other then
                local id=tonumber(id)
                if id and id>0 and id==subtitle_slot_id(definition.other) then
                    refresh()
                    return false,'该轨道已用于'..definition.other_label..'，不能同时用于'..definition.label..'。'
                end
                local target
                if id==0 then target='no'
                else
                    for _,track in ipairs(tracks_for(session, kind)) do
                        if tonumber(track.id)==id then
                            target=id==subtitle_slot_id(definition.property) and 'no' or tostring(track.id)
                            break
                        end
                    end
                end
                if not target then refresh();return false,'该字幕轨已移除，请重新选择。' end
                local ok=apply(definition.property,target)
                if not ok or subtitle_slot_id(definition.property)~=(target=='no' and 0 or tonumber(target)) then
                    refresh();return false,'未能应用'..definition.label..'，请重试。'
                end
                return true
            end
            if kind=='edition' then
                local latest=edition_list()
                if not same_editions(session.edition_snapshot,latest) then
                    session.edition_snapshot=latest;refresh()
                    return false,'版本列表已变化，请重新选择。'
                end
                local index=tonumber(id)
                if #latest<2 or not index or index~=math.floor(index) or index<1 or not latest[index] then
                    return false,'没有可切换的媒体版本。'
                end
                local ok=apply('edition',tostring(index-1))
                if not ok then return false,'未能切换媒体版本，请重试。' end
                return true
            end
            if kind == 'device' then
                local target = session.device_names[tonumber(id)]
                local present = false
                for _, device in ipairs(output_devices(session)) do
                    if device.device_name == target then present = true; break end
                end
                if not present then
                    refresh()
                    return false, '该音频设备已移除，请重新选择。'
                end
                local ok = apply('audio-device', target)
                local actual = mp.get_property_native('audio-device')
                if not ok or actual ~= target then
                    refresh()
                    return false, '未能应用音频设备，请重试。'
                end
                return true
            end
            if kind == 'chapter' then
                local latest = chapter_list()
                if not same_chapters(session.chapter_snapshot, latest) then
                    -- Never accept a replacement index merely because an observer
                    -- refreshed while an old row's mouse/key event was pending.
                    session.chapter_snapshot = latest
                    refresh()
                    return false, '章节列表已变化，请重新选择。'
                end
                local index = tonumber(id)
                local chapter = index and session.chapter_snapshot[index]
                if not index or index < 1 or index ~= math.floor(index) or
                    not chapter or not valid_time(chapter.time) then
                    refresh()
                    return false, '该章节已移除，请重新选择。'
                end
                local ok = apply('chapter', tostring(index - 1))
                if not ok then return false, '未能切换章节，请重试。' end
                return true
            end
            local target
            if tonumber(id) == 0 then target = 'no'
            else
                for _, track in ipairs(tracks_for(session, kind)) do
                    if tostring(track.id) == tostring(id) then
                        if track.online and online_state and tonumber(id) > 2^32 then
                            if not live(session) then return false end
                            local ok, reason = online_state.switch(kind, tonumber(id))
                            if ok and kind == 'video' then invalidate_video_restore() end
                            return ok, reason
                        end
                        target = tostring(track.id) ==
                            tostring(current_id(session, kind)) and 'no' or tostring(track.id)
                        break
                    end
                end
            end
            if not target then
                refresh()
                return false, '该' .. definition.label .. '已移除，请重新选择。'
            end
            local ok = apply(definition.property, target)
            if not ok then return false, '未能切换' .. definition.label .. '，请重试。' end
            if online_state then online_state.forget(kind) end
            if kind == 'video' then
                -- Explicit selection retires audio-only's earlier restore record.
                -- A shared revision avoids a delayed message clearing a newer save.
                invalidate_video_restore()
            end
            return true
        end,
    })
end

mp.add_key_binding(nil, 'select-tracks', function() select_tracks('all') end)
mp.add_key_binding(nil, 'select-subtitle', function() select_tracks('subtitle') end)
mp.add_key_binding(nil, 'select-primary', function() select_tracks('primary') end)
mp.add_key_binding(nil, 'select-secondary', function() select_tracks('secondary') end)
mp.add_key_binding(nil, 'select-audio', function() select_tracks('audio') end)
mp.add_key_binding(nil, 'select-video', function() select_tracks('video') end)
mp.add_key_binding(nil, 'select-chapter', function() select_tracks('chapter') end)
mp.add_key_binding(nil, 'select-subtitle-line', select_subtitle_line)
mp.add_key_binding(nil, 'select-device', function() select_tracks('device') end)
mp.add_key_binding(nil, 'select-edition', function() select_tracks('edition') end)
mp.add_key_binding(nil, 'select-history', select_history)
mp.add_key_binding(nil, 'select-playlist', select_playlist)
mp.add_key_binding(nil, 'select-watch-later', select_watch_later)
mp.add_key_binding(nil, 'select-binding', select_bindings)
mp.add_key_binding(nil, 'show-properties', select_properties)
mp.add_key_binding(nil, 'menu', select_menu)

-- Permanent property observers route only to the current panel. Playlist and
-- subtitle timing observers are installed and removed by their own sessions.
local function observe_refresh(properties, panels)
    local interested = {}
    for _, kind in ipairs(panels) do interested[kind] = true end
    for _, property in ipairs(properties) do
        mp.observe_property(property, 'native', function(name)
            if interested[active_session.kind] and active_session.refresh then active_session.refresh(name or property) end
        end)
    end
end

observe_refresh({'current-watch-later-dir', 'working-directory', 'resume-playback'}, {'watchlater'})
observe_refresh({'track-list'}, {'all', 'audio', 'subtitle', 'video', 'primary', 'secondary', 'lines', 'menu'})
observe_refresh({'aid', 'current-tracks/audio/id'}, {'all', 'audio'})
observe_refresh({'vid', 'current-tracks/video/id'}, {'all', 'video'})
observe_refresh({'sid'}, {'all', 'subtitle', 'primary', 'secondary', 'lines'})
observe_refresh({'current-tracks/sub'}, {'lines', 'menu'})
observe_refresh({'secondary-sid', 'sub-visibility', 'secondary-sub-visibility', 'current-tracks/sub2/id'},
    {'all', 'primary', 'secondary'})
observe_refresh({'current-tracks/sub/id'}, {'all', 'subtitle', 'primary', 'secondary'})
observe_refresh({'chapter', 'duration'}, {'chapter'})
observe_refresh({'chapter-list'}, {'chapter', 'menu'})
observe_refresh({'audio-device', 'audio-device-list'}, {'device'})
observe_refresh({'current-edition'}, {'edition'})
observe_refresh({'edition-list'}, {'edition', 'menu'})
observe_refresh({'playlist-count', 'current-demuxer', 'filename'}, {'menu'})

mp.register_event('start-file', close_selector)
mp.register_event('file-loaded', online_catalog)
mp.register_event('end-file', close_selector)
mp.register_event('shutdown', close_selector)
