-- Route real ModernZ actions to registered Playlist and playback bindings.
local properties, areas, bindings = host.properties, host.areas, host.bindings
local commands, command_strings, messages = {}, {}, {}
local mouse_x, mouse_y = 0, 0
state.osd_dimensions = {w = 1280, h = 720, aspect = 1280 / 720}
state.osc_visible, state.mouse_in_window, state.title_bar = true, true, true
osc_param.playresx, osc_param.playresy = 1280, 720
osc_param.areas.input = {{x1 = 0, y1 = 650, x2 = 1280, y2 = 720}}
mp.get_mouse_pos = function() return mouse_x, mouse_y end
mp.osd_message = function(text) messages[#messages + 1] = text end
mp.commandv = function(...)
    local args = {...}; commands[#commands + 1] = args
    if args[2] == "add" and args[3] == "speed" then properties.speed = properties.speed + args[4] end
    if args[2] == "set" and args[3] == "speed" then properties.speed = args[4] end
    return true
end
playback.mp.commandv, playback.mp.osd_message = mp.commandv, mp.osd_message
playback.mp.get_property_number = mp.get_property_number

local playlist_bindings = {}
local function noop() end
local playlist_mp = setmetatable({
    get_script_name = function() return "playlist_controls" end,
    add_key_binding = function(_, name, callback) playlist_bindings[name] = callback end,
    register_event = noop, register_script_message = noop, observe_property = noop, add_hook = noop,
}, {__index = mp})
load_playlist(function(name)
    if name == "mp" then return playlist_mp end
    return require(name)
end, function(path)
    if path == "~~/script-modules/playlist-input.lua" then return {new = function() return {} end} end
    if path == "~~/script-modules/mpvnet-paths.lua" then return {powershell = noop} end
    return dofile(path)
end)

local function eq(actual, expected, label)
    assert(actual == expected, (label or "value") .. ": expected " .. tostring(expected) .. ", got " .. tostring(actual))
end
local function same_area(name, expected)
    assert(areas[name], "missing area: " .. name)
    for i = 1, 4 do eq(areas[name][i], expected[i], name .. " coordinate " .. i) end
end
local function clear_commands() commands, command_strings, messages = {}, {}, {} end
mp.command = function(command)
    command_strings[#command_strings + 1] = command
    if command == "script-binding playlist_controls/previous" then playlist_bindings.previous()
    elseif command == "script-binding playlist_controls/next" then playlist_bindings.next()
    else
        local amount = command:match("^script%-message%-to playback_feedback add%-speed (.+)$")
        if amount then playback.actions['add-speed'](amount) end
    end
end
local function layout(element, x, y, width, height, layer)
    element.layout = {geometry = {x = x, y = y, an = 5, w = width, h = height},
        layer = layer or 50, alpha = {0, 255, 255, 255}, style = ""}
end
local function by_name(name)
    for _, element in ipairs(elements) do if element.name == name then return element end end
    error("missing element: " .. name)
end
local function move_to(x, y)
    mouse_x, mouse_y = x, y
    process_event("mouse_move")
end
local function send_mouse(source, phase)
    local name = source:match("^wheel_") and "input_wheel" or source == "shift+mbtn_left" and "input_mid" or "input"
    local area = areas[name]
    -- mpv delivers each mouse binding only inside its section's nonempty area.
    if not area or area[3] <= area[1] or area[4] <= area[2]
        or mouse_x < area[1] or mouse_x > area[3] or mouse_y < area[2] or mouse_y > area[4] then return false end
    process_event(source, phase)
    return true
end
local function popup_fixture()
    elements = {}
    state.active_element, state.popover = nil, nil
    state.osc_visible, state.mouse_in_window, state.popover_hover_ready = true, true, true
    local speed = new_element("speed", "button")
    bind_buttons("speed"); layout(speed, 250, 690, 42, 24, 50)
    local screenshot = new_element("screenshot", "button")
    bind_buttons("screenshot"); layout(screenshot, 450, 690, 24, 24, 51)
    local enhancement = new_element("enhancement", "button")
    layout(enhancement, 650, 690, 24, 24, 52)
    local volume = new_element("vol_ctrl", "button")
    bind_buttons("vol_ctrl"); layout(volume, 850, 690, 24, 24, 53)
    prepare_elements()
    state.local_popovers = {}
    for name, anchor in pairs({speed = speed, copy_clip = screenshot, enhancement = enhancement, volume = volume}) do
        local box = anchor.hitbox
        state.local_popovers[name] = {anchor = anchor,
            body = {x1 = box.x1 - 10, y1 = box.y1 - 192, x2 = box.x2 + 10, y2 = box.y1},
            region = {x1 = box.x1 - 10, y1 = box.y1 - 192, x2 = box.x2 + 10, y2 = box.y2}}
    end
    clear_commands()
    return speed, screenshot, enhancement, volume
end

local function build_queue_buttons(count, position)
    properties.playlist = {}
    for i = 1, count do properties.playlist[i] = {id = i} end
    properties["playlist-pos"] = position
    host.observers["playlist-count"]("playlist-count", count)
    host.observers["playlist-pos-1"]("playlist-pos-1", position + 1)
    osc_init()
end

function queue_boundaries()
    for _, sample in ipairs({{1, 0, 0, 0}, {3, 0, 0, 1}, {3, 1, 0, 2}, {3, 2, 1, 2}, {0, -1}}) do
        local count, position = sample[1], sample[2]
        build_queue_buttons(count, position)
        for _, action in ipairs({{"playlist_prev", sample[3]}, {"playlist_next", sample[4]}}) do
            local element = by_name(action[1])
            eq(element.enabled, count > 0, action[1] .. " count=" .. count .. " position=" .. position)
            clear_commands(); move_to(element.layout.geometry.x, element.layout.geometry.y)
            send_mouse("mbtn_left", "down"); send_mouse("mbtn_left", "up")
            if count == 0 then
                eq(#commands + #command_strings, 0, "empty queue sends no command")
            else
                eq(#command_strings, 1, "one configured button command")
                eq(#commands, 1, "one real playlist step")
                eq(commands[1][1], "no-osd"); eq(commands[1][2], "playlist-play-index")
                eq(commands[1][3], action[2], "queue target")
                eq(element.eventresponder.mbtn_right_up, nil, "right button stays unbound")
                eq(element.eventresponder["shift+mbtn_left_down"], nil, "middle stays unbound")
            end
            eq(properties["loop-playlist"], "no", "button does not enable queue looping")
        end
    end
    -- An upstream force-active option or loop setting must not enable an empty queue.
    properties["loop-playlist"] = "inf"
    user_opts.buttons_always_active = "playlist_prev,playlist_next"
    build_queue_buttons(0, -1)
    eq(by_name("playlist_prev").enabled, false, "empty previous ignores force-active")
    eq(by_name("playlist_next").enabled, false, "empty next ignores loop setting")
end

function speed_anchor_wheel()
    popup_fixture(); properties.speed = 1
    move_to(250, 690)
    eq(state.popover, "speed", "hover opens speed")
    same_area("input_wheel", {229, 678, 271, 702})
    assert(send_mouse("wheel_up", "press"), "speed anchor must receive wheel up")
    eq(properties.speed, 1.25, "configured wheel up reaches real add_speed")
    assert(send_mouse("wheel_down", "press"), "speed anchor must receive wheel down")
    eq(properties.speed, 1, "configured wheel down reaches real add_speed")
    eq(#commands, 2, "exactly two speed commands")
    eq(messages[1], "倍速 ×1.25"); eq(messages[2], "倍速 ×1.0")
end

function popup_body_does_not_route_wheel()
    popup_fixture()
    local background_actions = 0
    local background = new_element("background", "button")
    background.eventresponder.wheel_up_press = function() background_actions = background_actions + 1 end
    background.eventresponder.wheel_down_press = background.eventresponder.wheel_up_press
    layout(background, 250, 570, 100, 216, 20)
    prepare_elements()
    move_to(250, 690); move_to(250, 570)
    eq(state.popover, "speed", "moving into popup keeps it open")
    eq(send_mouse("wheel_up", "press"), false, "popup body does not capture wheel up")
    eq(send_mouse("wheel_down", "press"), false, "popup body does not capture wheel down")
    -- Even a direct dispatch must not run a control underneath the popup body.
    process_event("wheel_up", "press"); process_event("wheel_down", "press")
    eq(background_actions, 0, "popup body masks underlying controls")
    eq(#commands, 0, "popup body changes no playback property")
    eq(#command_strings, 0, "popup body sends no action")
end

function close_and_move_away()
    popup_fixture()
    move_to(250, 690)
    assert(bindings["local-speed-popup-escape"], "speed popup installs Escape")
    bindings["local-speed-popup-escape"]()
    refresh_input_area()
    eq(state.popover, nil, "Escape closes popup")
    eq(bindings["local-speed-popup-escape"], nil, "Escape binding removed")
    same_area("input_wheel", {229, 678, 271, 702})
    send_mouse("wheel_up", "press")
    eq(#commands, 1, "closed anchor keeps its normal wheel binding")
    clear_commands()
    move_to(250, 690); move_to(100, 100)
    eq(state.popover, nil, "moving away closes popup")
    same_area("input_wheel", {0, 0, 0, 0})
    eq(send_mouse("wheel_up", "press"), false, "outside wheel does not reach anchor")
    move_to(250, 690)
    mouse_x, mouse_y = 100, 100
    send_mouse("mbtn_left", "down"); send_mouse("mbtn_left", "up")
    eq(state.popover, nil, "outside click closes popup")
    eq(#command_strings, 0, "dismissal does not activate background")
end

function other_popovers_and_middle_button()
    popup_fixture()
    move_to(450, 690)
    eq(state.popover, "copy_clip")
    same_area("input_wheel", {0, 0, 0, 0})
    same_area("input_mid", {438, 678, 462, 702})
    send_mouse("shift+mbtn_left", "down"); send_mouse("shift+mbtn_left", "up")
    eq(#command_strings, 1, "one screenshot middle action")
    eq(command_strings[1], "script-binding capture_controls/open-folder", "real configured middle route")
    clear_commands(); move_to(450, 570)
    eq(send_mouse("shift+mbtn_left", "down"), false, "popup body has no middle binding")
    move_to(650, 690)
    eq(state.popover, "enhancement")
    same_area("input_wheel", {0, 0, 0, 0}); same_area("input_mid", {0, 0, 0, 0})
    move_to(850, 690)
    eq(state.popover, "volume", "volume remains outside click-menu routing branch")
    same_area("input_wheel", {838, 678, 862, 702})
    send_mouse("wheel_up", "press")
    eq(command_strings[1], "no-osd add volume 5", "volume anchor keeps configured wheel route")
end

function hidden_and_active_drag()
    popup_fixture(); move_to(250, 690)
    state.active_element = 1
    state.osc_visible = false
    refresh_input_area()
    for _, name in ipairs({"input", "input_wheel", "input_mid"}) do same_area(name, {0, 0, 0, 0}) end
    state.osc_visible = true
    local held = elements[state.active_element]
    mouse_x, mouse_y = 100, 100
    refresh_input_area()
    local box = held.hitbox
    for _, name in ipairs({"input", "input_wheel", "input_mid"}) do
        same_area(name, {box.x1, box.y1, box.x2, box.y2})
    end
    eq(state.active_element, 1, "refresh does not cancel active drag")
end

function anchor_without_wheel_action()
    local speed = popup_fixture()
    speed.eventresponder.wheel_up_press, speed.eventresponder.wheel_down_press = nil, nil
    move_to(250, 690)
    eq(state.popover, "speed")
    same_area("input_wheel", {0, 0, 0, 0})
    same_area("input_mid", {0, 0, 0, 0})
    eq(send_mouse("wheel_up", "press"), false, "no artificial wheel handler")
    state.local_popovers.speed = nil
    refresh_input_area()
    same_area("input_wheel", {0, 0, 0, 0})
end
