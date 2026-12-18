-- Read the current extraction only. Callers keep the identity or track fields they need.
local M = {}

function M.read(mp, utils)
    local raw = mp.get_property_native('user-data/mpv/ytdl/json-subprocess-result/stdout')
    if type(raw) ~= 'string' or raw == '' or #raw > 24*1024*1024 then return end
    return utils.parse_json(raw) or false
end

-- The bundled ytdl_hook puts the requested formats in reverse order in its EDL.
-- Match the actual, unclipped inputs before using any URL from the extraction.
function M.split_track_urls(data, edl)
    if type(data) ~= 'table' or data.is_live then return end
    local formats = data.requested_formats or data.requested_downloads
    if type(formats) ~= 'table' or #formats ~= 2 then return end
    local urls, streams = {}, {}
    for i = #formats, 1, -1 do
        local f = formats[i]
        if type(f) ~= 'table' or f.has_drm or type(f.url) ~= 'string' or not f.url:match('^https?://') then return end
        local kind
        if f.acodec == 'none' and f.vcodec and f.vcodec ~= 'none' then kind = 'video'
        elseif f.vcodec == 'none' and f.acodec and f.acodec ~= 'none' then kind = 'audio' end
        if not kind or urls[kind] then return end
        urls[kind] = f.url
        streams[#streams + 1] = '!new_stream;!no_clip;!no_chapters;%' .. #f.url .. '%' .. f.url
    end
    local expected = 'edl://' .. table.concat(streams, ';')
    if edl == expected then return urls end
    local tags = expected .. ';!global_tags'
    if edl:sub(1, #tags) ~= tags then return end
    -- Tags are length-prefixed and can themselves contain EDL separators.
    local pos = #tags + 1
    while pos <= #edl do
        local size, start = edl:match('^,[%w_-]+=%%(%d+)%%()', pos)
        if not start then return end
        pos = start + tonumber(size)
    end
    if pos == #edl + 1 then return urls end
end

-- Read during unload, before mpv releases this extraction. Match a complete
-- diagnostic for the expected extractor and input. Never display raw stderr.
function M.match_error(mp, extractor, id, pattern)
    if not id then return end
    local key = 'user-data/mpv/ytdl/json-subprocess-result/'
    if mp.get_property_number(key .. 'status', 0) == 0 then return end
    local err = mp.get_property_native(key .. 'stderr')
    if type(err) ~= 'string' then return end
    local prefix = 'ERROR: [' .. extractor .. '] ' .. id .. ': '
    for line in err:gmatch('[^\r\n]+') do
        if line:sub(1, #prefix) == prefix then
            local detail = line:sub(#prefix + 1):match(pattern)
            if detail then return detail end
        end
    end
end

function M.bilibili_part(data, video, part)
    if type(data) ~= 'table' or data.extractor_key ~= 'BiliBili' or data.is_live then return end
    if data.entries or (data._type and data._type ~= 'video') then return end
    if video:sub(1, 2) == 'av' then
        -- The extractor reports a BV ID even when the input used an AV ID.
        local archive_id = 'bilibili ' .. video:sub(3) .. '_part' .. part
        if type(data._old_archive_ids) ~= 'table' or type(data.id) ~= 'string' then return end
        local bv = data.id:match('^(BV%w+)_p' .. part .. '$') or (part == '1' and data.id:match('^(BV%w+)$'))
        if not bv or #bv ~= 12 then return end
        for _, id in ipairs(data._old_archive_ids) do
            if id == archive_id then return bv .. '_p' .. part end
        end
        return
    end
    local id = video .. '_p' .. part
    if data.id == id or (part == '1' and data.id == video) then return id end
end

return M
