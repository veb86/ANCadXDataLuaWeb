function map_catalog(device, entities)
    local changes = {}
    for _, entity in ipairs(entities) do
        local writable = {}
        for _, id in ipairs(entity.writable) do writable[id] = true end
        local function set(key, value)
            if writable[key] and value ~= nil then
                table.insert(changes, {handle = entity.handle, key = key, value = value})
            end
        end
        if device.template and device.template.system_type == "Cable" then
            set("CABLE_Name", device.name)
        else
            set("Label", device.name)
        end
        for _, field in ipairs(device.templateParameters) do
            for _, p in ipairs(device.parameters) do
                if p.id == field.parameter_id then
                    local key = field.codezcad
                    if p.code == "ELCurrent" and not writable[key] then key = "Load" end
                    local value = p.value
                    if value == nil then value = p.effectiveValue end
                    set(key, value)
                end
            end
        end
        -- An explicit block attribute opts this target into insertion of a local definition.
        if device.symbol and entity.attributes.INSERT_UGO == "1" then
            table.insert(changes, {handle = entity.handle, block = device.symbol.code})
        end
    end
    return changes
end
