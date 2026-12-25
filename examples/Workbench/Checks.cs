using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using AcadPaletteSetXData.Core;
using ANcadXDataLuaWeb;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static class Checks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("OK " + name);
    }

    public static async Task Run(string root, string data, PipelineModule module,
        Func<SampleDrawing> current, Action<SampleDrawing> switchTo)
    {
        using var client = new HttpClient { BaseAddress = new Uri(root) };
        async Task<JToken> Rpc(string command, object parameters, string error = null)
        {
            var body = new { id = Guid.NewGuid().ToString("N"), type = "command", command = command.Contains(".") ? command : "XDW_" + command, parameters };
            using var response = await client.PostAsync("rpc",
                new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json"));
            var reply = JObject.Parse(await response.Content.ReadAsStringAsync());
            if ((string)reply["id"] != body.id) throw new Exception("Wrong response id");
            if (error != null)
            {
                var message = (string)reply["error"]?["code"] ?? "";
                Check(reply["error"] != null && message.Contains(error), command + " error " + message);
                return reply;
            }
            return reply["result"] ?? throw new Exception(reply.ToString());
        }

        var drawing = current();
        var profile = "electrical";
        var first = new { profile, scope = "selection" };
        var edit = new { profile, entityId = "1A4F", field = "name", value = "КЛ-11" };
        var group = new[] { "1A4F", "1A50" };
        var source = drawing.Read("modelspace", new System.Collections.Generic.HashSet<string> { "Cable", "Device" });
        Check(source.Count == 20 && (string)source[0]["systemType"] == "Cable" &&
            (double)source[0]["geomLength"] == 12.5 && (string)source[2]["repeats"]["conn"][0]["SL"] == "Л-1" &&
            (string)source[2]["props"]["conn_Feeder"] == "ЩР-1 / Гр. 1" &&
            source[2]["props"]["Load"].Type == JTokenType.Float, "v2 types, schema defaults, geometry, formula, Repeat and filter");
        Check((await Rpc("GET_PROFILES", new {}))["profiles"].Count() == 2, "discover profiles");
        var result = await Rpc("SYNC_FROM_DWG", first);
        var row = result["ui"]["tables"][0]["rows"].Single();
        Check((double)row["amount"] == 20 && (string)row["mark"] == "Кабель Б" &&
            row["handles"].Values<string>().SequenceEqual(group) && (double)row["amps"] == 12, "selection, catalog and aggregation");
        Check((string)result["ui"]["tree"][0]["children"][0]["children"][0]["text"] == "Л-1", "linked tree");
        var token = (string)result["session"];
        await Rpc("SYNC_FROM_DWG", new { profile = "inventory" });
        var reads = drawing.Reads;
        result = await Rpc("UPDATE_STATE", edit);
        Check((int)result["pendingUpdatesCount"] == 2 && drawing.Reads == reads, "RAM edit and profile isolation");
        Check((int)(await Rpc("SELECT_IN_DWG", new { handles = group, zoom = true }))["selected"] == 2 &&
            drawing.Zoom && drawing.Selected.SequenceEqual(group), "selection and zoom");
        switchTo(new SampleDrawing());
        await Rpc("WRITE_TO_DWG", new { profile }, "активный");
        await Rpc("SYNC_FROM_DWG", first);
        await Rpc("SELECT_IN_DWG", new { handles = group, session = token }, "активный");
        switchTo(drawing);

        var script = Path.Combine(data, profile, "formulas.lua");
        var original = File.ReadAllText(script);
        File.WriteAllText(script, "function (");
        await Rpc("UPDATE_STATE", edit, "formulas.lua:(1,");
        File.WriteAllText(script, "\nerror('bad')");
        File.SetLastWriteTimeUtc(script, DateTime.UtcNow.AddMinutes(-1));
        await Rpc("UPDATE_STATE", edit, "formulas.lua:(2,");
        File.WriteAllText(script, original + "\nfunction catalog_mark() return 'hot' end");
        var hotStamp = DateTime.UtcNow.AddMinutes(-3);
        File.SetLastWriteTimeUtc(script, hotStamp);
        result = await Rpc("UPDATE_STATE", edit);
        Check((string)result["ui"]["tables"][0]["rows"][0]["mark"] == "hot", "Lua hot reload");
        File.WriteAllText(script, original);
        File.SetLastWriteTimeUtc(script, hotStamp);
        result = await Rpc("UPDATE_STATE", edit);
        Check((string)result["ui"]["tables"][0]["rows"][0]["mark"] == "hot", "Lua timestamp cache");
        module.Reload();
        var db = Path.Combine(data, profile, "catalog.sqlite");
        result = await Rpc("UPDATE_STATE", edit);
        Check((string)result["ui"]["tables"][0]["rows"][0]["mark"] == "Кабель Б", "forced reload");
        using (var connection = CatalogProvider.Open(db, SqliteOpenMode.ReadWrite))
        using (var sql = connection.CreateCommand())
        {
            sql.CommandText = "UPDATE cables SET mark='new'";
            sql.ExecuteNonQuery();
        }
        File.SetLastWriteTimeUtc(db, DateTime.UtcNow.AddMinutes(-2));
        result = await Rpc("UPDATE_STATE", edit);
        Check((string)result["ui"]["tables"][0]["rows"][0]["mark"] == "new", "catalog hot reload");
        var pipeline = Path.Combine(data, profile, "pipeline.lua");
        var savedPipeline = File.ReadAllText(pipeline);
        File.AppendAllText(pipeline, @"
function on_cell_edited(state)
    state.updates = {}
    local node = {}
    for i = 1, 17 do node = {children = {node}} end
    state.ui.tree = {node}
    return state
end");
        module.Reload();
        await Rpc("UPDATE_STATE", edit, "nesting");
        File.WriteAllText(pipeline, savedPipeline);
        module.Reload();

        var url = (string)(await Rpc("EXPORT_XLSX", new { profile, sheet = "cables" }))["downloadUrl"];
        using (var file = new MemoryStream(await client.GetByteArrayAsync(url)))
        using (var book = new XLWorkbook(file))
        {
            var ws = book.Worksheet("cables");
            Check(ws.Cell("A1").Style.Font.Bold && ws.Cell("A2").GetString() == edit.value &&
                ws.Cell("D2").GetDouble() == 20, "template, typed cells and real download");
        }
        await Rpc("SAVE_SNAPSHOT", new { profile, path = "../bad.sqlite" }, ".sqlite");
        await Rpc("SAVE_SNAPSHOT", new { profile, path = "test.sqlite" });
        using (var connection = CatalogProvider.Open(Path.Combine(data, "snapshots", "test.sqlite"), SqliteOpenMode.ReadOnly))
        using (var sql = connection.CreateCommand())
        {
            sql.CommandText = "SELECT state FROM snapshot";
            var state = JObject.Parse((string)sql.ExecuteScalar());
            Check(state["entities"].Count() == 4 && state["updates"].Count() == 2, "snapshot preserves updates after rejected edit");
        }

        foreach (object value in new object[] { new string('я', 128), false })
        {
            try
            {
                drawing.Write(JArray.FromObject(new[] {
                    new { handle = group[0], id = "CABLE_Name", value = (object)"valid" },
                    new { handle = group[1], id = "CABLE_Name", value }
                }));
                throw new Exception("Invalid update accepted");
            }
            catch (InvalidOperationException) { Check(drawing.Writes == 0, "batch preflight before write"); }
        }
        var before = drawing.Objects[group[1]];
        var padding = Enumerable.Range(1, 65).Select(_ => new DataValue(1000, new string('x', 250)));
        drawing.Objects[group[1]] = new EntityDataSnapshot(before.Handle, before.EntityType,
            before.XData.Append(new DataValue(1001, "OtherApp")).Concat(padding).ToArray(), before.Records);
        await Rpc("UPDATE_STATE", new { profile, edit.entityId, edit.field, value = new string('a', 200) });
        var failed = await Rpc("WRITE_TO_DWG", new { profile });
        Check(failed["errors"].Single().ToString().Contains("16383") && drawing.Writes == 0, "16 KB limit across RegApps");
        drawing.Objects[group[1]] = before;
        await Rpc("UPDATE_STATE", edit);
        var written = await Rpc("WRITE_TO_DWG", new { profile, session = token });
        Check((int)written["updatedEntities"] == 2 && drawing.Commits == 1, "one commit");
        Check((int)(await Rpc("WRITE_TO_DWG", new { profile }))["updatedEntities"] == 0 && drawing.Commits == 1,
            "clear pending on success");
        result = await Rpc("SYNC_FROM_DWG", new { profile });
        Check((string)result["ui"]["tables"][0]["rows"][0]["name"] == edit.value, "readback");
        await CatalogChecks.Run(Rpc, data, drawing, switchTo, client);
        module.Close(drawing);
        await Rpc("UPDATE_STATE", edit, "активный");
    }
}
