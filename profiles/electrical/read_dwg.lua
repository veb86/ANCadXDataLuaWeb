function calculate(state, catalog)
    local cables, devices, tree, diagnostics = {}, {}, {}, {}
    local groups, lines, loads = {}, {}, {}
    for _, e in ipairs(state.entities) do
        if e.systemType == "SuperLine" and e.props.SL_Name then
            lines[e.props.SL_Name] = e
        end
    end
    for _, e in ipairs(state.entities) do
        local p = e.props
        for _, warning in ipairs(e.warnings or {}) do
            diagnostics[#diagnostics + 1] = e.handle .. " · " .. warning
        end
        local name = p.NMO_Name or e.handle
        local link = connections(e)[1]
        local line = link.SL or p.SL_Name
        if e.systemType == "Cable" then
            name = p.CABLE_Name
            if not name or name == "" then
                name = "[" .. e.handle .. "]"
                diagnostics[#diagnostics + 1] = name .. " · Не задано имя кабеля"
            end
            if not groups[name] then
                groups[name] = {id = e.handle, name = name, line = line or name,
                    amount = 0, segments = 0, handles = {}}
                cables[#cables + 1] = groups[name]
            end
            local row = groups[name]
            add_handle(row, e.handle)
            row.amount = row.amount + (number(p.CABLE_AmountD) or e.geomLength or 0)
            row.segments = row.segments + 1
        elseif e.systemType == "Device" then
            local amps = number(p.ELAmperage) or 0
            devices[#devices + 1] = {id = e.handle, name = name, feeder = p.conn_Feeder,
                line = line, amps = amps, handles = {e.handle}}
            for _, c in ipairs(connections(e)) do
                if c.SL then loads[c.SL] = (loads[c.SL] or 0) + amps end
            end
        end
        for _, c in ipairs(connections(e)) do
            local sl = c.SL or p.SL_Name or (e.systemType == "Cable" and name) or "Без линии"
            local source = lines[sl]
            local parent = source and connections(source)[1] or {}
            local head = branch(tree, c.HeadDev or parent.HeadDev or "Без щита")
            local group = branch(head.children, c.HeadGroup or parent.HeadGroup or "Без группы")
            local node = branch(group.children, sl)
            add_handle(head, e.handle)
            add_handle(group, e.handle)
            add_handle(node, e.handle)
            if e.systemType ~= "SuperLine" then
                add_handle(branch(node.children, name), e.handle)
            end
            if not source and e.systemType == "Device" then
                diagnostics[#diagnostics + 1] = name .. " · Не найдена линия " .. sl
            end
        end
    end
    for _, row in ipairs(cables) do
        row.amount = math.floor(row.amount * 100 + 0.5) / 100
        row.amps = loads[row.line] or 0
        row.mark = catalog_mark(catalog, row.amps)
        if row.mark == "—" then diagnostics[#diagnostics + 1] = row.name .. " · Нет марки в справочнике" end
    end
    state.ui = {tree = tree, diagnostics = diagnostics, tables = {
        {id = "cables", title = "Кабели", rows = cables, columns = {
            {field = "name", title = "Кабель", editor = "input"},
            {field = "line", title = "Линия"},
            {field = "segments", title = "Участки"},
            {field = "amount", title = "Длина, м"},
            {field = "amps", title = "Ток, А"},
            {field = "mark", title = "По справочнику"}
        }},
        {id = "devices", title = "Устройства", rows = devices, columns = {
            {field = "name", title = "Устройство"},
            {field = "feeder", title = "Питание"},
            {field = "line", title = "Линия"},
            {field = "amps", title = "Ток, А"}
        }}
    }}
    return state
end
