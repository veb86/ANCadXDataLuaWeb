-- Run from the repository root with a standard Lua interpreter.
dofile("profiles/electrical/formulas.lua")
dofile("profiles/electrical/read_dwg.lua")
dofile("profiles/electrical/pipeline.lua")
CATALOG = {cables = {{rating = 25, mark = "B"}, {rating = 16, mark = "A"}}}
local entities = {
    {handle = "A", template = "Wire", systemType = "Cable", geomLength = 12.5,
        props = {CABLE_Name = "W1", SL_Name = "L1"}, repeats = {}, warnings = {}},
    {handle = "B", template = "Wire", systemType = "Cable",
        props = {CABLE_Name = "W1", SL_Name = "L1", CABLE_AmountD = "7,5"}, repeats = {}, warnings = {}},
    {handle = "C", template = "Unit", systemType = "Device",
        props = {NMO_Name = "M1", ELAmperage = "12"},
        repeats = {conn = {{index = 1, SL = "L1", HeadDev = "P1", HeadGroup = "G1"}}}, warnings = {}},
    {handle = "D", template = "Route", systemType = "SuperLine",
        props = {SL_Name = "L1", HeadDev = "P1", HeadGroup = "G1"}, repeats = {}, warnings = {}}
}
local state = main(entities, CATALOG, {scope = "modelspace", profile = "electrical"})
local row = state.ui.tables[1].rows[1]
assert(row.amount == 20 and row.mark == "A" and #row.handles == 2)
assert(#state.ui.tree == 1 and #state.ui.diagnostics == 0)
state = on_cell_edited(state, {entityId = "A", field = "name", value = "W2"}, CATALOG)
assert(#state.updates == 2 and state.updates[2].handle == "B" and state.updates[2].value == "W2")
print(_VERSION, "OK")
