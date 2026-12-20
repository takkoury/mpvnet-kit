-- Load the complete controller with its production modules. A single event
-- may have listeners in several modules; keep them in registration order.
local root, hooks = ...
local bindings, events, observers = {}, {}, {}
local actions = {}
local props, messages, commands = {}, {}, {}
local timers, duration = {}, nil
local mp = {}
local function get(key, fallback)
    if props[key] == nil then return fallback end
    return props[key]
end
local function set(key, value)
    props[key] = value
    return true
end
local function add(registry, name, callback)
    registry[name] = registry[name] or {}
    table.insert(registry[name], callback)
end
local function emit(name, event)
    for _, fn in ipairs(events[name] or {}) do fn(event) end
end
local function notify(name, value)
    for _, fn in ipairs(observers[name] or {}) do fn(name, value) end
end
local function change(name, value)
    set(name, value)
    notify(name, value)
end
mp.add_hook = hooks.add
function mp.add_key_binding(_, name, fn) bindings[name] = fn end
function mp.register_event(name, fn) add(events, name, fn) end
function mp.observe_property(name, _, fn) add(observers, name, fn) end
function mp.register_script_message(name, fn) actions[name] = fn end
function mp.get_opt(key) return props[key] end
function mp.osd_message(text, seconds)
    messages[#messages+1] = text
    duration = seconds
end
function mp.add_timeout(_, fn)
    local active = true
    local timer = {kill=function() active=false end, resume=function() active=true end,
                   is_enabled=function() return active end, fire=function() if active then fn() end end}
    timers[#timers+1] = timer
    return timer
end
function mp.command_native(c)
    assert(c[1]=='expand-path', c[1])
    return (c[2]:gsub('^~~/', function() return root .. '/' end))
end
function mp.commandv(first, ...)
    local args = first == 'no-osd' and {...} or {first, ...}
    commands[#commands+1] = args
    if args[1] == 'set' then set(args[2], args[3]) end
    if args[1] == 'playlist-play-index' then return not props.reject end
    return true
end
mp.get_property, mp.get_property_native, mp.get_property_number, mp.get_property_bool = get, get, get, get
mp.set_property, mp.set_property_native, mp.set_property_bool, mp.set_property_number = set, set, set, set
mp.add_forced_key_binding = mp.add_key_binding
package.loaded.mp = mp
package.loaded['mp.options'] = {read_options=function() end}
package.loaded['mp.utils'] = {
    file_info=function() end,
    join_path=function(a,b) return a .. '/' .. b end,
}
dofile(root .. '/scripts/playback-feedback.lua')

local busy
local function begin()
    assert(not busy, 'previous playback hook has not continued')
    busy = true
end
local function complete() busy = false end
local function hook(name)
    begin()
    hooks.run(name, complete)
end
local function start(id, path)
    begin()
    props.path, props['stream-open-filename'] = path, path
    props['playlist-pos'], props['playlist-playing-pos'], props['playlist-count'] = 0, 0, 1
    props['playlist/0/id'], props['playlist/0/filename'] = id, path
    change('idle-active', false)
    emit('start-file', {playlist_entry_id=id})
    hooks.run('on_before_start_file', function()
        hooks.run('on_load', complete)
    end)
end
local function loaded()
    begin()
    hooks.run('on_preloaded', function()
        emit('file-loaded')
        complete()
    end)
end
local function finish(reason)
    begin()
    local id = props['playlist/0/id']
    hooks.run('on_unload', function()
        emit('end-file', {reason=reason, playlist_entry_id=id})
        hooks.run('on_after_end_file', complete)
    end)
end
return {mp=mp, props=props, bindings=bindings, hook=hook, messages=messages, actions=actions,
        timers=timers, duration=function() return duration end,
        commands=commands, emit=emit, change=change, notify=notify, start=start, loaded=loaded, finish=finish}
