using System;
using System.IO;
using System.Linq;
using ANcadXDataLuaWeb.Shared;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb;

internal sealed partial class LuaPipelineHost
{
    private readonly ICatalogService service;
    public LuaPipelineHost(ICatalogService service) => this.service = service;

    private void Bind(Script script, LuaTables tables)
    {
        var api = new Table(script);
        api.Set("get_device", DynValue.NewCallback((_, args) =>
        {
            var code = args.AsType(0, "get_device", DataType.String, false).String;
            var card = service.Devices(code: code).SingleOrDefault();
            return card == null ? DynValue.Nil : tables.Import(JObject.FromObject(card));
        }));
        api.Set("get_enums", DynValue.NewCallback((_, _) => tables.Import(JArray.FromObject(service.Enums()))));
        api.Set("find", DynValue.NewCallback((_, args) =>
        {
            string code = args.AsType(0, "find", DataType.String, false).String;
            var filters = args.Count < 2 || args[1].IsNil() ? new Table(script)
                : args.AsType(1, "find", DataType.Table, false).Table;
            var cards = service.Devices(categoryCode: code).Where(d => filters.Pairs.All(f =>
                d.parameters.Any(p => p.code == f.Key.String &&
                    (f.Value.Type == DataType.Number
                        ? double.TryParse(p.effectiveValue, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var n) && n == f.Value.Number
                        : (p.enumKey ?? p.effectiveValue) == f.Value.ToPrintString()))));
            return tables.Import(JArray.FromObject(cards));
        }));
        var meta = new Table(script);
        meta.Set("__index", DynValue.NewTable(api));
        meta.Set("__newindex", DynValue.NewCallback((_, _) => throw new ScriptRuntimeException("catalog is read-only")));
        meta.Set("__metatable", DynValue.False);
        script.Globals.Set("catalog", DynValue.NewTable(new Table(script) { MetaTable = meta }));
    }

    public PendingChangeDto[] Map(string path, DeviceDto device, DwgEntityDto[] entities)
    {
        var script = new Script(CoreModules.Preset_HardSandbox | CoreModules.Basic);
        var tables = new LuaTables(script);
        Bind(script, tables);
        Execute(script, script.LoadString(File.ReadAllText(path), null, "map_catalog.lua"));
        var entry = script.Globals.Get("map_catalog");
        if (entry.Type != DataType.Function) throw new InvalidDataException("Нет функции map_catalog.");
        var result = Execute(script, entry, tables.Import(JObject.FromObject(device)), tables.Import(JArray.FromObject(entities)));
        if (tables.Export(result) is not JArray rows) throw new InvalidDataException("Ожидается список операций.");
        foreach (var row in rows)
        {
            if (row is not JObject || !entities.Any(e => e.handle == (string)row["handle"]) ||
                (row["block"] != null
                    ? string.IsNullOrWhiteSpace((string)row["block"]) || row["key"] != null
                    : string.IsNullOrWhiteSpace((string)row["key"]) || row["value"] is not JValue { Value: not null }))
                throw new InvalidDataException("Недопустимая операция Lua.");
        }
        return rows.ToObject<PendingChangeDto[]>();
    }
}
