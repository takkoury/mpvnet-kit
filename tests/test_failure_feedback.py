"""Offline failure feedback through real Lua callbacks and PowerShell reason mapping."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
import unittest

from lua_runtime import load_lua51

from support.lua_source import feedback_module, fragment, playback_host

ROOT = Path(__file__).resolve().parents[1]
CAPTURE = ROOT / 'config/scripts/capture-controls.lua'
HELPER = ROOT / 'config/helpers/capture-media.ps1'
PLAYBACK = ROOT / 'config/scripts/playback-feedback.lua'
DANMAKU = ROOT / 'config/scripts/bilibiliAssert/main.lua'
THUMBFAST = ROOT / 'config/scripts/thumbfast.lua'


class VideoRestore(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()

    def test_restore_tracks_follow_explicit_selection_and_current_visible_video(self):
        self.lua.execute('local h = ' + playback_host() + """
local props,commands=h.props,h.commands
local revision='user-data/mpvnet/video-selection-revision'
props.vid=1
props[revision]=0
props['track-list']={{type='video',id=1},{type='video',id=2}}
local function callback()
    props['current-tracks/video']=props.vid~='no' and props.vid~=false and {id=props.vid} or nil
    local send=h.mp.commandv
    h.mp.commandv=function(prefix, verb, key, ...)
        assert(prefix=='no-osd' and verb=='set' and key=='vid')
        return send(prefix, verb, key, ...)
    end
    h.bindings['audio-only']()
    h.mp.commandv=send
