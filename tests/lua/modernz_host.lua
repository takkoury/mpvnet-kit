-- Each script instance gets separate listeners, option values and timers.
-- Integration tests can connect the settings bus to another host.
local function noop() end
local function listen(registry, name, callback)
    local previous = registry[name]
    registry[name] = previous and function(...)
        previous(...)
        callback(...)
    end or callback
end

-- Keep appended text for the final OSD and record drawing operations separately.
-- A suite can still supply its own renderer for more detailed shape checks.
local function new_ass()
    local result = {ops = {}, text = ''}
    function result:append(text)
        self.text = self.text .. text
        table.insert(self.ops, {kind = 'append', text = text})
    end
    function result:new_event() table.insert(self.ops, {kind = 'event'}) end
    function result:merge(other)
        self.text = self.text .. other.text
        for _, op in ipairs(other.ops) do table.insert(self.ops, op) end
    end
    for _, name in ipairs({'pos', 'an', 'draw_start', 'draw_stop', 'rect_cw', 'rect_ccw',
                           'round_rect_cw', 'hexagon_cw', 'move_to', 'line_to'}) do
        result[name] = function(self, ...) table.insert(self.ops, {kind = name, args = {...}}) end
    end
    return result
end

return function(options, shared)
    local host = {
        properties = {speed = 1, ['osd-level'] = 1, ['percent-pos'] = 50}, now = 1,
        commands = {}, command_strings = {}, bindings = {}, areas = {}, sections = {}, enabled = {},
        messages = {}, events = {}, observers = {}, kinds = {}, timers = {}, timeouts = {},
        assdraw = {ass_new = new_ass}, mouse_x = -1, mouse_y = -1,
    }
    local function get(name, fallback)
        if host.properties[name] == nil then return fallback end
        return host.properties[name]
    end
    local function set(name, value)
        host.properties[name] = value
        return true
    end
    local function bind(_, name, callback) host.bindings[name] = callback end
    local function timeout(delay, callback)
        local timer = {timeout = delay, callback = callback, enabled = true}
        function timer:kill() self.enabled = false end
        function timer:resume() self.enabled = true end
        function timer:is_enabled() return self.enabled end
        table.insert(host.timeouts, timer)
        return timer
    end
    local mp = {
        get_time = function() return host.now end,
        get_script_name = function() return 'modernz' end,
        get_property = get, get_property_number = get, get_property_native = get, get_property_bool = get,
        set_property = set, set_property_number = set, set_property_native = set, set_property_bool = set,
        del_property = function(name) set(name, nil) end,
        get_mouse_pos = function() return host.mouse_x, host.mouse_y end,
        set_mouse_area = function(x1, y1, x2, y2, name) host.areas[name] = {x1, y1, x2, y2} end,
        set_key_bindings = function(entries, section)
            host.sections[section] = {}
            for _, entry in ipairs(entries) do host.sections[section][entry[1]] = entry end
        end,
        enable_key_bindings = function(section) host.enabled[section] = true end,
        disable_key_bindings = function(section) host.enabled[section] = false end,
        add_key_binding = bind, add_forced_key_binding = bind,
        remove_key_binding = function(name) host.bindings[name] = nil end,
        register_script_message = function(name, callback) host.messages[name] = callback end,
        register_event = function(name, callback) listen(host.events, name, callback) end,
        observe_property = function(name, kind, callback)
            host.kinds[name] = kind
            listen(host.observers, name, callback)
        end,
        add_periodic_timer = function(_, callback) table.insert(host.timers, callback) end,
        add_timeout = timeout,
        create_osd_overlay = function() return {update = noop, remove = noop} end,
        osd_message = function(...) table.insert(host.commands, {'osd_message', ...}) end,
        command = function(value) table.insert(host.command_strings, value) end,
        commandv = function(...) table.insert(host.commands, {...}) end,
        command_native = function(args)
            if args[1] == 'expand-path' or args[1] == 'expand-text' then return args[2] end
            assert(args[1] == 'escape-ass' and #args == 2, 'unexpected native command')
            return (args[2]:gsub('\\', '\\\\'):gsub('{', '\\{'))
        end,
    }
    for name, value in pairs(shared or {}) do mp[name] = value end

    local libraries = {
        ['mp.assdraw'] = host.assdraw,
        ['mp.msg'] = {trace = noop, debug = noop, info = noop, warn = noop, error = error},
        ['mp.utils'] = {file_info = noop},
        ['mp.options'] = {read_options = function(values, name, callback)
            assert(name == 'modernz')
            configure(values)
            for key, value in pairs(options or {}) do values[key] = value end
            host.options_changed = callback
        end},
    }
    local function require(name) return assert(libraries[name], 'unexpected module ' .. name) end
    local function dofile(path) return assert(modules[path], 'unexpected file ' .. path)() end
    return run(mp, require, dofile)(host)
end
