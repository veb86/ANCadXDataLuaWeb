using ANcadXDataLuaWeb.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using AcadPaletteSetXData.Core;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb;

internal interface IDrawing
{
    object Document { get; }
    DwgEntityDto[] Raw(string[] handles);
    JArray Read(string scope, ISet<string> systemTypes);
    int Select(string[] handles, bool zoom);
    int Write(JArray updates);
}

internal static class BobrovDwgReader
{
    public static SchemaSnapshot Schema(Func<SchemaNodReadResult> load)
    {
        var schema = new SchemaCache(load).Get();
        if (!schema.Read.Exists || schema.Read.IsDamaged)
            throw new InvalidOperationException("Проверьте схему NOD/VELEC (VELEC_SCHEMA_IMPORT).");
        return schema;
    }

    public static DwgEntityDto Raw(EntityDataSnapshot snapshot, SchemaSnapshot schema)
    {
        var result = new DwgEntityDto {
            handle = snapshot.Handle,
            template = XDataV2.FormatOf(snapshot.XData) == XDataFormat.V2 ? XDataV2.Read(snapshot, schema).Template : null,
            xdata = snapshot.XData.Select(v => new { type = v.TypeCode, value = v.Value }).ToArray(),
            writable = schema.Parameters.Values.Where(p => p.Editor?.ReadOnly != true).Select(p => p.Id).ToArray()
        };
        foreach (var tag in snapshot.EntityProperties.Attributes) result.attributes[tag.Key] = tag.Value;
        return result;
    }

    public static JArray Collect(IEnumerable<EntityDataSnapshot> snapshots, SchemaSnapshot schema,
        ISet<string> systemTypes)
    {
        var entities = new JArray();
        foreach (var snapshot in snapshots)
        {
            if (XDataV2.FormatOf(snapshot.XData) != XDataFormat.V2) continue;
            var values = XDataV2.Read(snapshot, schema);
            var calc = new ObjectCalculation(values);
            var systemType = calc.Value("SYSTEMTYPE")?.ToString() ?? "";
            if (systemTypes.Count > 0 && !systemTypes.Contains(systemType)) continue;

            var props = new JObject();
            foreach (var value in values.Values)
            {
                var id = value.Parameter?.Id ?? value.Id;
                props[id] = value.IsTable
                    ? JArray.FromObject(value.Rows.Select(row => row.Cells.ToDictionary(c => c.Id, c => c.Value)))
                    : new JValue(value.Value);
            }
            foreach (var p in schema.Parameters.Values)
            {
                if (RepeatItems.IsRepeat(p) || values.Find(p.Id)?.IsTable == true) continue;
                if (calc.Value(p.Id) is object value) props[p.Id] = new JValue(value);
            }

            var repeats = new JObject();
            foreach (var group in schema.Parameters.Repeats)
            {
                var rows = new JArray();
                foreach (var number in RepeatItems.Numbers(values, group))
                {
                    var row = new JObject { ["index"] = number };
                    foreach (var field in group.Fields)
                    {
                        var id = RepeatItems.ItemId(group.Id, number, field.Suffix);
                        var value = calc.Value(id);
                        if (value == null && schema.Parameters.TryGetValue(field.Parameter, out var parameter))
                            value = RepeatItems.DefaultValue(parameter, schema.Schema.FindEnum);
                        row[field.Suffix] = new JValue(value);
                    }
                    rows.Add(row);
                }
                repeats[group.Id] = rows;
            }
            entities.Add(new JObject
            {
                ["handle"] = snapshot.Handle, ["template"] = values.Template,
                ["systemType"] = systemType, ["geomLength"] = snapshot.EntityProperties.Length,
                ["props"] = props, ["repeats"] = repeats,
                ["warnings"] = new JArray(values.Warnings.Concat(calc.Results
                    .Where(x => x.IsError && calc.IsUsed(x.Id)).Select(x => x.Id + " — " + x.Error)))
            });
        }
        return entities;
    }
}

internal static class BobrovWriter
{
    public static int Write(JArray updates, Func<IReadOnlyList<string>, IXDataWriteTransaction> begin,
        Func<SchemaSnapshot> readSchema, Action<IXDataWriteTransaction, string, string> insert)
    {
        if (updates.Count == 0) return 0;
        var handles = updates.Select(u => (string)u["handle"]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using var batch = begin(handles);
        var fields = new JArray(updates.Where(u => u["id"]?.Type == JTokenType.String));
        int count = fields.Count == 0 ? 0 : WriteFields(fields, batch, readSchema);
        foreach (var op in updates.Where(u => u["id"]?.Type != JTokenType.String))
        {
            insert(batch, (string)op["handle"], (string)op["block"]);
            count++;
        }
        if (count > 0) batch.Commit();
        return count;
    }

    // The outer transaction owns commit, including any symbol insertions.
    private sealed class FieldWrites : IXDataWriteTransaction
    {
        private readonly IXDataWriteTransaction batch;
        public IReadOnlyList<EntityDataSnapshot> Snapshots { get; }
        public FieldWrites(IXDataWriteTransaction batch, IReadOnlyList<string> handles)
        {
            this.batch = batch;
            var selected = new HashSet<string>(handles);
            Snapshots = batch.Snapshots.Where(s => selected.Contains(s.Handle)).ToArray();
        }
        public void Write(EntityDataSnapshot snapshot) => batch.Write(snapshot);
        public void Dispose() { }
        public void Commit() { }
    }

    private static int WriteFields(JArray updates, IXDataWriteTransaction batch, Func<SchemaSnapshot> readSchema)
    {
        var byHandle = updates.ToLookup(u => (string)u["handle"], StringComparer.OrdinalIgnoreCase);
        var handles = byHandle.Select(g => g.Key).ToArray();
        SchemaSnapshot schema = null;
        XDataPatch patch = null;
        var changes = new XDataWriter(targets => new FieldWrites(batch, targets)).WriteEach(handles, snapshot =>
        {
            schema ??= readSchema();
            patch ??= new XDataPatch(schema);
            if (XDataV2.FormatOf(snapshot.XData) != XDataFormat.V2)
                throw new InvalidOperationException(snapshot.Handle + " — ожидается BobrovXDATA v2.");
            foreach (var update in byHandle[snapshot.Handle])
            {
                var id = (string)update["id"];
                if (!schema.Parameters.TryGetValue(id, out var parameter) || parameter.Editor?.ReadOnly == true)
                    throw new InvalidOperationException("Запись недоступна для " + id);
                var value = ((JValue)update["value"]).Value;
                var after = patch.Apply(snapshot, SelectionEdit.SetParameter(id, value));
                if (ReferenceEquals(snapshot, after) && schema.Parameters.FindRepeatInstance(id) != null)
                    throw new InvalidOperationException("Нет строки " + id + " у объекта " + snapshot.Handle);
                snapshot = after;
            }
            return snapshot;
        });
        return changes.Count;
    }
}
