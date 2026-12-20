-- Use the registered handlers and real render cycle, including autohide.
local messages, observers, events = host.messages, host.observers, host.events
local properties, bindings, option_callback = host.properties, host.bindings, host.options_changed
local now
mp.get_time = function() return now end
local defaults = {}
for key, value in pairs(state) do defaults[key] = value end

local function fixture(mode, keep)
    now = 0
    settings_display.finish()
    state = {}
    for key, value in pairs(defaults) do state[key] = value end
    state.osd_dimensions = {w = 1280, h = 720, aspect = 1280 / 720}
    user_opts.visibility = mode or 'auto'
    user_opts.keeponpause = keep or 'no'
    user_opts.showonpause = true
    user_opts.hidetimeout = 500
    user_opts.deadzone_hide = 'instant'
    user_opts.keep_with_cursor = false
    user_opts.windowcontrols_independent = true
    user_opts.fadeduration = 0
    user_opts.fadein = false
    visibility_mode(user_opts.visibility, true)
end
local function eq(a,b) assert(a==b,'expected '..tostring(b)..', got '..tostring(a)) end
function explicit_mode_feedback()
    fixture('auto')
    local spoken, commands = {}, {}
    mp.osd_message = function(...) spoken[#spoken+1]={...} end
    mp.commandv = function(...) commands[#commands+1]={...} end
    properties['osd-level']=1
    manual_visibility_mode('cycle')
    eq(properties['user-data/osc/visibility'],'always')
    eq(spoken[1][1],'控制栏始终显示'); eq(spoken[1][2],1.5)
    properties['user-data/mpvnet/feedback/ready']=true
    manual_visibility_mode('cycle')
    eq(properties['user-data/osc/visibility'],'never')
    eq(table.concat(commands[1],'|'),'script-message-to|feedback_osd|show|控制栏已隐藏|1.5')
    idlescreen_visibility('no')
    eq(properties['user-data/osc/idlescreen'],false)
    eq(commands[2][4],'空闲画面已关闭')
    properties['osd-level']=0
    idlescreen_visibility('cycle')
    eq(properties['user-data/osc/idlescreen'],true)
    eq(#spoken,1); eq(#commands,2)
end

local function send(operation,token) messages['settings-display-preview'](token or 'editor-1',operation) end
local function advance(value)
    now=value
    for _,timer in ipairs(host.timers) do timer() end
end
local function pause(value) observers.pause('pause',value) end
local function visible() eq(state.enabled,true);eq(state.osc_visible,true) end

function auto_hide_deadlines()
    fixture('auto')
    user_opts.deadzone_hide = 'timeout'
    show_osc()
    show_wc()
    now = 1
    mouse_leave()
    now = 1.499
    render()
    eq(state.osc_visible, true)
    eq(state.wc_visible, true)
    now = 1.5
    render()
    eq(state.osc_visible, false)
    eq(state.wc_visible, false)

    -- Touch can extend automatic visibility past the mouse deadline.
    show_osc()
    state.touchtime = 1.75
    now = 2
    render()
    eq(state.osc_visible, true)
    now = 2.25
    render()
    eq(state.osc_visible, false)

    fixture('always')
    now = 10
    render()
    eq(state.osc_visible, true)
    eq(state.wc_visible, true)
end

function modes_and_mouse_leave()
    for _,mode in ipairs({'auto','always','never'}) do
        fixture(mode)
        send('begin');visible();eq(user_opts.visibility,mode);eq(properties['user-data/osc/visibility'],mode)
        eq(state.wc_visible,mode=='always')
        mouse_leave();visible()
        user_opts.deadzone_hide='timeout';mouse_leave();visible()
        now=2;render();visible()
        send('end');eq(settings_display.active(),false)
        eq(user_opts.visibility,mode);eq(state.enabled,mode~='never');eq(state.osc_visible,mode=='always')
    end
end
function lease_cancels_fade_out()
    fixture('auto');user_opts.fadeduration=200;user_opts.fadein=true
    state.osc_visible=true;state.anitype='out';state.anistart=0;state.animation=180
    send('begin');visible();eq(state.anitype,nil);eq(state.anistart,nil);eq(state.animation,nil)
end
function renew_expiry_and_foreign_tokens()
    fixture('never');send('renew');eq(settings_display.active(),false)
    send('begin');now=1;send('renew','foreign');send('end','foreign');visible()
    now=2;send('renew');advance(3);visible()
    advance(4.999);visible();advance(5);eq(settings_display.active(),false);eq(state.enabled,false)
    send('renew');eq(settings_display.active(),false)
    send('begin');visible();now=9;send('renew') -- expiry checked even before the timer callback
    eq(settings_display.active(),false);eq(state.enabled,false)
end
function manual_modes_and_hide()
    for _,mode in ipairs({'auto','always','never'}) do
        fixture('auto');send('begin')
        messages['osc-visibility'](mode,true);eq(settings_display.active(),false)
        send('renew');send('end');eq(user_opts.visibility,mode);eq(state.osc_visible,mode=='always')
    end
    fixture();send('begin');messages['osc-hide']();eq(settings_display.active(),false);eq(state.osc_visible,false)
    fixture('always');send('begin');bindings.visibility();eq(user_opts.visibility,'never');eq(settings_display.active(),false)
    fixture();send('begin');messages['osc-visibility']('invalid',true);eq(settings_display.active(),true)
end
function pause_policy_matrix()
    for _,mode in ipairs({'auto','always','never'}) do
        for _,keep in ipairs({'no','bottombar','both'}) do
            fixture(mode,keep);send('begin');pause(true);visible();pause(false);visible()
            eq(user_opts.visibility,mode)
            send('end');eq(state.enabled,mode~='never');eq(state.osc_visible,mode=='always')
            fixture(mode,keep);pause(true);send('begin');pause(false);visible();send('end')
            eq(user_opts.visibility,mode);eq(state.osc_visible,mode=='always')
            fixture(mode,keep);send('begin');pause(true);send('end')
            eq(state.osc_visible,mode~='never');eq(settings_display.active(),false)
            if mode~='never' and keep=='bottombar' then eq(state.keeponpause_active,true) end
            pause(false);eq(user_opts.visibility,mode)
        end
    end
end
function manual_pause_override()
    for _,mode in ipairs({'auto','always','never'}) do
        fixture('auto','both');send('begin');pause(true)
        eq(user_opts.visibility,'always');eq(state.keeponpause_restore,'auto')
        messages['osc-visibility'](mode,true);eq(settings_display.active(),false);eq(state.keeponpause_restore,nil)
        send('renew');pause(false);send('end');eq(user_opts.visibility,mode)
    end
end
function manual_pause_without_lease()
    fixture('auto','both');pause(true)
    eq(state.keeponpause_restore,'auto')
    messages['osc-visibility']('always',true)
    eq(state.keeponpause_restore,'auto');eq(state.keeponpause_active,false)
    pause(false);eq(user_opts.visibility,'auto')
    fixture('auto','bottombar');pause(true);eq(state.keeponpause_active,true)
    messages['osc-visibility']('always',true)
    eq(state.keeponpause_active,true);eq(state.keeponpause_restore,nil)
    pause(false);eq(state.keeponpause_active,false);eq(user_opts.visibility,'always')
end
function pause_display_disabled()
    for _,mode in ipairs({'auto','always','never'}) do
        for _,keep in ipairs({'no','bottombar','both'}) do
            fixture(mode,keep);user_opts.showonpause=false
            pause(true);eq(state.keeponpause_active,false);eq(state.keeponpause_restore,nil)
            send('begin');visible();send('end')
            eq(state.enabled,mode~='never');eq(state.osc_visible,mode=='always')
            eq(state.keeponpause_active,false);eq(state.keeponpause_restore,nil)
            pause(false);eq(user_opts.visibility,mode)
        end
    end
end
function media_shutdown_and_reopen()
    for _,event in ipairs({'start-file','end-file','shutdown'}) do
        fixture('never');send('begin');events[event]();eq(settings_display.active(),false);eq(state.enabled,false)
        send('renew');eq(settings_display.active(),false)
    end
    fixture('never');send('begin');send('begin','editor-2');send('end','editor-1');visible()
    send('renew','editor-1');advance(3);eq(settings_display.active(),false)
    fixture();state.idle_active=true;send('begin');eq(settings_display.active(),false)
end
function media_ends_both_previews()
    for _, event in ipairs({'start-file', 'end-file', 'shutdown'}) do
        fixture('never')
        local scale = user_opts.scalewindowed
        send('begin')
        messages['settings-preview']('editor-1', '1.5', '', 'modernz.scalewindowed')
        visible()
        eq(user_opts.scalewindowed, 1.5)
        events[event]()
        eq(user_opts.scalewindowed, scale)
        eq(settings_display.active(), false)
        eq(state.enabled, false)
    end
end
function option_changes()
    fixture();send('begin');option_callback({scalewindowed=true});visible();eq(settings_display.active(),true)
    user_opts.visibility='never';option_callback({visibility=true});eq(settings_display.active(),false)
    send('renew');eq(state.enabled,false);eq(user_opts.visibility,'never')
end
function idle_and_console()
    fixture('never');send('begin');observers['idle-active']('idle-active',true)
    eq(settings_display.active(),false);eq(state.enabled,false)
    send('renew');eq(settings_display.active(),false)
    fixture();send('begin');observers['user-data/mpv/console/open']('',true)
    eq(settings_display.active(),false);eq(state.osc_visible,false)
    send('renew');eq(settings_display.active(),false)
end

function live_pause_previews_restore_policy()
    fixture('auto');user_opts.showonpause=false;option_callback({showonpause=true})
    pause(true);send('begin')
    messages['settings-preview']('editor-1','both','','modernz.keeponpause')
    eq(user_opts.keeponpause,'both');eq(user_opts.showonpause,true)
    eq(user_opts.visibility,'always');eq(state.keeponpause_restore,'auto');visible()
    messages['settings-preview']('editor-1','bottombar','','modernz.keeponpause')
    eq(user_opts.visibility,'auto');eq(state.keeponpause_restore,nil);eq(state.keeponpause_active,true)
    messages['settings-cancel']('editor-1','modernz.keeponpause')
    eq(user_opts.keeponpause,'no');eq(user_opts.showonpause,false)
    eq(user_opts.visibility,'auto');eq(state.keeponpause_active,false);eq(state.keeponpause_restore,nil)
    visible();send('end');pause(false);eq(user_opts.visibility,'auto')
end

function selector_suspends_mouse_sections_without_changing_visibility()
    fixture('auto');state.osc_visible=true
    local enabled,disabled={},{}
    local video_area_restores=0
    update_video_mouse_area=function() video_area_restores=video_area_restores+1 end
    mp.enable_key_bindings=function(name) enabled[#enabled+1]=name end
    mp.disable_key_bindings=function(name) disabled[name]=(disabled[name] or 0)+1 end
    observers['user-data/mpvnet/track-selector/open']('',true)
    eq(state.track_selector_open,true);eq(user_opts.visibility,'auto');eq(state.osc_visible,true)
    for _,name in ipairs({'video_mouse','showhide','showhide_wc','input','input_wheel','input_mid','window-controls','window-controls-title','window-controls-ontop'}) do
        eq(disabled[name],1)
    end
    do_enable_keybindings();eq(#enabled,0)
    observers['user-data/mpvnet/track-selector/open']('',true);eq(disabled.input,1)
    observers['user-data/mpvnet/track-selector/open']('',false)
    eq(state.track_selector_open,false);eq(user_opts.visibility,'auto');eq(state.osc_visible,true)
    eq(enabled[1],'video_mouse');eq(enabled[2],'input_wheel');eq(enabled[3],'input_mid')
    eq(video_area_restores,1)
    do_enable_keybindings();eq(enabled[4],'showhide');eq(enabled[5],'showhide_wc')
end
function selector_console_handoff_defers_mouse_restore_and_ignores_stale_event()
    fixture('auto');local enabled={}
    mp.enable_key_bindings=function(name) enabled[#enabled+1]=name end
    observers['user-data/mpvnet/track-selector/open']('',true)
    properties['user-data/mpv/console/open']=true
    observers['user-data/mpvnet/track-selector/open']('',false)
    eq(state.track_selector_console_wait,true);eq(#enabled,0)
    do_enable_keybindings();eq(#enabled,0)
    observers['user-data/mpv/console/open']('',false)
    eq(state.track_selector_console_wait,true);eq(#enabled,0)
    properties['user-data/mpv/console/open']=false
    observers['user-data/mpv/console/open']('',false)
    eq(state.track_selector_console_wait,false);eq(enabled[1],'video_mouse')
    local count=#enabled;observers['user-data/mpv/console/open']('',false);eq(#enabled,count)
end
