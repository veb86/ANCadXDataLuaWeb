using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb;

internal sealed partial class LuaPipelineHost
{
    private readonly Dictionary<string, (DateTime Modified, string Source)> scripts = new();
    public void Clear() => scripts.Clear();

    public JObject Run(string directory, JObject catalog, JArray entities, JObject context) =>
        Invoke(directory, catalog, "main", entities, context);

    public JObject Edit(string directory, JObject catalog, JObject state, JObject change) =>
        Invoke(directory, catalog, "on_cell_edited", state, change);

    private JObject Invoke(string directory, JObject catalog, string function, JToken input, JObject options)
    {
        // Fresh globals and detached inputs: a failed edit cannot corrupt a session or the cached catalog.
        var script = new Script(CoreModules.Preset_HardSandbox | CoreModules.Basic);
        var tables = new LuaTables(script);
        Bind(script, tables);
        var data = tables.Import(catalog);
        script.Globals.Set("CATALOG", data);
        try
        {
            foreach (var path in Directory.GetFiles(directory, "*.lua")
                .Where(p => Path.GetFileName(p) != "map_catalog.lua")
                .OrderBy(p => Path.GetFileName(p) == "pipeline.lua").ThenBy(p => p, StringComparer.Ordinal))
            {
                var stamp = File.GetLastWriteTimeUtc(path);
                if (!scripts.TryGetValue(path, out var file) || file.Modified != stamp)
                    scripts[path] = file = (stamp, File.ReadAllText(path));
                Execute(script, script.LoadString(file.Source, null, Path.GetFileName(path)));
            }

            var entry = script.Globals.Get(function);
            if (entry.Type != DataType.Function) throw new InvalidDataException("Нет функции Lua " + function);
            var first = tables.Import(input);
            var second = tables.Import(options);
            var result = function == "main" ? Execute(script, entry, first, data, second)
                                            : Execute(script, entry, first, second, data);
            if (result.IsNil() && function == "on_cell_edited") result = first;
            return tables.Export(result) as JObject ?? throw new InvalidDataException(function + " — ожидается объект.");
        }
        catch (InterpreterException error)
        {
            throw new InvalidDataException("Lua — " + (error.DecoratedMessage ?? error.Message), error);
        }
    }

    private static DynValue Execute(Script script, DynValue function, params DynValue[] args)
    {
        var coroutine = script.CreateCoroutine(function).Coroutine;
        coroutine.AutoYieldCounter = 20_000_000;
        var result = coroutine.Resume(args);
        if (coroutine.State != CoroutineState.Dead)
            throw new InvalidDataException("Lua — превышен лимит инструкций.");
        return result;
    }

    // Only primitives, 1-based sequences and string-keyed maps cross the language boundary.
    private sealed class LuaTables
    {
        private readonly Script script;
        private readonly HashSet<Table> maps = new();

        public LuaTables(Script script) => this.script = script;

        public DynValue Import(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var map = new Table(script);
                    maps.Add(map);
                    foreach (var pair in (JObject)token) map.Set(pair.Key, Import(pair.Value));
                    return DynValue.NewTable(map);
                case JTokenType.Array:
                    var list = new Table(script);
                    foreach (var item in token) list.Append(Import(item));
                    return DynValue.NewTable(list);
                case JTokenType.Boolean: return DynValue.NewBoolean((bool)token);
                case JTokenType.Integer:
                case JTokenType.Float: return DynValue.NewNumber((double)token);
                case JTokenType.Null: return DynValue.Nil;
                default: return DynValue.NewString((string)token);
            }
        }

        public JToken Export(DynValue value, int depth = 0)
        {
            if (depth > 48) throw new InvalidDataException("Lua — глубокая или циклическая таблица.");
            switch (value.Type)
            {
                case DataType.String: return new JValue(value.String);
                case DataType.Boolean: return new JValue(value.Boolean);
                case DataType.Number when !double.IsInfinity(value.Number) && !double.IsNaN(value.Number):
                    return new JValue(value.Number);
                case DataType.Table:
                    var table = value.Table;
                    var length = table.Length;
                    if (length > 0 || (!maps.Contains(table) && !table.Pairs.Any()))
                    {
                        if (table.Pairs.Count() != length)
                            throw new InvalidDataException("Lua — ожидается последовательный массив.");
                        var array = new JArray();
                        for (int i = 1; i <= length; i++) array.Add(Export(table.Get(i), depth + 1));
                        return array;
                    }
                    var result = new JObject();
                    foreach (var pair in table.Pairs)
                    {
                        if (pair.Key.Type != DataType.String)
                            throw new InvalidDataException("Lua — ожидается строковый ключ.");
                        result.Add(pair.Key.String, Export(pair.Value, depth + 1));
                    }
                    return result;
                default: throw new InvalidDataException("Lua — недопустимое значение " + value.Type);
            }
        }
    }
}