end
callback();assert(props.vid=='no');callback();assert(props.vid==1)
callback();assert(props.vid=='no')
props.vid=2;props[revision]=1 -- explicit picker selection invalidates old restore
callback();assert(props.vid=='no');callback();assert(props.vid==2)
callback();assert(props.vid=='no')
props[revision]=2 -- explicit picker closes video, not audio-only's saved request
callback();assert(props.vid=='auto')
props.vid=1;callback();props.vid=2 -- external native selection also takes priority
callback();assert(props.vid=='no');callback();assert(props.vid==2)
h.start(8,'audio.wav');props.vid='no';props['track-list']={};local count=#commands
callback();assert(#commands==count)
""", 'playback/video-restore')


class FailureFeedback(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        capture = CAPTURE.read_text(encoding='utf-8')
        cls.capture_source = (
            fragment(capture, 'local function feedback(', 'local function clock(')
            + fragment(capture, 'local function run(', '-- Directory opening owns')
            + fragment(capture, 'local function open_folder()', 'local function screenshot()')
        )
        cls.prelude = r'''
local busy, shutting_down = false, false
local pending_png, pending_job, pending_payload
local messages, warnings, removed, bindings, commands = {}, {}, {}, {}, {}
local reply, callback, callback_ok = nil, nil, false
local helper, powershell = 'helper', 'powershell'
local payload_available = true
local clipboard
local statuses={}
local mp = {
    get_property_native=function() return nil end,
    set_property_native = function(k,v) statuses[k]=v;return true end,
    osd_message = function(text) messages[#messages+1] = text end,
    msg = {warn = function(text) warnings[#warnings+1] = text end},
    get_property_number = function() return 123 end,
    get_property = function() return clipboard end,
    add_key_binding = function(_, name, fn) bindings[name] = fn end,
    commandv = function(...) commands[#commands+1] = {...} end,
    command_native_async = function(_, fn) callback = fn end,
}
local utils = {parse_json = function() return reply end}
local os = {remove = function(path) removed[#removed+1] = path end}
local function publish() end
local function token() return '123-1-1' end
local function write_payload() return payload_available and 'owned-payload.json' or nil end
local function eq(a,b) assert(a==b, tostring(a)..' ~= '..tostring(b)) end
''' + 'local feedback_client = ' + feedback_module() + '.new(mp)\n'

    def run_capture(self, body):
        self.lua.execute(self.prelude + self.capture_source + body, 'capture/feedback')

    def test_capture_reason_messages_and_cleanup(self):
        cases = {
            'ffmpeg-missing': '未找到 FFmpeg', 'access-denied': '权限不足',
            'clipboard': '复制失败', 'save': '无法保存文件',
            'encode-mp4': 'MP4 生成失败', 'encode-webp': 'WebP 生成失败',
            'encode-gif': 'GIF 生成失败', 'cancelled': '操作已取消',
            'file-missing': '找不到文件', 'invalid-range': '片段范围无效',
            'invalid-path': '输出路径无效', 'directory': '文件夹不可用',
            'temporary-file': '请检查临时文件夹',
            'no-video': '请先打开视频',
            'stream-unavailable': '此视频无法导出片段\n请换一个视频',
        }
        for reason, message in cases.items():
            with self.subTest(reason=reason):
                self.run_capture('''
run({action='clip'}, 'SUCCESS', '导出失败', function() error('failure called done') end)
eq(busy, true)
reply = {ok=false, reason=%s, phase='mp4'}
callback(false, {status=1,stdout='mock'})
eq(messages[#messages], %s)
eq(busy, false); eq(pending_payload,nil); eq(pending_job,nil)
eq(removed[1], 'owned-payload.json'); eq(#removed,1)
''' % (json.dumps(reason), json.dumps(message if reason in ('clipboard','cancelled','encode-mp4','encode-webp','encode-gif','stream-unavailable') else ('无法导出' if reason=='ffmpeg-missing' else '导出失败')+('：' if reason=='access-denied' else '\n')+message, ensure_ascii=False)))

    def test_unknown_or_malformed_failure_does_not_echo_details(self):
        for data in ('{ok=false,reason="https://private.test/?token=secret",phase="private-path"}', 'true', 'nil'):
            with self.subTest(reply=data):
                self.run_capture('''
run({action='clip'}, 'SUCCESS', '导出失败')
reply = %s
callback(false, {status=1,stdout='private'})
eq(messages[#messages], '导出失败'); eq(warnings[1], 'Capture failed: worker')
eq(busy,false); eq(pending_payload,nil)
''' % data)

    def test_success_and_old_helper_fallback(self):
        self.run_capture('''
local done=false
run({action='clip'}, 'CLIP SAVED', '导出失败', function() done=true end)
reply={ok=true}; callback(true, {status=0,stdout='mock'})
eq(done,true); eq(messages[#messages],'CLIP SAVED'); eq(#warnings,0); eq(busy,false)
run({action='clip'}, 'CLIP SAVED', '导出失败')
reply={ok=false,phase='ffmpeg'}; callback(false,{status=1,stdout='mock'})
eq(messages[#messages],'无法导出\\n未找到 FFmpeg')
''')

    def test_temp_failure_and_folder_state_isolation(self):
        self.run_capture('''
payload_available=false; pending_png='owned.png'
run({action='screenshot'}, 'SUCCESS', '无法截图')
eq(messages[#messages],'无法截图\\n请检查临时文件夹'); eq(busy,false)
eq(removed[1],'owned.png'); eq(callback,nil)
payload_available=true; busy=true; pending_job='existing-job'
open_folder(); reply={ok=false,reason='directory'}; callback(false,{status=1,stdout='mock'})
eq(messages[#messages],'无法打开输出文件夹\\n文件夹不可用')
eq(busy,true); eq(pending_job,'existing-job')
''')

    def test_explicit_clipboard_url_delegates_to_playlist_input(self):
        self.lua.execute('local h = ' + playback_host() + """
h.bindings['clipboard-url']()
local cmd=h.commands[1]
assert(#h.commands==1 and cmd[1]=='script-message-to')
assert(cmd[2]=='playlist_controls' and cmd[3]=='open-clipboard-url')
""", 'playback/clipboard')

    def test_complete_lua_syntax(self):
        self.lua.check_syntax(CAPTURE)
        self.lua.check_syntax(PLAYBACK)


class DanmakuFailureFeedback(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.source = DANMAKU.read_text(encoding='utf-8')
        cls.prelude = 'local feedback_module = ' + feedback_module() + r'''
local messages, logs, calls, removed, durations, commands = {}, {}, {}, {}, {}, {}
local properties, events, timers, handlers, observers = {}, {}, {}, {}, {}
local opt_cid
local hooks={}
local tracks, file_meta = {}, nil
local callback = nil
local media_path = 'https://private.test/video?token=secret'
local mp = {
    get_property=function(name, default)
        if name=='path' then return media_path end
        if name=='pid' then return '123' end
        if properties[name]~=nil then return properties[name] end
        return default
    end,
    get_property_number=function(_, default) return default end,
    get_property_native=function(name) if name=='track-list' then return tracks end;return properties[name] end,
    set_property=function(name,value) properties[name]=value;return true end,
    set_property_native=function(name,value) properties[name]=value;return true end,
    commandv=function(...)
        local args={...};commands[#commands+1]=args
        if args[1]=='sub-add' then
            tracks[#tracks+1]={type='sub',id=7,title='Bilibili Danmaku',['external-filename']=args[2]}
        elseif args[1]=='sub-remove' then
            for i,row in ipairs(tracks) do if row.type=='sub' and row.id==args[2] then table.remove(tracks,i);break end end
        end
        return true
    end,
    get_opt=function() return opt_cid end,
    get_time=function() return 1 end,
    get_script_directory=function() return 'private-script-path' end,
    command_native=function(args) assert(args[1]=='expand-path'); return args[2] end,
    command_native_async=function(command, fn) calls[#calls+1]=command;callback=fn;return {} end,
    abort_async_command=function() end,
    osd_message=function(text,duration) messages[#messages+1]=text;durations[#durations+1]=duration end,
    msg={info=function(text) logs[#logs+1]=text end},
    register_event=function(name,fn)
        local previous=events[name]
        events[name]=function() if previous then previous() end;fn() end
    end,
    observe_property=function(name,_,fn) observers[name]=fn end,
    add_timeout=function(seconds,fn)
        local timer={seconds=seconds,fn=fn,kill=function(self) self.stopped=true end}
        timers[#timers+1]=timer
        return timer
    end,
    register_script_message=function(name,fn) handlers[name]=fn end, add_key_binding=function() end,
    add_hook=function(name,_,fn) hooks[name]=fn end,
}
package.loaded['mp']=mp
package.loaded['mp.utils']={join_path=function(a,b) return a..'/'..b end,
    file_info=function() return file_meta end}
package.loaded['mp.options']={read_options=function() end}
local real_dofile=dofile
local dofile=function(path)
    if path == '~~/script-modules/feedback.lua' then return feedback_module end
    if path == 'private-script-path/ass-track.lua' then return real_dofile(ASS_SCRIPT) end
    if path == '~~/script-modules/user-settings.lua' then return real_dofile(SETTINGS_MODEL) end
    assert(path == '~~/script-modules/mpvnet-paths.lua', 'unexpected dofile '..path)
    return {options={python_path=''}, private_tool=function() end,temp_directory=function() return 'owned-temp' end}
end
local os={time=function() return 1 end,getenv=function() return 'owned-temp' end,
    remove=function(path) removed[#removed+1]=path end}
local function eq(a,b) assert(a==b,tostring(a)..' ~= '..tostring(b)) end
'''

    def run_case(self, body):
        prelude = self.prelude.replace('ASS_SCRIPT', json.dumps((DANMAKU.parent / 'ass-track.lua').as_posix()))
        prelude = prelude.replace('SETTINGS_MODEL', json.dumps((ROOT / 'config/script-modules/user-settings.lua').as_posix()))
        helpers = """
local function complete(written, positioned)
    callback(true,{status=0,stdout='KitDanmaku/1 8 0 0 0 '..(positioned or 0)..' '..written})
end
local function acknowledge()
    local state='active:'..properties[request].serial..':1000x500'
    properties[surface]=state
    observers[surface](surface,state)
end
local function preview(key,value)
    handlers['settings-preview']('probe',value,'','danmaku.'..key)
    timers[#timers].fn()
end
"""
        self.lua.execute(prelude + self.source + helpers + body, 'danmaku/failure-feedback')

    def test_only_explicit_spawn_failure_points_to_python_path(self):
        for success, result, expected in (
            ('true', "{status=-3,error_string='init'}", '弹幕加载失败\n请检查 Python 路径'),
            ('true', "{status=1,error_string='',stdout='HTTP 403 private URL'}", '弹幕加载失败'),
            ('true', "{status=2,error_string='',stdout='conversion failed'}", '弹幕加载失败'),
            ('true', "{status=-2,error_string='killed'}", '弹幕加载失败'),
            ('false', 'nil', '弹幕加载失败'),
        ):
            with self.subTest(result=result):
                self.run_case('''
Danmaku_process('123');eq(#calls,1)
callback(%s,%s,'private-path https://private.test/?token=secret')
eq(messages[#messages],%s);eq(durations[#durations],4)
eq(properties['user-data/mpvnet/feedback/danmaku'],'');eq(#removed,2);assert(removed[1]:match('%%.ass$'));assert(removed[2]:match('%%.events$'))
for _,text in ipairs(messages) do assert(not text:find('private',1,true)) end
for _,text in ipairs(logs) do assert(not text:find('private',1,true)) end
''' % (success, result, json.dumps(expected, ensure_ascii=False)))

    def test_stale_failure_remains_silent_and_cleans_only_owned_output(self):
        self.run_case('''
Danmaku_process('123');local old_callback=callback
Danmaku_terminate();local count=#messages
old_callback(true,{status=-3,error_string='init'})
eq(#messages,count);eq(#logs,0);eq(#removed,3);eq(removed[1],removed[3])
assert(removed[1]:find('owned-temp/bilibili-',1,true)==1)
''')

    def test_replacement_callback_cannot_clear_current_loading(self):
        self.run_case("""
Danmaku_process('123');local old=callback
Danmaku_process('456');local newest=callback
local count=#messages
old(true,{status=-3,error_string='init'})
eq(#messages,count);eq(properties['user-data/mpvnet/feedback/danmaku'],'正在加载弹幕…')
newest(false,{status=1});eq(properties['user-data/mpvnet/feedback/danmaku'],'')
eq(messages[#messages],'弹幕加载失败');eq(durations[#durations],4)
""")

    def test_success_log_osd_never_exposes_path_and_toggle_is_short(self):
        self.run_case("""
o.log_osd=true;file_meta={is_file=true,size=2400}
properties.sid='1';properties['secondary-sid']='no'
Danmaku_process('123');eq(messages[1],'正在加载弹幕…');eq(durations[1],1.5)
callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 12'})
eq(properties['user-data/mpvnet/feedback/danmaku'],'')
eq(messages[#messages],'弹幕已加载');eq(durations[#durations],2)
eq(properties.sid,'1');eq(properties['secondary-sid'],7)
eq(properties['user-data/mpvnet/danmaku/reloadable-track'],nil) -- explicitly requested CID
local count=#messages;Danmaku_toggle();eq(#messages,count+1)
eq(messages[#messages],'弹幕已关闭');eq(durations[#durations],1.5)
for _,text in ipairs(messages) do assert(not text:find('owned-temp',1,true));assert(not text:find('private',1,true)) end
""")

    def test_end_file_shutdown_and_media_mismatch_end_only_owned_status(self):
        self.run_case("""
Danmaku_process('123');local old=callback
media_path='new-media';old(true,{status=0})
eq(properties['user-data/mpvnet/feedback/danmaku'],'');eq(#commands,0)
Danmaku_process('456');old=callback;events['end-file']()
eq(properties['user-data/mpvnet/feedback/danmaku'],'')
old(false,nil);eq(properties['user-data/mpvnet/feedback/danmaku'],'')
Danmaku_process('789');old=callback;events.shutdown();local count=#messages
old(false,nil);eq(#messages,count);eq(properties['user-data/mpvnet/feedback/danmaku'],'')
""")

    def test_ready_coordinator_and_occupied_slot_do_not_start_worker(self):
        self.run_case("""
properties['user-data/mpvnet/feedback/ready']=true;properties['secondary-sid']='3'
Danmaku_process('123');eq(#calls,0);eq(#messages,0)
eq(commands[1][2],'feedback_osd');eq(commands[1][4],'次字幕已占用，无法加载弹幕');eq(commands[1][5],'4')
""")

    def test_ready_loading_is_only_state_and_clears_on_media_end(self):
        self.run_case("""
properties['user-data/mpvnet/feedback/ready']=true
Danmaku_process('123');eq(#messages,0);eq(#commands,0)
eq(properties['user-data/mpvnet/feedback/danmaku'],'正在加载弹幕…')
events['end-file']();eq(properties['user-data/mpvnet/feedback/danmaku'],'')
eq(#commands,0);eq(#messages,0)
""")

    def test_worker_completion_rechecks_new_subtitle_slot_owner(self):
        self.run_case("""
file_meta={is_file=true,size=2400};Danmaku_process('123')
properties['secondary-sid']='3';properties['secondary-sub-visibility']=true
properties['secondary-sub-ass-override']='force'
callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 12'})
eq(#commands,0);eq(properties['secondary-sid'],'3')
eq(properties['secondary-sub-visibility'],true);eq(properties['secondary-sub-ass-override'],'force')
eq(messages[#messages],'次字幕已占用，无法加载弹幕');eq(durations[#durations],4)
""")

    def test_detection_skips_incomplete_and_non_subtitle_track_metadata(self):
        self.run_case("""
file_meta={is_file=true,size=2400}
local source='https://example.test/123.xml'
tracks={{type='audio',id=1,lang='danmaku',['external-filename']=source},
        {type='sub',id=2,lang='danmaku'},
        {type='sub',id=3,lang='danmaku',['external-filename']='unrelated'},
        {type='sub',id=4,lang='danmaku',['external-filename']=source}}
events['file-loaded']()
eq(#calls,1);eq(calls[1].args[#calls[1].args],'123')
eq(commands[1][1],'sub-remove');eq(commands[1][2],4)
callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 12'})
eq(properties['user-data/mpvnet/danmaku/reloadable-track'],7)
events['end-file']()
eq(properties['user-data/mpvnet/danmaku/reloadable-track'],false)
""")

    def test_rejected_subtitle_assignment_does_not_report_success(self):
        self.run_case("""
file_meta={is_file=true,size=2400};properties['secondary-sid']='no'
properties['secondary-sub-visibility']=true;properties['secondary-sub-ass-override']='force'
local set=mp.set_property_native
mp.set_property_native=function(name,value) if name=='secondary-sid' then return false end;return set(name,value) end
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 12'})
eq(messages[#messages],'弹幕加载失败');eq(durations[#durations],4)
eq(properties['user-data/mpvnet/feedback/danmaku'],'')
eq(properties['secondary-sub-visibility'],true);eq(properties['secondary-sub-ass-override'],'force')
eq(commands[#commands][1],'sub-remove');eq(commands[#commands][2],7);events['end-file']();eq(#removed,2)
for _,text in ipairs(messages) do assert(text~='弹幕已加载') end
""")

    def test_ass_preview_selects_with_native_styles_and_restores_after_dismissal(self):
        self.run_case("""
file_meta={is_file=true};properties['secondary-sid']='no'
properties['secondary-sub-ass-override']='strip';properties['secondary-sub-visibility']=false
local set=mp.set_property_native
mp.set_property_native=function(name,value)
    if name=='secondary-sid' and value==7 then eq(properties['secondary-sub-ass-override'],false) end
    return set(name,value)
end
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 7 0 0 0 0 7'})
eq(properties['secondary-sid'],7)
Danmaku_toggle()
eq(properties['secondary-sid'],'no');eq(properties['secondary-sub-ass-override'],'strip')
eq(properties['secondary-sub-visibility'],false)
""")

    def test_late_secondary_assignment_stops_ass_before_any_style_change(self):
        self.run_case("""
file_meta={is_file=true};properties['secondary-sid']='no'
properties['secondary-sub-ass-override']='strip';properties['secondary-sub-visibility']=false
local command=mp.commandv
mp.commandv=function(name,...)
    if name=='sub-add' then properties['secondary-sid']='4' end
    return command(name,...)
end
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 7 0 0 0 0 7'})
eq(properties['secondary-sid'],'4');eq(properties['secondary-sub-ass-override'],'strip')
eq(properties['secondary-sub-visibility'],false);eq(commands[#commands][1],'sub-remove')
eq(messages[#messages],'次字幕已占用，无法加载弹幕')
""")

    def test_native_layer_and_hotkey_leave_existing_subtitles_and_video_untouched(self):
        self.run_case("""
properties[surface]='idle'
properties.sid='8';properties['secondary-sid']='3';properties['secondary-sub-visibility']=false
properties['secondary-sub-ass-override']='strip';o.fps_vf=true
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 0'})
eq(#commands,0);eq(properties[request].area,.25);eq(properties[request].scale,1)
eq(properties[request].scrolling,10);eq(properties[request].opacity,.95)
local first=properties[request].serial
observers[surface](surface,'active:'..first..':1000x500')
eq(timers[#timers].stopped,true)
Danmaku_toggle();eq(properties[request],false);eq(intent,false)
hooks.on_unload();events['end-file']()
Danmaku_toggle();eq(intent,false);eq(messages[#messages],'无可用弹幕')
Danmaku_process('456');callback(true,{status=0,stdout='KitDanmaku/1 9 0 0 0 0 0'})
eq(properties[request],false);eq(properties[root..'status'].shown,false)
Danmaku_toggle();assert(properties[request].serial>first);eq(intent,false)
observers[surface](surface,'failed:'..first);eq(#calls,2);eq(intent,false)
acknowledge();eq(intent,true);eq(messages[#messages],'弹幕已开启')
events.shutdown();eq(properties[request],false)
eq(#commands,0);eq(properties.sid,'8');eq(properties['secondary-sid'],'3')
eq(properties['secondary-sub-visibility'],false);eq(properties['secondary-sub-ass-override'],'strip')
""")

    def test_fault_falls_back_once_and_retries_only_after_the_subtitle_slot_is_free(self):
        self.run_case("""
properties[surface]='idle';properties['secondary-sid']='3'
properties['secondary-sub-visibility']=false;properties['secondary-sub-ass-override']='strip'
Danmaku_process('123',true);callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 0'})
local id=properties[request].serial
observers[surface](surface,'failed:'..id)
eq(properties[request],false);eq(properties['secondary-sid'],'3');eq(#calls,1)
eq(properties[root..'status'].fallback,true);eq(properties[root..'status'].shown,false)
Danmaku_toggle();eq(#calls,1);eq(intent,nil)
properties['secondary-sid']='no';Danmaku_toggle();eq(#calls,2)
assert(table.concat(calls[2].args,' '):find('--reuse',1,true));eq(intent,nil)
file_meta={is_file=true};callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 9'})
eq(intent,true);eq(properties['secondary-sid'],7);eq(properties['secondary-sub-visibility'],true)
eq(properties[root..'reloadable-track'],7);eq(properties[root..'status'].mode,'ass')
observers[surface](surface,'failed:'..id);eq(#calls,2)
hooks.on_unload()
eq(properties['secondary-sid'],'no');eq(properties['secondary-sub-visibility'],false)
eq(properties['secondary-sub-ass-override'],'strip');eq(properties[root..'reloadable-track'],false)
tracks={};events['end-file']();eq(properties['secondary-sub-ass-override'],'strip')
""")

    def test_timeout_and_retired_worker_never_displace_new_media(self):
        self.run_case("""
properties[surface]='idle'
Danmaku_process('123');local late=callback;timers[#timers].fn()
eq(messages[#messages],'弹幕加载超时');eq(active,nil)
Danmaku_process('456');callback(true,{status=0,stdout='KitDanmaku/1 1 0 0 0 0 0'})
local id=properties[request].serial
local startup=timers[#timers].fn;local count=#messages
late(true,{status=0,stdout='KitDanmaku/1 8 0 0 0 0 0'})
eq(id,properties[request].serial);eq(#messages,count)
Danmaku_toggle();startup();eq(#calls,2);eq(properties[request],false)
Danmaku_toggle();timers[#timers].fn();eq(#calls,3)
local job=callback;hooks.on_unload();job(true,{status=0,stdout='KitDanmaku/1 1 0 0 0 0 1'})
eq(properties[request],false);eq(#commands,0)
""")

    def test_controlled_preview_and_cancel_do_not_download_comments_again(self):
        self.run_case("""
properties[surface]='idle'
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 0'})
local function preview(key,v)
    handlers['settings-preview']('current',v,'','danmaku.'..key);timers[#timers].fn()
end
preview('speed','2');eq(properties[request].scrolling,5)
preview('scale','1.25');eq(properties[request].scale,1.25)
preview('color','false');eq(properties[request].color,false)
preview('area','1');eq(properties[request].area,.75)
preview('protect','false');eq(properties[request].area,1)
handlers['settings-cancel']('retired','danmaku.scale');eq(properties[request].scale,1.25)
handlers['settings-cancel']('current','danmaku.scale');timers[#timers].fn()
eq(properties[request].scale,1);eq(#calls,1);eq(#commands,0)
preview('renderer','ass');eq(#calls,2);local late=callback
preview('renderer','independent');late(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 0 10'})
eq(properties[root..'status'].mode,'independent');eq(#commands,0)
""")

    def test_font_change_reuses_events_and_rebuilds_ass_only_when_it_has_text(self):
        self.run_case("""
properties[surface]='idle';properties['sub-font']='User Subtitle'
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 4 0 0 0 0 0'})
local file=properties[request].file
eq(properties[request].font,'Microsoft YaHei')
local function preview(key,value)
    handlers['settings-preview']('current',value,'','danmaku.'..key)
    timers[#timers].fn()
end
preview('font','string:楷体');eq(properties[request].font,'楷体')
eq(properties[request].file,file);eq(#calls,1)
handlers['settings-cancel']('current','danmaku.font');timers[#timers].fn()
eq(properties[request].font,'Microsoft YaHei');eq(#calls,1)
preview('font','string:Segoe UI');preview('renderer','ass')
eq(#calls,2);local args=table.concat(calls[2].args,'|')
assert(args:find('--font=Segoe UI|',1,true));assert(args:find('--reuse',1,true))
file_meta={is_file=true};callback(true,{status=0,stdout='KitDanmaku/1 4 0 0 0 0 4'})
eq(properties[request],false)
preview('font','string:SimSun');eq(#calls,3)
args=table.concat(calls[3].args,'|')
assert(args:find('--font=SimSun|',1,true));assert(args:find('--reuse',1,true))
callback(true,{status=0,stdout='KitDanmaku/1 4 0 0 0 0 4'})
eq(properties['sub-font'],'User Subtitle');eq(properties['secondary-sid'],7)
preview('renderer','independent');eq(#calls,3)
eq(properties[request].font,'SimSun');eq(properties[request].file,file)
eq(properties['sub-font'],'User Subtitle')
""")

    def test_filtering_the_last_rows_never_sets_a_false_hotkey_preference(self):
        self.run_case("""
properties[surface]='idle'
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 0 0 0 7 0 0'});acknowledge()
eq(properties[root..'status'].shown,true)
handlers['settings-preview']('owner','false','','danmaku.color');timers[#timers].fn()
eq(properties[root..'status'].shown,false);eq(properties[request],false)
Danmaku_toggle();eq(intent,nil);eq(messages[#messages],'无可用弹幕')
handlers['settings-cancel']('owner','danmaku.color');timers[#timers].fn();acknowledge()
eq(properties[root..'status'].shown,true)
handlers['settings-preview']('owner','false','','danmaku.still');timers[#timers].fn()
eq(properties[root..'status'].shown,false);eq(#calls,1)
""")

    def test_positioned_comments_can_be_skipped_without_losing_ordinary_rows(self):
        self.run_case("""
properties[surface]='idle';properties['secondary-sid']='3';file_meta={is_file=true}
Danmaku_process('123');callback(true,{status=0,stdout='KitDanmaku/1 12 0 0 0 5 5'});acknowledge()
eq(properties[root..'status'].mode,'independent');eq(properties[root..'status'].shown,true)
eq(properties['secondary-sid'],'3');eq(#commands,0)
handlers['settings-preview']('session','false','','danmaku.advanced');timers[#timers].fn()
eq(#calls,1);eq(active.written,0);eq(active.ass,nil)
eq(properties[root..'status'].shown,true);eq(#commands,0)
handlers['settings-cancel']('session','danmaku.advanced');timers[#timers].fn()
eq(#calls,1);eq(active.written,5);eq(properties['secondary-sid'],'3')
eq(properties[root..'status'].shown,true);eq(#commands,0)
""")

    def test_ass_handoff_restores_only_borrowed_options_and_preserves_next_episode(self):
        self.run_case("""
file_meta={is_file=true};properties.sid='1';properties['secondary-sid']='no'
properties['secondary-sub-visibility']=false;properties['secondary-sub-ass-override']='strip'
tracks={{type='sub',id=3,title='Ordinary'}}
Danmaku_process('123',true);complete(8);eq(properties['secondary-sid'],7)
properties['secondary-sid']='3'
observers['secondary-sid']('secondary-sid',7) -- delivery can lag the real selection
eq(properties['secondary-sub-visibility'],false);eq(properties['secondary-sub-ass-override'],'strip')
eq(properties[root..'status'].shown,false);eq(properties[root..'reloadable-track'],false)
eq(#tracks,1);eq(tracks[1].id,3)
Danmaku_toggle();eq(messages[#messages],'次字幕已占用，无法加载弹幕')
eq(properties['secondary-sid'],'3');eq(intent,nil)
hooks.on_unload();eq(properties.sid,'1');eq(properties['secondary-sid'],'3')
properties['secondary-sid']='no';media_path='next';Danmaku_process('456');complete(8)
eq(properties[root..'status'].shown,true);eq(properties['secondary-sid'],7)
""")

    def test_d_can_reopen_after_deselect_even_before_observer_delivery(self):
        self.run_case("""
file_meta={is_file=true};properties['secondary-sid']='no'
properties['secondary-sub-ass-override']='strip';properties['secondary-sub-visibility']=false
Danmaku_process('123');complete(8)
properties['secondary-sid']='no'
Danmaku_toggle();eq(messages[#messages],'弹幕已开启');eq(intent,true)
eq(properties['secondary-sid'],7);eq(#calls,1)
properties['secondary-sub-ass-override']='force';properties['secondary-sub-visibility']=false
properties['secondary-sid']='3'
hooks.on_unload();eq(properties['secondary-sid'],'3')
eq(properties['secondary-sub-ass-override'],'force');eq(properties['secondary-sub-visibility'],false)
""")

    def test_losing_positioned_subtitles_does_not_disable_the_ordinary_layer(self):
        self.run_case("""
properties[surface]='idle';properties['secondary-sid']='no';file_meta={is_file=true}
Danmaku_process('123');complete(2,2);acknowledge()
properties['secondary-sid']='3';observers['secondary-sid']()
eq(properties[root..'status'].shown,true);eq(properties['secondary-sid'],'3')
Danmaku_toggle();eq(intent,false);eq(properties[request],false)
eq(properties['secondary-sid'],'3');eq(messages[#messages],'弹幕已关闭')
""")

    def test_unsuccessful_native_activation_never_commits_the_hotkey(self):
        for failure in ("observers[surface](surface,'failed:'..id)", "timers[#timers].fn()"):
            with self.subTest(failure=failure):
                self.run_case("""
properties[surface]='idle';preferences.autoplay=false;properties['secondary-sid']='3'
Danmaku_process('123');complete(0);Danmaku_toggle()
local id=properties[request].serial
eq(intent,nil);eq(properties[root..'status'].shown,false)
assert(messages[#messages]~='弹幕已开启')
""" + failure + """
eq(messages[#messages],'独立弹幕不可用，次字幕已占用')
eq(intent,nil);eq(properties[request],false);eq(properties[root..'status'].shown,false)
hooks.on_unload();media_path='next';properties['secondary-sid']='no'
Danmaku_process('456');complete(0)
eq(properties[root..'status'].shown,false);eq(properties[request],false)
""")

    def test_only_matching_activation_or_successful_fallback_confirms_d(self):
        self.run_case("""
properties[surface]='idle';preferences.autoplay=false;properties['secondary-sid']='no'
Danmaku_process('123');complete(0);Danmaku_toggle()
local old=properties[request].serial;local late=timers[#timers].fn
Danmaku_toggle();eq(intent,nil);eq(properties[request],false)
late();observers[surface](surface,'active:'..old..':1000x500')
eq(properties[root..'status'].shown,false);eq(#calls,1)
Danmaku_toggle();local id=properties[request].serial;assert(id~=old)
observers[surface](surface,'active:'..old..':1000x500');eq(intent,nil)
observers[surface](surface,'failed:'..id);eq(intent,nil);eq(#calls,2)
file_meta={is_file=true};complete(8)
eq(intent,true);eq(properties['secondary-sid'],7);eq(messages[#messages],'弹幕已开启')
hooks.on_unload();media_path='next';Danmaku_process('456');complete(0)
local retired=properties[request].serial
hooks.on_unload();observers[surface](surface,'active:'..retired..':1000x500')
eq(properties[root..'status'],false);eq(properties[request],false)
""")

    def test_initial_ass_conflict_defers_the_source_until_a_retry_or_renderer_change(self):
        for retry in ('release', 'independent', 'unload'):
            with self.subTest(retry=retry):
                self.run_case("""
properties[surface]='idle';preferences.renderer='ass';properties['secondary-sid']='3'
tracks={{type='sub',id=3,title='Ordinary'},
        {type='sub',id=4,lang='danmaku',['external-filename']='https://example.test/123.xml'}}
events['file-loaded']();eq(#tracks,1);eq(#calls,0)
Danmaku_toggle();eq(#calls,0);eq(intent,nil);eq(messages[#messages],'次字幕已占用，无法加载弹幕')
local retry='%s'
if retry=='release' then
    properties['secondary-sid']='no';Danmaku_toggle();eq(#calls,1)
    file_meta={is_file=true};complete(8);eq(properties[root..'reloadable-track'],7)
    eq(intent,true);eq(messages[#messages],'弹幕已开启')
elseif retry=='independent' then
    preview('renderer','independent');eq(#calls,1);complete(0);acknowledge()
    eq(properties[root..'status'].shown,true);eq(properties['secondary-sid'],'3')
else
    hooks.on_unload();properties['secondary-sid']='no';Danmaku_toggle();eq(#calls,0)
    eq(messages[#messages],'无可用弹幕');eq(active,nil)
end
if calls[1] then eq(calls[1].args[#calls[1].args],'123') end
""" % retry)

    def test_cancelling_deferred_first_load_keeps_source_and_retires_only_its_own_cache(self):
        self.run_case("""
properties['secondary-sid']='3';preferences.autoplay=false;file_meta={is_file=true}
Danmaku_process('123',true);eq(#calls,0)
properties['secondary-sid']='no';Danmaku_toggle();eq(#calls,1)
local old=callback;local old_cache=active.events
Danmaku_toggle();eq(intent,nil);eq(properties['user-data/mpvnet/feedback/danmaku'],'')
eq(messages[#messages],'已取消开启弹幕')
Danmaku_toggle();eq(#calls,2);assert(active.events~=old_cache)
local count=#messages
old(false,nil);eq(#messages,count);eq(removed[#removed],old_cache)
for _,path in ipairs(removed) do assert(path~=active.events) end
complete(8);eq(intent,true);eq(properties[root..'reloadable-track'],7)
eq(messages[#messages],'弹幕已开启')
""")

    def test_native_retry_after_occupied_slot_and_stale_failure_during_preview(self):
        self.run_case("""
properties['secondary-sid']='3';preferences.autoplay=false
Danmaku_process('123',true);eq(#calls,0)
properties[surface]='idle';observers[surface](surface,'idle')
eq(#calls,1);complete(0);eq(properties[root..'status'].shown,false)
Danmaku_toggle();local first=properties[request].serial
preview('scale','1.5');assert(first~=properties[request].serial)
observers[surface](surface,'failed:'..first);eq(intent,nil)
observers[surface](surface,'active:'..first..':1000x500');eq(intent,nil)
local late=timers[#timers].fn
acknowledge();eq(intent,true);eq(properties[root..'status'].shown,true)
local count=#messages;acknowledge();late()
eq(#calls,1);eq(#messages,count);eq(properties['secondary-sid'],'3')
""")

    def test_undo_renderer_preview_restores_ordinary_rows_without_another_worker(self):
        self.run_case("""
properties[surface]='idle';properties['secondary-sid']='no';file_meta={is_file=true}
Danmaku_process('123');complete(0);acknowledge()
local cache=properties[request].file
preview('renderer','ass');complete(8);eq(properties['secondary-sid'],7)
handlers['settings-cancel']('probe','danmaku.renderer');timers[#timers].fn()
eq(#calls,2);eq(properties[request].file,cache);acknowledge()
eq(properties['secondary-sid'],'no');eq(properties[root..'status'].mode,'independent')
eq(properties['user-data/mpvnet/settings-runtime/danmaku.renderer'].effective,'independent')
""")

    def test_undo_restores_the_original_ass_across_multiple_previews_and_failure(self):
        for positioned in (0, 2):
            with self.subTest(positioned=positioned):
                self.run_case("""
local positioned=%d
properties[surface]='idle';properties['secondary-sid']='no';file_meta={is_file=true}
if positioned==0 then preferences.renderer='ass' end
Danmaku_process('123');complete(positioned>0 and 2 or 8,positioned)
if positioned>0 then acknowledge() end
local original=tracks[1]['external-filename']
preview('font','string:KaiTi');complete(positioned>0 and 2 or 8,positioned)
assert(tracks[1]['external-filename']~=original)
preview('font','string:SimSun');callback(true,{status=1})
eq(messages[#messages],'弹幕加载失败')
handlers['settings-cancel']('probe','danmaku.font');timers[#timers].fn()
eq(#calls,3);eq(tracks[1]['external-filename'],original)
for _,file in ipairs(removed) do assert(file~=original) end
if positioned>0 then eq(properties[request].font,'Microsoft YaHei') end
hooks.on_unload();local count=0
for _,file in ipairs(removed) do if file==original then count=count+1 end end
eq(count,1)
""" % positioned)

    def test_retiring_reuse_retries_locked_files_without_removing_the_live_cache(self):
        self.run_case("""
properties['secondary-sid']='no';file_meta={is_file=true}
Danmaku_process('123');complete(8)
local cache=active.events
preview('font','string:KaiTi');local first=callback
preview('font','string:SimSun');local last=callback
first(false,nil)
for _,file in ipairs(removed) do assert(file~=cache) end
local locked=true;local tries=0;local remove=os.remove
os.remove=function(file)
    if file==cache then
        tries=tries+1
        if locked then return nil,'Permission denied',13 end
    end
    return remove(file)
end
hooks.on_unload();eq(tries,1)
local retry=timers[#timers]
media_path='next';Danmaku_process('456');local current=active.events
last(false,nil);assert(tries>=2);locked=false
retry.fn()
local deleted=false
for _,file in ipairs(removed) do assert(file~=current);if file==cache then deleted=true end end
assert(deleted);eq(properties['user-data/mpvnet/feedback/danmaku'],'正在加载弹幕…')
""")

    def test_browser_cid_is_scoped_to_one_input_and_bad_ids_are_ignored(self):
        self.run_case("""
opt_cid='123';events['file-loaded']();eq(#calls,1)
hooks.on_unload();media_path='local-video.mkv';events['file-loaded']();eq(#calls,1)
media_path='https://other.example/video';events['file-loaded']();eq(#calls,1)
Danmaku_process('../456');Danmaku_process('456?x');Danmaku_process('000');eq(#calls,1)
opt_cid='456';events['file-loaded']();eq(#calls,2)
callback(true,{status=0,stdout='KitDanmaku/1 0 0 0 0 0 0'})
eq(messages[#messages],'无可用弹幕');eq(active,nil)
""")

    def test_complete_lua_syntax(self):
        self.lua.check_syntax(DANMAKU)
        self.lua.check_syntax(DANMAKU.parent / 'ass-track.lua')


class ThumbnailFeedback(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.source = THUMBFAST.read_text(encoding='utf-8')
        cls.callback = fragment(cls.source, '    subprocess(args, true,', '\nend\n\nlocal function run(command)')

    def run_startup_failure(self, body, *, ready, frontend_path='nil'):
        prelude = '''
local options={mpv_path='mpv'}
local properties={['current-vo']='gpu-next'}
local spawn_waiting,spawn_working=true,false
local os_name,frontend_path='windows',%s
local called,commands,messages=nil,{},{}
local mp={get_property_native=function() return %s end,
 osd_message=function(text,duration) messages[#messages+1]={text,duration} end,
 commandv=function(...) commands[#commands+1]={...} end,
 msg={error=function() end}}
local function subprocess(_,_,cb) called=cb end
''' % (frontend_path, 'true' if ready else 'false')
        client = 'local feedback_client = ' + feedback_module() + '.new(mp)\n'
        self.lua.execute(prelude + client + self.callback + '\ncalled(false,{status=1})\n' + body,
                         'thumbnail/startup-failure')

    def test_windows_compatibility_messages_keep_failure_context(self):
        self.run_startup_failure('''
assert(#messages==0)
assert(#commands==3)
assert(commands[1][2]=='feedback_osd' and commands[1][5]=='4')
for i=2,3 do
 assert(commands[i][4]=='缩略图启动失败\\n请检查进度预览程序路径')
 assert(commands[i][5]==4000 and commands[i][6]==20)
end
''', ready=True)

    def test_startup_failure_routes_safe_text_and_preserves_fallback(self):
        self.run_startup_failure('''
assert(#messages==1 and #commands==0)
assert(messages[1][1]=='缩略图启动失败\\n请检查进度预览程序路径' and messages[1][2]==4)
''', ready=False, frontend_path="'fixture.exe'")
        self.lua.check_syntax(THUMBFAST)
        self.assertNotIn('thumbfast: ERROR!', self.source)


@unittest.skipUnless(os.name == 'nt', 'Windows PowerShell helper checks')
class CaptureHelperReasons(unittest.TestCase):
    powershell = str(Path(os.environ.get('SystemRoot', 'C:/Windows')) / 'System32/WindowsPowerShell/v1.0/powershell.exe')

    def test_reason_mapping_uses_fixed_codes(self):
        source_path = str(HELPER).replace("'", "''")
        script = r'''
$errors=$null; $tokens=$null
$ast=[Management.Automation.Language.Parser]::ParseFile('__SOURCE__',[ref]$tokens,[ref]$errors)
if($errors.Count){throw ($errors | Out-String)}
$fn=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-CaptureFailureReason'},$true)
if(-not $fn){throw 'Missing reason mapper'}
. ([ScriptBlock]::Create($fn.Extent.Text))
$items=@(@('cancelled','mp4'),@('ffmpeg-missing','ffmpeg'),@('missing','clipboard'),@('range','clip-input'),@('path-setting','input'),@('private URL','webp'),@('private path','commit'),@('test','clipboard'),@('test','staging'),@('secret','unknown'))
$results=@(foreach($item in $items){
  $errorRecord=New-Object Management.Automation.ErrorRecord ([Exception]::new($item[0])),'test',([Management.Automation.ErrorCategory]::NotSpecified),$null
  Get-CaptureFailureReason $errorRecord $item[1]
})
$denied=New-Object Management.Automation.ErrorRecord ([UnauthorizedAccessException]::new('private path')),'test',([Management.Automation.ErrorCategory]::NotSpecified),$null
$results+=Get-CaptureFailureReason $denied 'commit'
$results | ConvertTo-Json -Compress
'''.replace('__SOURCE__', source_path)
        result = subprocess.run([self.powershell, '-NoProfile', '-Command', script], capture_output=True, text=True, timeout=20)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout), ['cancelled','ffmpeg-missing','file-missing','invalid-range','invalid-path','encode-webp','save','clipboard','temporary-file','worker','access-denied'])

    def test_real_helper_failure_json_and_rollback_without_clipboard(self):
        with tempfile.TemporaryDirectory() as temporary:
            sandbox=Path(temporary)
            png=Path(tempfile.gettempdir()) / ('mpvnet-capture-%d-%d.png' % (os.getpid(), time.time_ns()))
            png.write_bytes(b'fixture: image parsing is bypassed by injected failure')
            self.addCleanup(lambda: png.unlink(missing_ok=True))
            payload={'action':'screenshot','title':'https://example.test/video?token=secret','temp_png':str(png)}
            result=subprocess.run([self.powershell,'-NoProfile','-ExecutionPolicy','Bypass','-File',str(HELPER),'-NoClipboard','-TestOutputRoot',str(sandbox/'output'),'-TestFailPhase','clipboard'],input=json.dumps(payload),capture_output=True,encoding='utf-8-sig',timeout=20)
            self.assertEqual(result.returncode,1,result.stderr)
            report=json.loads(result.stdout)
            self.assertFalse(report['ok'])
            self.assertEqual(report['phase'],'clipboard')
            self.assertEqual(report['reason'],'clipboard')
            self.assertNotIn('secret',result.stdout)
            self.assertNotIn('example.test',result.stdout)
            self.assertFalse(any(p.is_file() for p in sandbox.rglob('*')))
            self.assertFalse(png.exists())


if __name__ == '__main__':
    unittest.main()
