using ANcadXDataLuaWeb.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using AcadPaletteSetXData.Core;
using ANcadXDataLuaWeb;
using Newtonsoft.Json.Linq;

sealed class SampleDrawing : IDrawing
{
    public object Document => this;
    public readonly Dictionary<string, EntityDataSnapshot> Objects = new();
    public readonly SchemaSnapshot Schema;
    public int Reads, Commits, Writes;
    public string[] Selected = Array.Empty<string>();
    public bool Zoom;

    public SampleDrawing()
    {
        var load = ParameterSchemaJson.LoadFile("examples/schema.json");
        if (load.HasErrors) throw new Exception(string.Join("\n", load.Issues));
        var records = SchemaNod.ToRecords(load.Schema, new SchemaNodInfo());
        Schema = BobrovDwgReader.Schema(() => SchemaNod.FromRecords(records));

        void Add(string template, double length, params object[] pairs)
        {
            var handle = (0x1A4F + Objects.Count).ToString("X");
            var buffer = new List<DataValue> { new(1001, DrawingNames.RegApp), new(1070, (short)2),
                new(1000, "TEMPLATE"), new(1000, template) };
            foreach (var item in pairs) buffer.Add(new DataValue(item is double ? 1040 : 1000, item));
            Objects.Add(handle, new EntityDataSnapshot(handle, "Line", buffer, Array.Empty<DataRecord>(),
                entityProperties: new EntityProperties(length: length)));
        }

        string[] units = { "Насос", "Освещение", "Вентилятор", "Розетки", "Сервер", "Подсветка", "Кондиционер", "Шлюз" };
        double[] loads = { 12, 6, 18, 8, 24, 4, 33, 2 };
        for (int i = 0; i < units.Length; i++)
        {
            var panel = i < 4 ? "ЩР-1" : "ЩР-2";
            var group = "Гр. " + (i % 4 + 1);
            var line = "Л-" + (i + 1);
            var cable = "КЛ-0" + (i + 1);
            Add("Wire", 12.5 + 2.25 * i, "CABLE_Name", cable, "SL_Name", line);
            if (i % 2 == 0) Add("Wire", 7.5, "CABLE_Name", cable, "SL_Name", line);
            Add("Route", 20, "SL_Name", line, "HeadDev", panel, "HeadGroup", group);
            Add("Unit", 1, "Label", units[i], "Load", loads[i], "conn_1_SL", line,
                "conn_1_HeadDev", panel, "conn_1_HeadGroup", group);
        }
        Add("Other", 2, "SYSTEMTYPE", "Other");
        Selected = Objects.Keys.Take(4).ToArray();
    }

    public DwgEntityDto[] Raw(string[] handles) =>
        handles.Select(h => BobrovDwgReader.Raw(Objects[h], Schema)).ToArray();

    public JArray Read(string scope, ISet<string> systemTypes)
    {
        Reads++;
        return BobrovDwgReader.Collect(scope == "selection" ? Selected.Select(h => Objects[h]) : Objects.Values,
            Schema, systemTypes);
    }

    public int Select(string[] handles, bool zoom)
    {
        Selected = handles.Distinct().Where(Objects.ContainsKey).ToArray();
        Zoom = zoom;
        return Selected.Length;
    }

    public readonly List<string> Symbols = new();
    public int Write(JArray updates) =>
        BobrovWriter.Write(updates, handles => new Transaction(this, handles), () => Schema,
            (batch, handle, name) =>
            {
                if (name != "QF_1P") throw new InvalidOperationException("Нет блока " + name);
                ((Transaction)batch).Symbols.Add(handle + "/" + name);
            });

    private sealed class Transaction : IXDataWriteTransaction
    {
        public readonly List<string> Symbols = new();
        private readonly SampleDrawing drawing;
        private readonly List<EntityDataSnapshot> staged = new();
        public IReadOnlyList<EntityDataSnapshot> Snapshots { get; }
        public Transaction(SampleDrawing drawing, IReadOnlyList<string> handles)
        {
            this.drawing = drawing;
            Snapshots = handles.Select(h => drawing.Objects[h]).ToArray();
        }
        public void Write(EntityDataSnapshot snapshot) { drawing.Writes++; staged.Add(snapshot); }
        public void Commit()
        {
            drawing.Commits++;
            drawing.Symbols.AddRange(Symbols);
            foreach (var item in staged) drawing.Objects[item.Handle] = item;
        }
        public void Dispose() => staged.Clear();
    }
}
