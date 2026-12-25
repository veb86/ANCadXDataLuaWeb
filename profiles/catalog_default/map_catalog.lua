function map_catalog(device, entities)
    local changes = {}
    for _, entity in ipairs(entities) do
        for _, field in ipairs(device.templateParameters) do
            for _, p in ipairs(device.parameters) do
                if p.id == field.parameter_id and field.codezcad and field.codezcad ~= "" then
                    local value = p.value
                    if value == nil then value = p.effectiveValue end
                    if value ~= nil then
                        table.insert(changes, {handle = entity.handle, key = field.codezcad, value = value})
                    end
                end
            end
        end
    end
    return changes
end
