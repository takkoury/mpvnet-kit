-- https://github.com/itKelis/MPV-Play-BiliBili-Comments
-- Local compatibility changes 2026-10-07: subtitle ownership and playback-bound callbacks.
-- Local feedback changes 2026-11-06: Chinese messages and generation-owned loading status.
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
	--是否对低帧率视频自动添加fps滤镜，以保证滚动弹幕流畅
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

local danmu_file = nil
local danmu_open = false
local danmu_sid = nil
local reloadable_track = "user-data/mpvnet/danmaku/reloadable-track"
local secondary_state = nil
local generation = 0
local pending_request = nil
local shutting_down = false
local function feedback(text, kind)
    if not shutting_down then feedback_client.show(text, kind) end
end
local function loading(active)
    mp.set_property_native('user-data/mpvnet/feedback/danmaku', active and '正在加载弹幕…' or '')
    -- A ready coordinator owns this state until completion/cancellation. A timed
    -- native copy could outlive a quick media switch and report a retired task.
    if active and not feedback_client.is_ready() then
        feedback('正在加载弹幕…', 'action')
    end
end

local output_prefix = "bilibili-" .. (mp.get_property("pid") or "mpv") .. "-"
	.. os.time() .. "-" .. tostring(mp.get_time()):gsub("%W", "")

local function secondary_id()
	local value = tostring(mp.get_property("secondary-sid", "no"))
	if value == "no" or value == "false" then return nil end
	if value == "auto" then return mp.get_property_number("current-tracks/sub2/id") end
	local id = tonumber(value)
	if id then return id > 0 and id or nil end
	return -1 -- Unknown selection: preserve it rather than take the slot.
end

local function cancel_request()
	local token = pending_request
	pending_request = nil
	if token then mp.abort_async_command(token) end
end

local function get_cid()
	for _, track in ipairs(mp.get_property_native("track-list") or {}) do
		local file = track["external-filename"]
		if track.type == "sub" and track.lang == "danmaku" and type(file) == "string" then
			local cid = file:match("/(%d+)%.xml$")
			if cid then return cid, track.id end
		end
	end
end

local function get_sub_ids()
	local ids = {}
	for _, track in ipairs(mp.get_property_native("track-list") or {}) do
		if track["type"] == "sub" then ids[track["id"]] = true end
	end
	return ids
end

local function file_exists(path)
	if path then
		local meta = utils.file_info(path)
		return meta and meta.is_file
	end
	return false
end

-- Optional log OSD uses safe Chinese summaries, never filenames or raw diagnostics.
local function log(text, user_text)
    mp.msg.info(text)
    if o.log_osd and user_text then feedback(user_text, 'action') end
end

-- load function
local function load_danmu(file, reloadable)
	local metadata = utils.file_info(file)
	if not metadata or not metadata.is_file then feedback("弹幕加载失败", 'error') return end
	local secondary_sid = mp.get_property("secondary-sid", "no")
	if secondary_id() then feedback("次字幕已占用，无法加载弹幕", 'error') return end
	local primary_sid = mp.get_property("sid", "no")
	local previous_ids = get_sub_ids()
	mp.commandv("sub-add", file, "auto", "Bilibili Danmaku")
	if mp.get_property("sid") ~= primary_sid then
		mp.set_property("sid", primary_sid)
	end
	local added_sid = nil
	for _, track in ipairs(mp.get_property_native("track-list") or {}) do
		if track["type"] == "sub" and not previous_ids[track["id"]]
			and track["title"] == "Bilibili Danmaku" then added_sid = track["id"] break end
	end
	if not added_sid then feedback("弹幕加载失败", 'error') return end
	local previous_state = {
		sid = secondary_sid,
		visibility = mp.get_property_native("secondary-sub-visibility"),
		ass_override = mp.get_property_native("secondary-sub-ass-override"),
	}
	mp.set_property_native("secondary-sid", added_sid)
	if secondary_id() ~= added_sid then
		mp.commandv("sub-remove", added_sid)
		feedback("弹幕加载失败", 'error')
		return
	end
	danmu_file, danmu_sid, secondary_state = file, added_sid, previous_state
	if reloadable then mp.set_property_native(reloadable_track, added_sid) end
	mp.set_property_native("secondary-sub-visibility", false)
	mp.set_property_native("secondary-sub-ass-override", false)
	local approximatedDanmukuCount = math.floor((metadata.size - 850) / 120)
	log(file .. ' [' .. metadata.size .. '][' .. approximatedDanmukuCount .. ']')
	if o.autoplay and approximatedDanmukuCount >= o.mincount then
		Danmaku_show(true)
	end
	feedback('弹幕已加载', 'success')
	return true
end

-- check if danmaku exists, load if true
local function Danmaku_check()
	local cid = mp.get_opt('cid')

	if cid == nil then
		local path = mp.get_property("path")
		if path and not path:find('^%a[%w.+-]-://') and not (path:find('bilibili.com') or path:find('bilivideo.com')) then
			return
		end

		local danmaku_id = nil
		cid, danmaku_id = get_cid()

		if danmaku_id ~= nil and cid ~= nil then
			mp.commandv('sub-remove', danmaku_id)
		end
	end

	Danmaku_process(cid, true)
end

