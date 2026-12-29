-- Extracted from the GPLv3 bilibiliAssert script, 2026-12-29. See LICENSE.
-- Own only the exact secondary track we added. The primary and a user's
-- replacement secondary track must survive changes to the danmaku layer.
local mp = require 'mp'
local track = {}
local owned
local marker = 'user-data/mpvnet/danmaku/reloadable-track'

local function secondary()
    local value = tostring(mp.get_property('secondary-sid', 'no'))
    if value == 'no' or value == 'false' then return nil end
    if value == 'auto' then return mp.get_property_number('current-tracks/sub2/id') end
    local id = tonumber(value)
    if id then return id > 0 and id or nil end
    return -1
end

local function entries()
    return mp.get_property_native('track-list') or {}
end

local function matches(row, path)
    if row.type ~= 'sub' or row.title ~= 'Bilibili Danmaku' then return false end
    local file = row['external-filename']
    return not file or file:gsub('\\', '/') == path:gsub('\\', '/')
end

function track.available()
    local id = secondary()
    return not id or (owned and id == owned.id) or false
end

local function restore_override(state)
    if mp.get_property_native('secondary-sub-ass-override') == false then
        mp.set_property_native('secondary-sub-ass-override', state.override)
    end
end

function track.detach()
    if not owned then return end
    local old = owned
    owned = nil
    if old.reloadable then mp.set_property_native(marker, false) end
    for _, row in ipairs(entries()) do
        if row.id == old.id and matches(row, old.path) then
            if secondary() == old.id then
                mp.set_property('secondary-sid', old.sid)
                if mp.get_property_native('secondary-sub-visibility') == true then
                    mp.set_property_native('secondary-sub-visibility', old.visibility)
                end
                restore_override(old)
            end
            if mp.get_property_number('current-tracks/sub/id') ~= old.id then
                mp.commandv('sub-remove', old.id)
            end
            return
        end
    end
end

function track.attach(path, reloadable)
    if owned and path == owned.path and secondary() == owned.id then return true end
    track.detach()
    if secondary() then return false, '次字幕已占用，无法加载弹幕' end
    local state = {
        path = path, reloadable = reloadable,
        sid = mp.get_property('secondary-sid', 'no'),
        visibility = mp.get_property_native('secondary-sub-visibility'),
        override = mp.get_property_native('secondary-sub-ass-override'),
    }
    local before = {}
    for _, row in ipairs(entries()) do
        if row.type == 'sub' then before[row.id] = true end
    end
    local primary = mp.get_property('sid', 'no')
    mp.commandv('sub-add', path, 'auto', 'Bilibili Danmaku')
    if mp.get_property('sid') ~= primary then mp.set_property('sid', primary) end
    for _, row in ipairs(entries()) do
        if not before[row.id] and matches(row, path) then state.id = row.id; break end
    end
    if not state.id then return false, '弹幕加载失败' end
    local selected = secondary()
    if selected and selected ~= state.id then
        mp.commandv('sub-remove', state.id)
        return false, '次字幕已占用，无法加载弹幕'
    end
    -- Changing the override after selection can discard the first active
    -- ASS event on a paused font preview. Set it before mpv reads the track.
    mp.set_property_native('secondary-sub-ass-override', false)
    mp.set_property_native('secondary-sid', state.id)
    if secondary() ~= state.id then
        if not secondary() then restore_override(state) end
        mp.commandv('sub-remove', state.id)
        return false, '弹幕加载失败'
    end
    owned = state
    if reloadable then mp.set_property_native(marker, state.id) end
    mp.set_property_native('secondary-sub-visibility', true)
    return true
end

return track
