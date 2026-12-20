-- One registry per simulated player. Insert after peers so equal priorities
-- retain registration order. Each invocation owns its continuation.
local stages = {}

local function add(name, priority, fn)
    local list = stages[name] or {}
    stages[name] = list
    local i = #list + 1
    while i > 1 and list[i - 1].priority > priority do i = i - 1 end
    table.insert(list, i, {priority=priority, fn=fn})
end

local function run(name, done, current)
    -- A callback may register another hook for a later load.
    local list = {}
    for i, entry in ipairs(stages[name] or {}) do list[i] = entry end
    local function dispatch(index)
        local entry = list[index]
        -- An interrupted asynchronous lookup must still continue its own
        -- hook, but the next stage cannot run against the replacement file.
        if not entry or (current and not current()) then
            if done then done() end
            return
        end
        local hook, deferred, continued = {}, false, false
        function hook:defer()
            assert(not continued and not deferred, 'already deferred or continued: ' .. name)
            deferred = true
        end
        function hook:cont()
            assert(not continued, 'continued twice: ' .. name)
            continued = true
            dispatch(index + 1)
        end
        entry.fn(hook)
        if not deferred and not continued then hook:cont() end
    end
    dispatch(1)
end

return {add=add, run=run}