-- Convert comments using the bundled Python script.
function Danmaku_process(cid, reloadable)
	if cid == nil then return end
	if not o.use_python then feedback("弹幕加载失败", 'error') return end
	local secondary_sid = secondary_id()
	if secondary_sid and secondary_sid ~= danmu_sid then
		feedback("次字幕已占用，无法加载弹幕", 'error') return
	end
	Danmaku_terminate()
	generation = generation + 1
	local request_generation = generation
	local media_path = mp.get_property("path")
	loading(true)

	-- get danmaku directory
	local danmaku_dir = os.getenv("TEMP") or "/tmp/"
	local output_path = utils.join_path(danmaku_dir, output_prefix .. "-" .. generation .. ".ass")
	-- get script directory
	local directory = mp.get_script_directory()
	local py_path = utils.join_path(directory, 'Danmu2Ass.py')

	local dw = 1920
	local dh = 1080
	local aspect = mp.get_property_number('width', 16) / mp.get_property_number('height', 9)
	if aspect > dw / dh then
		dh = math.floor(dw / aspect)
	elseif aspect < dw / dh then
		dw = math.floor(dh * aspect)
	end
	local arg = {
		python_path(), py_path,
		'-d', danmaku_dir,
		'-o', output_path,
		'-s', '' .. dw .. 'x' .. dh,
		'-fn', o.fontname,
		'-fs', o.fontsize,
		'-a', o.opacity,
		'-dm', o.duration_marquee,
		'-ds', o.duration_still,
		'-flf', mp.command_native({ "expand-path", o.filter_file }),
		'-p', tostring(math.floor(o.percent * dh)),
		'-r', cid,
	}

	-- run python to get comments
	pending_request = mp.command_native_async({
		name = 'subprocess',
		playback_only = true,
		capture_stdout = true,
		args = arg,
	}, function(res, val, err)
		if request_generation == generation then pending_request = nil; loading(false) end
		if request_generation ~= generation or mp.get_property("path") ~= media_path then
			os.remove(output_path) return -- This callback owns only its unique output file.
		end
		if res and val and val.status == 0 then
			if not load_danmu(output_path, reloadable) then os.remove(output_path) end
		else
			os.remove(output_path)
			-- Only mpv's explicit spawn failure identifies an unavailable Python
			-- process. HTTP/conversion exits and command errors are not that case.
			local start_failed = val and val.error_string == "init"
			local message = start_failed
				and "弹幕加载失败\n请检查 Python 路径"
				or "弹幕加载失败"
			log(start_failed and "DANMAKU LOAD FAILED: python-start" or "DANMAKU LOAD FAILED: worker")
			feedback(message, 'error')
		end
	end)
end

-- toggle danmaku visibility
function Danmaku_toggle()
	if not danmu_file or not danmu_sid or secondary_id() ~= danmu_sid then feedback("无可用弹幕", 'error') return end

	if danmu_open then
		Danmaku_unshow(true)
	elseif secondary_id() == danmu_sid then
		Danmaku_show(true)
	end
	feedback(danmu_open and "弹幕已开启" or "弹幕已关闭", 'action')
end

-- remove danmaku
function Danmaku_terminate()
	generation = generation + 1
	loading(false)
	cancel_request()
	if not danmu_file then return end
	mp.set_property_native(reloadable_track, false)
	log('FILE ENDED', '弹幕已清除')
	if file_exists(danmu_file) then
		os.remove(danmu_file)
	end
	if secondary_state and secondary_id() == danmu_sid then
		mp.set_property("secondary-sid", secondary_state.sid)
		mp.set_property_native("secondary-sub-visibility", secondary_state.visibility)
		mp.set_property_native("secondary-sub-ass-override", secondary_state.ass_override)
	end
	for _, track in ipairs(mp.get_property_native("track-list") or {}) do
		if track["id"] == danmu_sid and track["title"] == "Bilibili Danmaku" then
			mp.commandv("sub-remove", danmu_sid) break
		end
	end
	danmu_file = nil
	danmu_open = false
	danmu_sid = nil
	secondary_state = nil
	mp.commandv('vf', 'remove', '@Danmaku-FPS')
end

-- hide danmaku
function Danmaku_unshow(quiet)
	if not danmu_sid or secondary_id() ~= danmu_sid then return end
	log('DANMAKU OFF', not quiet and '弹幕已关闭' or nil)
	danmu_open = false
	mp.set_property_native("secondary-sub-visibility", false)
	mp.commandv('vf', 'remove', '@Danmaku-FPS')
end

-- show danmaku
function Danmaku_show(quiet)
	if not danmu_sid or secondary_id() ~= danmu_sid then return end
	log('DANMAKU ON', not quiet and '弹幕已开启' or nil)
	danmu_open = true
	mp.set_property_native("secondary-sub-visibility", true)
	Add_fps_vf()
end

function Add_fps_vf()
	if not danmu_open or not o.fps_vf then return end

	local video_fps = mp.get_property_number("container-fps", 30)
	local video_speed = mp.get_property_number("speed", 1)

	if video_fps < 45 and video_speed < 1.5 then
		mp.commandv('vf', 'append', '@Danmaku-FPS:lavfi="fps=fps=60:round=down"')
	else
		mp.commandv('vf', 'remove', '@Danmaku-FPS')
	end
end

mp.register_event("file-loaded", Danmaku_check)
mp.register_event("end-file", Danmaku_terminate)
mp.register_event("shutdown", function() shutting_down = true; Danmaku_terminate() end)
mp.observe_property("speed", nil, Add_fps_vf)

mp.register_script_message('load-danmaku', function(cid) Danmaku_process(cid) end)
mp.add_key_binding(nil, 'toggle', Danmaku_toggle)
