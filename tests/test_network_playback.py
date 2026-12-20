"""Offline playback hooks, queue identity, buffering recovery and broadcast status."""
import json
from pathlib import Path
import unittest

from lua_runtime import load_lua51
from support.lua_source import playback_hooks, playback_host

ROOT = Path(__file__).resolve().parents[1]


class NetworkPlayback(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.config = json.dumps((ROOT / 'config').as_posix(), ensure_ascii=False)
        cls.opening = (ROOT / 'tests/lua/network_open.lua').read_text(encoding='utf-8')
        module = json.dumps((ROOT / 'config/script-modules/ytdl-result.lua').as_posix(), ensure_ascii=False)
        cls.ytdl = 'local ytdl_result = dofile(' + module + ')\n'

    def run_controller(self, case):
        self.lua.execute('local h = ' + playback_host() + '\n' + case, 'playback/controller')

    def test_controller_runs_new_hooks_in_order_and_waits_for_continuations(self):
        self.run_controller('''
local trace, held = {}, nil
local function record(label)
    return function() trace[#trace+1] = label end
end
local add = h.mp.add_hook
add('on_load', 8, record('eight'))
add('on_before_start_file', 70, record('before'))
add('on_load', 6, function(hook)
    trace[#trace+1] = 'six'
    add('on_load', 1, record('next load'))
    hook:defer()
    held = hook
end)
add('on_load', 6, record('peer'))
add('on_load', -1, record('first'))
add('on_preloaded', 99, record('preloaded'))
h.mp.register_event('file-loaded', record('loaded'))
add('on_unload', 51, record('unload'))
h.mp.register_event('end-file', record('end'))
add('on_after_end_file', 12, record('after'))
h.start(17, 'clip.wav')
assert(table.concat(trace, ',') == 'before,first,six')
assert(not pcall(h.loaded))
held:cont()
assert(table.concat(trace, ',') == 'before,first,six,peer,eight')
assert(not pcall(function() held:cont() end))
h.loaded()
h.finish('stop')
assert(table.concat(trace, ',') == 'before,first,six,peer,eight,preloaded,loaded,unload,end,after')
''')

    def test_deferred_phases_cannot_be_overtaken_by_a_later_load_or_end(self):
        self.run_controller('''
local held, events = nil, {}
local function hold(token)
    token:defer()
    held = token
end
for _, stage in ipairs({'on_preloaded','on_unload','on_after_end_file'}) do
    h.mp.add_hook(stage, 12, hold)
end
h.mp.register_event('file-loaded', function() events[#events+1] = 'loaded' end)
h.mp.register_event('end-file', function() events[#events+1] = 'ended' end)
h.start(17,'a'); h.loaded()
assert(#events == 0 and not pcall(h.finish, 'stop'))
held:cont()
h.finish('stop')
assert(table.concat(events) == 'loaded' and not pcall(h.start, 18, 'b'))
held:cont()
assert(table.concat(events) == 'loadedended' and not pcall(h.start, 18, 'b'))
held:cont()
h.start(18,'b')
''')

    def test_deferred_redirect_precedes_queue_preparation(self):
        self.check_share_link('''
local key = 'user-data/mpvnet/web-queue-source'
open(short..'?p=3', true, {['playlist-count']=1, ['playlist/0/id']=42})
assert(pending and props[key]==nil)
finish(page..'?p=2')
assert(props[key].id==42 and props[key].part==3 and props[key].content_id=='BV1Qgyfz1ERa')
''')

    def test_explicit_reload_only_restores_marks_to_its_own_entry(self):
        self.run_controller('''
local p, key = h.props, h.bindings
local function mark()
    p['time-pos'] = 7
    key['save-mark']()
    p['ab-loop-a'], p['ab-loop-b'], p['ab-loop-count'] = 0, 19, '2'
end
local function unmarked()
    assert(p['ab-loop-a']=='no' and p['ab-loop-b']=='no', 'A/B leaked across entries')
    key['jump-mark']()
    assert(h.messages[#h.messages]=='尚无播放标记')
end
h.start(17, 'same.mp4'); h.loaded(); mark()
p.pause=true; key.reload()
assert(not p.pause)
h.finish('stop'); h.start(17, 'same.mp4'); h.loaded()
assert(p['ab-loop-a']==0 and p['ab-loop-b']==19 and p['ab-loop-count']=='2')
key['jump-mark']()
local cmd=h.commands[#h.commands]
assert(cmd[1]=='seek' and cmd[2]==7 and cmd[3]=='absolute+exact')
-- Ordinary repeat of the same queue slot does not inherit a consumed request.
h.finish('stop'); h.start(17, 'same.mp4'); h.loaded(); unmarked()
mark(); key.reload(); h.finish('stop')
h.start(29, 'same.mp4'); p.pause=true; h.loaded()
unmarked(); assert(p.pause)
''')

    def test_interrupted_reload_does_not_unpause_another_load(self):
        self.run_controller('''
local p = h.props
h.start(17, 'first.mp4'); h.loaded()
h.bindings.reload(); h.finish('stop')
h.start(29, 'second.mp4'); p.pause=true; h.loaded()
assert(p.pause, 'another entry must keep its pause state')
h.bindings.reload(); h.finish('stop')
h.start(29, 'second.mp4'); h.change('pause', true); h.loaded()
assert(p.pause, 'the latest user pause wins')
''')

    def test_reload_intent_expires_before_a_later_open(self):
        for interruption in ("h.change('idle-active',true)", "h.start(17,'a'); h.finish('stop')",
                             "h.start(17,'a'); h.finish('error')", "h.start(22,'b'); h.finish('stop')"):
            with self.subTest(interruption=interruption):
                self.run_controller('''
local p=h.props
h.start(17,'a'); h.loaded()
p['ab-loop-a']=2
h.bindings.reload(); h.finish('stop')
''' + interruption + '''
h.start(17,'a'); p.pause=true; h.loaded()
assert(p.pause and p['ab-loop-a']=='no')
''')

    def test_rejected_reload_keeps_pause_and_has_no_late_effect(self):
        self.run_controller('''
local p=h.props
h.start(17,'a'); h.loaded()
p.reject=true; p.pause=true; p['ab-loop-a']=2
h.bindings.reload()
assert(p.pause and p['ab-loop-a']==2)
h.finish('stop'); h.start(17,'a'); h.loaded()
assert(p.pause and p['ab-loop-a']=='no')
''')

    def test_reload_does_not_replace_an_in_progress_queue_change(self):
        for change in ("p['playlist-pos']=1", "p['playlist/0/id']=29",
                       "p['playlist-playing-pos']=-1"):
            with self.subTest(change=change):
                self.run_controller('''
local p = h.props
h.start(17, 'a'); h.loaded()
p['playlist-count'], p['playlist/1/id'], p['playlist/1/filename'] = 2, 29, 'b'
p.pause=true
''' + change + '''
local count = #h.commands
h.bindings.reload()
assert(p.pause and #h.commands == count)
''')

    def test_idle_retry_can_still_open_a_surviving_entry(self):
        self.check_idle_retry("h.change('idle-active',true)", '', 12)

    def test_idle_retry_distinguishes_a_late_notification_from_a_real_stop(self):
        self.check_idle_retry("p['idle-active']=true", """
-- The core accepted the retry before Lua received the previous idle notification.
p['playlist-pos'],p['idle-active']=0,false
h.notify('idle-active', true)
""", 12)
        self.check_idle_retry("h.change('idle-active',true)", "h.change('idle-active',true)", None)

    def check_idle_retry(self, before_retry, after_retry, expected):
        self.run_controller('''
local p = h.props
local url='https://media.test/clip.mp4'
h.start(17,url); h.loaded()
p['demuxer-via-network'],p.seekable,p['rebase-start-time']=true,true,true
p['end'],p.length,p.frames,p['play-direction']='none','none','all','forward'
p['time-pos'],p.duration=12,90
h.finish('error')
p.path=nil; p.pause=true; p.playlist={{id=17}}
p['playlist-playing-pos'],p['playlist-pos']=-1,-1
''' + before_retry + '''
h.bindings.reload()
local cmd = h.commands[#h.commands]
assert(cmd[1]=='playlist-play-index' and cmd[2]==0 and not p.pause)
''' + after_retry + '''
h.start(17,url); h.hook('on_preloaded')
assert(tonumber(p['file-local-options/start'])==''' + ('nil' if expected is None else str(expected)) + ''')
''')

    def test_reload_rechecks_the_playing_entry_when_loading_completes(self):
        for changed in ("p.path='new'", "p['playlist/0/id']=35", "p['playlist-pos']=1",
                        "p['playlist-playing-pos']=-1"):
            with self.subTest(changed=changed):
                self.run_controller('''
local p=h.props
h.start(17,'a'); h.loaded()
p['ab-loop-a']=2
h.bindings.reload(); h.finish('stop'); h.start(17,'a')
''' + changed + '''
h.loaded()
assert(p['ab-loop-a']=='no')
''')

    def test_cancelled_network_reload_cannot_resume_after_idle(self):
        self.run_controller('''
local p=h.props
local url='https://media.test/video.mp4'
h.start(17,url); h.loaded()
p['demuxer-via-network'],p.seekable,p['rebase-start-time']=true,true,true
p['end'],p.length,p.frames,p['play-direction']='none','none','all','forward'
p['time-pos'],p.duration,p['eof-reached']=12,90,true
h.bindings.reload(); h.finish('stop')
-- An active reload was cancelled, even if idle is already over by delivery.
h.notify('idle-active',true)
h.start(17,url); h.hook('on_preloaded')
assert(not p['file-local-options/start'])
''')

    def test_controller_keeps_the_public_url_while_opening_one_playlist_video(self):
        self.run_controller('''
local p = h.props
local original='https://www.youtube.com/watch?v=YE7VzlLtp-4&list=PLabc&index=4&t=12'
p['options/ytdl']=true
p['file-local-options/ytdl-raw-options']={proxy=''}
h.start(17,original)
local source=p['user-data/mpvnet/web-queue-source']
assert(source.id==17 and source.content_id=='YE7VzlLtp-4' and source.index==4)
assert(p.path==original and p['playlist/0/filename']==original)
assert(p['stream-open-filename']=='https://www.youtube.com/watch?v=YE7VzlLtp-4&t=12')
h.loaded()
assert(p['user-data/mpvnet/web-resume-available'])
h.finish('stop')
h.start(18, 'local.mp4'); h.loaded()
assert(not p['user-data/mpvnet/web-queue-source'] and not p['user-data/mpvnet/web-resume-available'])
''')

    def test_controller_checks_the_extracted_part_before_overriding_a_share_time(self):
        for part in (3, 4):
            with self.subTest(extracted_part=part):
                self.run_controller('''
local p = h.props
local bv='BV14J4114768'
local page='https://www.bilibili.com/video/'..bv..'/?p=3&t=8'
local data={extractor_key='BiliBili',id=bv..'_p3'}
package.loaded['mp.utils'].parse_json=function() return data end
p['user-data/mpv/ytdl/json-subprocess-result/stdout']='fixture'
p['options/ytdl'],p.seekable,p['demuxer-via-network'],p['rebase-start-time']=true,true,true,true
p['end'],p.length,p.frames,p['play-direction']='none','none','all','forward'
h.start(17,page); h.loaded()
assert(p['file-local-options/start']=='8' and p['user-data/mpvnet/web-queue-source'].part==3)
p['time-pos'],p.duration,p['eof-reached']=35,90,true
h.bindings.reload(); h.finish('stop')
p['file-local-options/start'],p['eof-reached']=nil,false
data.id=bv..'_p'..''' + str(part) + '''
h.start(17,page); h.hook('on_preloaded')
local expected=data.id==bv..'_p3' and 35 or 8
assert(tonumber(p['file-local-options/start'])==expected)
if expected==8 then assert(h.messages[#h.messages]=='未能确认原分 P，沿用网页起点') end
''')

    def check_event(self, event, expected):
        expected_message = 'nil' if expected is None else json.dumps(expected, ensure_ascii=False)
        self.run_controller(f'''
local p, key = h.props, h.bindings
h.start(1, 'local.mp4')
p.speed, p.pause, p['current-tracks/video'] = 1.25, false, true
key.space({{event='down'}})
h.timers[#h.timers].fire()
assert(p.speed==2)
key['frame-forward']({{event='down'}})
local count = #h.messages
h.emit('end-file', {event})
assert(p.speed==1.25 and not p.pause)
local sent = #h.commands
key['frame-forward']({{event='repeat'}})
assert(#h.commands==sent+1 and h.commands[#h.commands][1]=='frame-step')
local expected = {expected_message}
if expected then
    assert(#h.messages==count+1 and h.messages[#h.messages]==expected and h.duration()==4)
else
    assert(#h.messages==count)
end
''')

    def test_error_feedback_is_actionable_without_echoing_backend_data(self):
        self.check_event("{reason='error',error='unrecognized file format'}",
                         '不支持此格式\n请换一个文件')
        self.check_event("{reason='error',file_error='unrecognized file format'}",
                         '不支持此格式\n请换一个文件')
        self.check_event("{reason='error',error='https://private.test/video?token=secret'}",
                         '播放失败\n请检查文件或网址')

    def test_normal_stop_eof_and_quit_remain_silent(self):
        for reason in ('stop', 'eof', 'quit', 'redirect'):
            with self.subTest(reason=reason):
                self.check_event("{reason='%s'}" % reason, None)

    def test_browser_guide_needs_a_complete_site_selection(self):
        self.run_controller('''
local open, launched, pointer = h.bindings['browser-guide'], {}, nil
local root, rev = '~~/kit-tools/browser', string.rep('a', 64)
local files = {}
local function pair(directory)
    files[directory..'/guide.html'] = {is_file=true}
    files[directory..'/external-player.user.js'] = {is_file=true}
end
h.mp.command_native=function(args) assert(args[1]=='expand-path');return args[2] end
h.mp.commandv=function(_, target, action, path)
    assert(target=='mpvnet' and action=='shell-execute')
    launched[#launched+1]=path
end
package.loaded['mp.utils'].file_info=function(p) return files[p] end
io.open=function(path)
    assert(path==root..'/selected.txt')
    if pointer then return {read=function() return pointer end,close=function() end} end
end
pair('~~/browser')
open();assert(launched[1]=='~~/browser/guide.html')
files[root]={is_dir=true}
open();pointer='invalid';open()
pointer=rev;pair(root..'/'..rev)
open();assert(launched[2]==root..'/'..rev..'/guide.html')
files[root..'/'..rev..'/external-player.user.js']=nil
open();assert(#h.messages==3 and h.duration()==4 and #launched==2)
''')

    def test_web_resume_requires_matching_extracted_bilibili_part(self):
        self.check_share_link('''
local data
utils.parse_json=function() return data end
local function resume_source(url)
    if url then props.path=url end
    props['user-data/mpv/ytdl/json-subprocess-result/stdout']='input'
    return origin.resume_source('page')
end
local bv = 'BV14J4114768'
local page = 'https://www.bilibili.com/video/'..bv..'/'
local url=page..'?p=3&t=8'
data= {extractor_key='BiliBili', id=bv..'_p3'}
assert(resume_source(url)==bv..'_p3')
data.id=bv..'_p4'; assert(not resume_source(url))
url=page; data.id=bv; assert(resume_source(url)==bv..'_p1')
data._type='playlist'; data.entries={}; assert(not resume_source(url))
data._type='video'; data.entries=nil; assert(resume_source(url)==bv..'_p1')
data.is_live=true; assert(not resume_source(url)); data.is_live=false
url='https://stream.bilivideo.com/media'; assert(not resume_source(url))
url='https://www.bilibili.com/bangumi/play/ep1'; assert(not resume_source(url))
open(short,true);finish(page..'?p=3');data.id=bv..'_p3'
assert(resume_source()==bv..'_p3')
url='https://www.bilibili.com/video/av12345/?p=3'
open(url,true)
data._old_archive_ids={'bilibili 12345_part3'};assert(resume_source(url)==bv..'_p3')
data._old_archive_ids={'bilibili 12345_part4'};assert(not resume_source(url))
data.extractor_key='Generic'; assert(not resume_source(url))
data=nil; assert(not resume_source(url))
''')

    def test_network_resume_respects_play_ranges_and_queue_identity(self):
        module = (ROOT / 'config/script-modules/network-resume.lua').as_posix()
        self.lua.execute('local resume = dofile(' + json.dumps(module) + ')\n' + '''
local url = 'http://example.test/v.mp4'
local props = {path=url, ['playlist/0/id']=1, ['playlist/0/filename']=url,
    ['playlist-pos']=0, ['playlist-playing-pos']=0, ['playlist-count']=1,
    ['time-pos']=12, duration=60, ['eof-reached']=true, seekable=true,
    ['demuxer-via-network']=true, ['rebase-start-time']=true,
    ['end']='none', length='none', frames='all', ['play-direction']='forward'}
local hooks, events, observers = {}, {}, {}
local function get(k, default) if props[k] ~= nil then return props[k] end; return default end
local mp = {get_property=get, get_property_native=get, get_property_number=get, get_property_bool=get,
    set_property=function(k,v) props[k]=v end,
    add_hook=function(k,_,fn) hooks[k]=fn end, register_event=function(k,fn) events[k]=fn end,
    observe_property=function(k,_,fn) observers[k]=fn end}
local hints = 0
local identity, changed = true, 0
local control = resume.new(mp,function() return identity end,function() hints=hints+1 end,
    function() changed=changed+1 end,function() return false end)
for k,v in pairs({['end']='15',length='4',frames='30',['play-direction']='backward',
        seekable=false,['demuxer-via-network']=false,['rebase-start-time']=false,['time-pos']=59.9}) do
    local original=props[k]; props[k]=v
    observers['eof-reached'](nil,true)
    assert(not control.prepare_reload(), k)
    props[k]=original
end
assert(hints==0)
observers['eof-reached'](nil,true)
assert(hints==1 and control.prepare_reload()==0 and control.prepare_reload()==false)
events['start-file']({playlist_entry_id=1})
-- A replacement with the identical URL is still a different queue entry.
props['playlist/0/id']=2
hooks.on_preloaded()
assert(not props['file-local-options/start'])
events['start-file']({playlist_entry_id=2})
props['eof-reached']=false
assert(not control.prepare_reload())
-- A stop or explicit switch must not leave an idle restart point.
hooks.on_unload()
assert(not control.ended({reason='stop',playlist_entry_id=2}))
props['idle-active']=true
assert(not control.prepare_reload())
-- A fresh extraction of the same queue entry must resolve the original part.
props['idle-active']=false; props['eof-reached']=true
identity='BV14J4114768_p3'
assert(control.prepare_reload()==0)
events['start-file']({playlist_entry_id=2})
props['file-local-options/start']='8'
-- Online track selection can reopen the same entry before the recovered stream plays.
control.ended({reason='stop',playlist_entry_id=2})
events['start-file']({playlist_entry_id=2})
hooks.on_preloaded()
assert(tonumber(props['file-local-options/start'])==12, 'lost position while applying online tracks')
-- Its single fallback to the default format must also retain the resume point.
control.ended({reason='error',playlist_entry_id=2})
events['start-file']({playlist_entry_id=2})
props['file-local-options/start']='8'
hooks.on_preloaded()
assert(tonumber(props['file-local-options/start'])==12, 'lost position during format fallback')
-- If the user stops instead, a later open from idle must use its own start.
control.ended({reason='stop',playlist_entry_id=2})
observers['idle-active'](nil,true)
events['start-file']({playlist_entry_id=2})
props['file-local-options/start']='8'
hooks.on_preloaded()
assert(props['file-local-options/start']=='8')
assert(control.prepare_reload()==0)
events['start-file']({playlist_entry_id=2})
identity='BV14J4114768_p4'
hooks.on_preloaded()
assert(props['file-local-options/start']=='8' and changed==1)
''', 'playback/network-resume')

    def test_idle_reload_rejoins_only_the_same_live_entry_without_seeking(self):
        module = json.dumps((ROOT / 'config/script-modules/network-resume.lua').as_posix())
        self.lua.execute('local resume=dofile(' + module + ')\n' + '''
local hooks,events,observers={},{},{}
local url='https://live.bilibili.com/19'
local props={['playlist/0/id']=7,['playlist/0/filename']=url,['playlist-count']=1,playlist={{id=7}}}
local function get(k,d) if props[k]~=nil then return props[k] end;return d end
local mp={get_property=get,get_property_native=get,get_property_number=get,get_property_bool=get,
    set_property=function() error('live reload must not set a start time') end,
    add_hook=function(k,_,f) hooks[k]=f end,register_event=function(k,f) events[k]=f end,
    observe_property=function(k,_,f) observers[k]=f end}
local playing=false
local ctl=resume.new(mp,function() return nil end,function() error('live has no position hint') end,
    function() error('unexpected VOD identity check') end,function() return playing end)
local function active()
    events['start-file']({playlist_entry_id=7})
    props.path=url;props['idle-active']=false;props['playlist-pos']=0;props['playlist-playing-pos']=0
    playing=true
end
local function unload(reason)
    hooks.on_unload();playing=false;props.path=nil
    props['idle-active']=true;props['playlist-pos']=-1;props['playlist-playing-pos']=-1
    return ctl.ended({reason=reason,playlist_entry_id=7})
end
-- Network failure that unloads the media directly.
active();local pos,live=unload('error');assert(not pos and live and ctl.prepare_reload()==0)
-- The replacement open itself fails. Repeated explicit retries keep the target.
events['start-file']({playlist_entry_id=7});pos,live=unload('error')
assert(not pos and live and ctl.prepare_reload()==0 and ctl.prepare_reload()==false)
active();hooks.on_preloaded();events['playback-restart']()
-- Explicit retry from an active or frozen frame, before transport has recovered.
assert(ctl.prepare_reload()==0);unload('stop');events['start-file']({playlist_entry_id=7})
pos,live=unload('error');assert(not pos and live)
-- The same URL in a replacement entry must not be reopened.
props['playlist/0/id']=8;props.playlist={{id=8}};assert(not ctl.prepare_reload())
props['playlist/0/id']=7;props.playlist={{id=7}}
active();unload('stop');assert(not ctl.prepare_reload())
active();unload('eof');props['playlist/0/filename']='other.mp4';assert(not ctl.prepare_reload())
props['playlist/0/filename']=url;props['playlist-count']=2
active();unload('error') -- A surviving idle item need not be the last one.
props.playlist={{id=8},{id=7}};props['playlist/0/id']=8;props['playlist/1/id']=7;props['playlist/1/filename']=url
assert(ctl.prepare_reload()==1)
events['start-file']({playlist_entry_id=8});assert(not ctl.prepare_reload())
''','playback/idle-live-reload')

    def test_live_room_status_belongs_to_the_current_playback(self):
        modules = ROOT / 'config/script-modules'
        module = json.dumps((modules / 'live-playback.lua').as_posix())
        provider = json.dumps((modules / 'bilibili-live.lua').as_posix())
        self.lua.execute(self.ytdl + 'local bili_path = ' + provider + '\nlocal live = dofile(' + module + ')\n' + r'''
local events, hooks, pending, props, notices = {}, {}, {}, {}, {}
os.getenv=function(k) if k=='SystemRoot' then return 'C:/Windows' end end
local mp = {
    command_native=function() return bili_path end,
    register_event=function(k, f) events[k]=f end,
    add_hook=function(k, _, f) hooks[k]=f end,
    observe_property=function(k, _, f) events[k]=f end,
    get_property=function(k, fallback) return props[k] or fallback end,
    get_property_bool=function(k) return props[k] end,
    get_property_number=function(k, fallback) return props[k] or fallback end,
    get_property_native=function(k) return props[k] end,
    command_native_async=function(cmd, done)
        assert(not cmd.playback_only and cmd.args[#cmd.args]:match('id=19$'))
        pending[#pending+1]={done=done}
        return #pending
    end,
    abort_async_command=function(id) pending[id].cancelled=true end,
}
local utils={join_path=function(a,b) return a..'/'..b end, parse_json=function(v) return v end}
local room=live.new(mp, utils, {show=function(text) notices[#notices+1]=text end}, ytdl_result)
local key='user-data/mpv/ytdl/json-subprocess-result/'
local function open()
    events['start-file']()
    room.open('19')
    props={['end']='none',length='none',frames='all'}
end
local function error_with(status, text)
    open(); props[key..'status']=status; props[key..'stderr']=text
    hooks.on_unload(); room.finish('error')
    return notices[#notices]
end
local offline='ERROR: [BiliLive] 19: Streamer is not live'
assert(error_with(1,'WARNING: transient\r\n'..offline..'\r\n')=='直播间当前未开播')
assert(error_with(1,offline:gsub('19','18')):match('^暂时无法打开直播间'))
assert(error_with(0,offline):match('^暂时无法打开直播间'))
assert(error_with(1,'timeout'):match('^暂时无法打开直播间') and #pending==0)
local function result(i,id,live)
    pending[i].done(true,{status=0,stdout={code=0,data={room_id=id,live_status=live}}})
end
open(); room.loaded(); events['eof-reached'](nil,true); room.finish('eof')
assert(#pending==1)
result(1,19,0); assert(notices[#notices]=='直播已结束')
open(); room.loaded(); room.finish('error')
result(2,19,1); assert(notices[#notices]:match('^直播连接中断'))
open(); room.loaded(); room.finish('eof')
result(3,20,0); assert(notices[#notices]:match('^直播连接中断'))
open(); room.loaded(); events['eof-reached'](nil,true)
events['playback-restart'](); assert(pending[4].cancelled)
events['eof-reached'](nil,true)
local before=#notices
result(4,19,0); assert(#notices==before)
room.finish('stop'); assert(pending[5].cancelled)
open(); result(5,19,0); assert(#notices==before)
props['end']='15'; room.loaded(); events['eof-reached'](nil,true);room.finish('eof')
assert(#pending==5 and #notices==before)
''', 'playback/live-room')

    def test_youtube_end_query_is_bound_to_the_playing_broadcast(self):
        modules = ROOT / 'config/script-modules'
        fixture = self.ytdl + '\n'.join(
            'local ' + name + ' = ' + json.dumps((modules / file).as_posix())
            for name, file in [('live_path', 'live-playback.lua'), ('bili_path', 'bilibili-live.lua'),
                               ('catalog_path', 'youtube-catalog.lua')])
        self.lua.execute(fixture + r'''
local events, requests, timers = {}, {}, {}
local visible, ready, fallback = '', true, nil
local id = 'rFZHOHl-L8A'
local meta, last, proxy = {}, {}, 'http://127.0.0.1:1234'
local mp = {
    command_native=function() return bili_path end,
    register_event=function(k,f) events[k]=f end, add_hook=function() end,
    observe_property=function(k,_,f) events[k]=f end,
    get_property=function(k) return k=='frames' and 'all' or 'none' end,
    get_property_bool=function() return false end,
    set_property_native=function(k, v) assert(k=='user-data/mpvnet/feedback/live'); visible=v end,
    get_property_native=function(k)
        if k=='user-data/mpv/ytdl/json-subprocess-result/stdout' then return 'fixture' end
        if k=='user-data/mpv/ytdl/path' then return 'fixture/yt-dlp.exe' end
        if k=='file-local-options/ytdl-raw-options' then return {proxy=proxy} end
    end,
    command_native_async=function(cmd,done)
        last={cmd=cmd,done=done}; requests[#requests+1]=last; return #requests
    end,
    abort_async_command=function(handle) requests[handle].cancelled=true end,
    add_timeout=function(n,fn)
        assert(n==12);local timer={kill=function(self) self.killed=true end,fire=fn}
        timers[#timers+1]=timer;return timer
    end,
}
local catalog=dofile(catalog_path)
local room=dofile(live_path).new(mp,{parse_json=function() return meta end},
    {is_ready=function() return ready end,show=function(text) assert(not ready);fallback=text end},ytdl_result)
local function open(status,video)
    events['start-file'](); room.open(nil)
    meta={extractor_key='Youtube',id=video or id,live_status=status}
    return room.loaded(id,catalog)
end
local function stop_stream()
    events['eof-reached'](nil,true);room.finish('eof')
end
for _,status in ipairs({'was_live','not_live','post_live','is_upcoming'}) do
    assert(not open(status)); stop_stream()
end
assert(not open('is_live','another_id_'));stop_stream()
assert(#requests==0 and visible=='')
assert(open('is_live')); room.finish('stop');assert(#requests==0)
assert(open('is_live'))
proxy='http://127.0.0.1:4321'
stop_stream();assert(#requests==1 and not last.cmd.playback_only and visible=='正在确认直播状态…')
local args=last.cmd.args
assert(args[1]=='fixture/yt-dlp.exe' and args[#args]=='https://www.youtube.com/watch?v='..id)
assert(args[#args-2]=='http://127.0.0.1:1234')
last.done(true,{status=0,stdout=id..' is_live\r\n'})
assert(visible=='直播连接中断\n可重新打开直播链接' and timers[1].killed)
events['playback-restart'](); assert(visible=='')
for _,status in ipairs({'post_live','was_live'}) do
    open('is_live');room.finish('error');last.done(true,{status=0,stdout=id..' '..status..'\n'})
    assert(visible=='直播已结束')
    room.finish('stop'); assert(visible=='')
end
open('is_live');stop_stream();last.done(true,{status=0,stdout='other_video was_live\n'})
assert(visible:match('^暂时无法确认直播状态'))
open('is_live');assert(visible=='');stop_stream();local old=last
events['playback-restart']();assert(old.cancelled and visible=='')
old.done(true,{status=0,stdout=id..' was_live\n'});assert(visible=='')
stop_stream();local timed_out=last;timers[#timers].fire()
assert(timed_out.cancelled and visible:match('^暂时无法确认直播状态'))
timed_out.done(true,{status=0,stdout=id..' was_live\n'});assert(visible:match('^暂时无法确认直播状态'))
open('is_live');stop_stream();local ended=last;events['start-file']()
ended.done(true,{status=0,stdout=id..' was_live\n'});assert(ended.cancelled and visible=='')
open('is_live');stop_stream();last.done(true,{status=0,stdout=id..' was_live\n'})
assert(visible=='直播已结束');events.shutdown();assert(visible=='')
ready=false;open('is_live');stop_stream();last.done(true,{status=0,stdout=id..' was_live\n'})
assert(visible=='直播已结束' and fallback==visible)
''', 'playback/youtube-end')

    def check_share_link(self, cases):
        self.lua.execute(f'local root, hooks = {self.config}, {playback_hooks()}\n' + self.opening + cases, 'playback/share-link')

    def test_catalog_hook_preserves_explicit_playlists_and_expands_standalone_pages(self):
        self.check_share_link('''
local key = 'user-data/mpvnet/web-queue-source'
local function classify(url, list_path)
    open(url, true, {path=url, ['playlist-count']=1, ['playlist/0/id']=15,
        ['playlist/0/playlist-path']=list_path, ['file-local-options/ytdl-raw-options']={proxy=''}})
    return props[key]
end
local video = 'YE7VzlLtp-4'
local watch = 'https://www.youtube.com/watch?v='..video..'&list=PLtest&t=42'
local entry = classify(watch)
assert(entry.provider=='youtube' and entry.content_id==video and entry.playlist_id=='PLtest' and entry.id==15)
assert(props[stream]=='https://www.youtube.com/watch?v='..video..'&t=42')
assert(not classify(watch,'explicit-list') and props[stream]=='https://www.youtube.com/watch?v='..video..'&t=42')
entry=classify(page..'?p=3&t=90')
assert(entry.provider=='bilibili' and entry.id==15 and entry.part==3 and props[start]=='90')
entry=classify('https://www.bilibili.com/zh-Hant/video/av12345/?p=2&t=12')
assert(entry.provider=='bilibili' and entry.content_id=='av12345' and entry.part==2 and props[start]=='12')
assert(not classify(episode,'explicit-list') and not classify(season))
assert(not classify('https://www.youtube.com/live/'..video))
''')

    def test_bilibili_localized_paths_are_normalized_only_for_extraction(self):
        self.check_share_link('''
for _,prefix in ipairs({'zh-Hans', 'zh-Hant'}) do
    local root = 'https://www.bilibili.com/'
    for _,route in ipairs({'video/BV14J4114768/', 'video/av12345', 'bangumi/play/ep12345'}) do
        local suffix = route .. '?p=2&t=3&from=x%2By#section'
        local original = root .. prefix .. '/' .. suffix
        open(original, true, {path=original})
        assert(props.path==original and props[stream]==root..suffix and props[start]=='3')
        open(original, true, {[start]='12'})
        assert(props[stream]==root..suffix and props[start]=='12')
        open(original, false)
        assert(props[stream]==original and not props[start])
    end
end
for _,url in ipairs({
    'https://www.bilibili.com/zh-Hans/read/av12345',
    'https://www.bilibili.com/video/av12345/?next=/zh-Hans/video/av12345',
    'https://other.bilibili.com/zh-Hant/video/av12345',
    'https://www.bilibili.com.example/zh-Hans/video/av12345'
}) do
    open(url, true)
    assert(props[stream]==url)
end
''')

    def test_private_deno_is_a_youtube_default_and_preserves_explicit_runtime_selection(self):
        self.check_share_link("""
local url = 'https://www.youtube.com/watch?v=aqz-KE-bpKQ'
local raw = 'file-local-options/ytdl-raw-options'
deno_option = 'deno:D:/Player config/kit-tools/deno/deno.exe'
open(url, true, {[raw]={proxy='',verbose=''}})
assert(props[raw]['js-runtimes'] == deno_option and props[raw].verbose == '')
open(url, true, {[raw]={proxy='', ['js-runtimes']='node'}})
assert(props[raw]['js-runtimes'] == 'node')
open(url, true, {[raw]={proxy='', ['no-js-runtimes']=''}})
assert(props[raw]['js-runtimes'] == nil)
open(page, true, {[raw]={proxy=''}})
assert(props[raw]['js-runtimes'] == nil)
""")

    def test_youtube_uses_the_current_items_proxy_and_preserves_other_extractor_options(self):
        self.check_share_link('''
local http, raw = 'file-local-options/http-proxy', 'file-local-options/ytdl-raw-options'
local url = 'https://youtu.be/YE7VzlLtp-4?t=42'
local full = 'https://www.youtube.com/watch?list=RDabc&v=YE7VzlLtp-4&t=42s'
local live = 'https://www.youtube.com/live/ss12_-AbCdE?si=share'
for _,link in ipairs({url,full,live,'https://m.youtube.com/live/ss12_-AbCdE/#share'}) do
    open(link, true, {[raw]={['sub-langs']='en'}})
    assert(pending.command.playback_only and pending.command.args[#pending.command.args]==link)
    pending.done(true, {status=0, stdout='http://127.0.0.1:5180'})
    assert(pending.stopped and continued==1 and props[http]=='http://127.0.0.1:5180')
    assert(props[raw].proxy==props[http] and props[raw]['sub-langs']=='en' and not props[start])
end
for _,options in ipairs({{[http]='http://custom:8080'}, {[raw]={proxy=''}},
    {['option-info/http-proxy/set-locally']=true}}) do
    open(full, true, options); assert(not pending)
end
for _,other in ipairs({page,'local.mp4','http://192.168.1.2/clip.mp4',
    'https://youtu.be.example/YE7VzlLtp-4','https://www.youtube.com/playlist?list=abc',
    'https://youtube.com/watch?list=abc#?v=YE7VzlLtp-4','https://youtu.be/no-id',
    'https://youtube.com/live/bad','https://youtube.com/live/ss12_-AbCdE/more',
    'https://youtube.com.example/live/ss12_-AbCdE','https://www.youtube.com/@channel/live'}) do
    open(other,true); assert(not pending and not props[http], other)
end
open(full,false); assert(not pending)
''')

    def test_youtube_direct_failed_timed_out_and_stale_proxy_queries_leave_options_alone(self):
        self.check_share_link('''
local url='https://youtube.com/watch?v=YE7VzlLtp-4'
local http, raw='file-local-options/http-proxy', 'file-local-options/ytdl-raw-options'
for _,output in ipairs({'','https://example.test:443','http://user@proxy:80'}) do
    open(url,true); pending.done(true,{status=0,stdout=output})
    assert(continued==1 and not props[http] and not props[raw])
end
open(url,true); pending.timeout(); assert(pending.aborted)
pending.done(false,nil); assert(continued==1 and not props[http])
open(url,true); pending.timeout()
pending.done(true,{status=0,stdout='http://localhost:8080'})
assert(continued==1 and not props[http] and not props[raw])
open(url,true); props[stream]='http://lan/video.mp4'
pending.done(true,{status=0,stdout='http://localhost:8080'})
assert(continued==1 and not props[http] and not props[raw])
''')

    def test_share_time_applies_only_to_an_eligible_page_without_an_explicit_start(self):
        self.check_share_link('''
open(episode..'?t=90', true)
assert(props[start]=='90' and not pending)
open(page..'?p=3&t=4.25', true)
assert(props[start]=='4.25' and not pending)
open(episode..'?t=0', true)
assert(props[start]=='0')
for _,url in ipairs({season..'?t=90', episode, episode..'?t=-3', episode..'#?t=90',
                     'https://other.test/video?t=3'}) do
    open(url, true)
    assert(not props[start] and not pending, url)
end
open(episode..'?t=90', false)
assert(not props[start] and not pending)
open(episode..'?t=90', true, {[start]='12'})
assert(props[start]=='12')
for _,flag in ipairs({'set-locally','set-from-commandline'}) do
    open(episode..'?t=90', true, {['option-info/start/'..flag]=true})
    assert(not props[start], flag)
end
''')

    def test_short_link_resolves_part_and_time_independently(self):
        self.check_share_link('''
local redirect = 'https://www.bilibili.com/zh-Hans/video/BV1Qgyfz1ERa?p=1&t=11&share_tag=test'
open(short..'?p=3&t=42', true)
finish(redirect)
assert(props[stream]==page..'?p=3&t=42' and props[start]=='42')
assert(origin.web_target()==page..'?p=3')

open(short..'?p=3', true)
finish(redirect)
assert(props[stream]==page..'?p=3&t=11' and props[start]=='11')
open(short..'?t=42', true)
finish(redirect)
assert(props[stream]==page..'?p=1&t=42' and props[start]=='42')

open(short..'?t=90', true)
finish(episode..'?t=11')
assert(props[stream]==episode..'?t=90' and props[start]=='90' and origin.web_target()==episode)
open(short, true)
finish(episode..'?t=6.5')
assert(props[start]=='6.5')
open(short..'?t=90', true)
finish(season..'?t=17')
assert(props[stream]==season and not props[start])
''')

    def test_unavailable_or_stale_redirect_keeps_the_current_input_and_start(self):
        self.check_share_link('''
local url = short..'?t=90'
open(url, false)
assert(not pending and not props[start])
open(url, true)
finish('https://other.test/video/BV1Qgyfz1ERa/')
assert(props[stream]==url and not props[start])
open(url, true)
finish(nil)
assert(props[stream]==url and not props[start])

open(url, true)
props[stream] = 'next.mp4'
finish(episode..'?t=11')
assert(props[stream]=='next.mp4' and not props[start])
''')

    def test_late_lookup_cannot_modify_the_next_load_of_the_same_url(self):
        self.check_share_link('''
local youtube='https://youtu.be/YE7VzlLtp-4'
local playlist='https://www.youtube.com/watch?v=YE7VzlLtp-4&list=PLtest&t=42'
local queue='user-data/mpvnet/web-queue-source'
for _,url in ipairs({short, youtube, playlist}) do
    open(url,true)
    local old=pending
    open(url,true,{['playlist-count']=1, ['playlist/0/id']=7})
    old.done(true,{status=0, stdout=url==short and page..'?t=8' or 'http://example.test:3128'})
    assert(props[stream]==url and not props[queue] and not props[start] and not props['file-local-options/http-proxy'])
    assert(not pending.stopped and continued==1)
    end_file()
    pending.done(true,{status=0, stdout=url==short and page..'?t=9' or 'http://example.test:3129'})
    assert(props[stream]==url and not props[start] and not props['file-local-options/http-proxy'])
    assert(continued==2)
end
-- If the second load completes, its own result and list must both survive.
open(playlist,true)
local old = pending
open(playlist,true,{['playlist-count']=1, ['playlist/0/id']=7})
old.done(true,{status=0, stdout='http://example.test:3128'})
pending.done(true,{status=0, stdout='http://example.test:3129'})
assert(continued==2 and props['file-local-options/http-proxy']=='http://example.test:3129')
assert(props[queue].playlist_id=='PLtest' and props[queue].id==7)
''')

    def test_cdn_cid_belongs_to_its_input_not_a_later_queue_entry(self):
        self.check_share_link('''
local season='https://www.bilibili.com/bangumi/play/ss129142'
local cdn='https://v.bilivideo.com/'
local function associated(file,referer,local_cid)
    props={cid='111'}
    hooks.run('on_before_start_file')
    events['start-file']()
    props.path=cdn..file
    props['file-local-options/referrer']=referer
    if local_cid then
        props.cid=local_cid
        props['option-info/script-opts/set-locally']=true
        props['option-info/referrer/set-locally']=true
    end
    origin.capture(false)
    assert(not origin.address(props.path))
    origin.capture(true)
    local page,_,cid=origin.web_target()
    end_file()
    assert(not origin.address(props.path))
    return page,cid
end
local page,cid=associated('a',season);assert(page==season and cid=='111')
assert(not associated('b',season))
page,cid=associated('c',season,'222');assert(page==season and cid=='222')
page,cid=associated('d','https://www.bilibili.com/bangumi/play/ss55')
assert(page=='https://www.bilibili.com/bangumi/play/ss55' and cid==nil)
''')

    def test_network_failure_uses_only_the_failed_entry_and_its_source(self):
        self.run_controller(r'''
local props, messages = h.props, h.messages
local function clear()
    for key in pairs(props) do props[key]=nil end
end
local function load(id, path, referrer, headers)
    clear()
    props['file-local-options/referrer'], props['file-local-options/http-header-fields'] = referrer, headers
    h.start(id,path)
end
local function finish(id, expected, duration)
    local count = #messages
    h.hook('on_unload')
    clear() -- Core properties can disappear before end-file is delivered.
    h.emit('end-file', {reason='error', playlist_entry_id=id, file_error='loading failed'})
    assert(#messages==count+1 and messages[#messages]==expected and h.duration()==(duration or 4), messages[#messages])
end
local page = 'https://www.bilibili.com/video/BV1234567890/'
local cdn = 'https://v.bilivideo.com/'
local webpage = '播放失败\n请回到原网页，再用外部播放器播放'
local direct = '无法播放此网址\n请重新获取媒体直链后打开'
local generic = '播放失败\n请检查文件或网址'
load(1, cdn..'a', nil, {'Referer: '..page}); finish(1, webpage)
load(2, cdn..'b', page); finish(2, direct) -- Stale per-process Referer.
load(3, page); finish(3, webpage)
load(4, 'https://media.test/stream?private=1'); finish(4, direct)
load(5, 'local.mp4'); finish(5, generic)
load(6, cdn..'c', 'https://www.bilibili.com.invalid/video/BV1234567890/')
finish(6, direct)
load(7, page); finish(8, generic)
finish(7, generic) -- No saved hint survives end-file.
load(9, 'https://youtu.be/YE7VzlLtp-4?t=42')
finish(9, '无法播放此 YouTube 视频\n请检查 yt-dlp 和网络代理')
load(16, 'https://www.youtube.com/live/ss12_-AbCdE?si=share')
finish(16, '无法播放此 YouTube 视频\n请检查 yt-dlp 和网络代理')
local offline='暂时无法打开直播间\n请检查网络和 yt-dlp，或打开原网页查看'
local key = 'user-data/mpv/ytdl/json-subprocess-result/'
for i,path in ipairs({'https://live.bilibili.com/blanc/19/?source=share', 'https://live.bilibili.com/19#player'}) do
    load(i+9,path)
    props[key..'status'], props[key..'stderr']=1,'ERROR: [BiliLive] 19: Streamer is not live'
    finish(i+9,'直播间当前未开播',2)
    load(i+9,path)
    props[key..'status'], props[key..'stderr']=1,'ERROR: [BiliLive] 20: Streamer is not live'
    finish(i+9,offline)
end
load(12, 'https://live.bilibili.com.invalid/19'); finish(12, direct)
load(13, 'https://live.bilibili.com/19/another'); finish(13, direct)
load(14, 'https://live.bilibili.com/19'); finish(15, generic)
local id = 'ss12_-AbCdE'
local url = 'https://www.youtube.com/live/'..id
local function youtube_error(status, diagnostic, ended_id, expected)
    load(20, url)
    props[key..'status'],props[key..'stderr']=status,diagnostic
    finish(ended_id, expected)
end
local prefix='ERROR: [youtube] '..id..': This live event will begin in '
local title='这场 YouTube 直播尚未开始\n'
local unavailable='无法播放此 YouTube 视频\n请检查 yt-dlp 和网络代理'
youtube_error(1,'WARNING: retry\r\n'..prefix..'3 days.\r\n',20,title..'约 3 天后开播')
youtube_error(1,prefix..'1 hour.',20,title..'约 1 小时后开播')
youtube_error(1,prefix..'a few moments.',20,title..'即将开播，请稍后再打开')
youtube_error(1,prefix..'unexpected text.',20,title..'请按原网页的预告时间再打开')
youtube_error(1,prefix..'7 minutes.',21,generic)
youtube_error(0,prefix..'4 hours.',20,unavailable)
youtube_error(1,'ERROR: [youtube] OtherID_123: This live event will begin in 1 day.',20,unavailable)
youtube_error(1,'ERROR: [youtube] '..id..': Private video',20,unavailable)
youtube_error(1,prefix..'3 days.',20,title..'约 3 天后开播')
load(21,url); finish(21,unavailable)
local replay='ERROR: [youtube] '..id..': This live stream recording is not available.'
youtube_error(1,replay,20,'这场 YouTube 直播的回放暂不可用')
youtube_error(0,replay,20,unavailable)
youtube_error(1,'ERROR: [youtube] OtherID_123: This live stream recording is not available.',20,unavailable)
youtube_error(1,replay,21,generic)
youtube_error(1,'ERROR: [youtube] '..id..': Video unavailable',20,unavailable)
-- A failed rejoin names the menu action even when its default key is unbound.
local retry='直播暂时无法连接\n网络恢复后请选择“重新加载当前媒体”'
for i,address in ipairs({'https://live.bilibili.com/19',url}) do
    local entry=i+21
    load(entry,address)
    props['end'],props.length,props.frames='none','none','all'
    props[key..'stdout']='input'
    package.loaded['mp.utils'].parse_json=function() return {id=id,live_status='is_live',extractor_key='Youtube'} end
    h.loaded()
    h.bindings.reload()
    h.finish('stop')
    load(entry,address);finish(entry,retry)
end
''')
