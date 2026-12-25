
function main(entities, CATALOG, context)
    return calculate({entities = entities, updates = {}, context = context}, CATALOG)
end

function on_cell_edited(state, change, CATALOG)
    assert(change.field == "name" and type(change.value) == "string" and change.value:match("%S"),
        "Введите имя кабеля")
    local targets = {}
    for _, row in ipairs(state.ui.tables[1].rows) do
        if row.id == change.entityId then
            for _, h in ipairs(row.handles) do targets[h] = true end
        end
    end
    assert(next(targets), "Кабель не найден")
    local updates = {}
    for _, update in ipairs(state.updates) do
        if not targets[update.handle] then updates[#updates + 1] = update end
    end
    for _, e in ipairs(state.entities) do
        if targets[e.handle] then
            e.props.CABLE_Name = change.value
            updates[#updates + 1] = {handle = e.handle, id = "CABLE_Name", value = change.value}
        end
    end
    state.updates = updates
    return calculate(state, CATALOG)
end
