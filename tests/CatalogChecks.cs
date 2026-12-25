using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Newtonsoft.Json.Linq;

static class CatalogChecks
{
    public static async Task Run(Func<string, object, string, Task<JToken>> call, string data,
        SampleDrawing drawing, Action<SampleDrawing> switchTo, HttpClient client)
    {
        void Check(bool ok, string description)
        {
            if (!ok) throw new Exception(description);
            Console.WriteLine("OK " + description);
        }
        Task<JToken> Rpc(string command, object args = null, string error = null) =>
            call("catalog." + command, args ?? new {}, error);

        var root = Path.GetFullPath("BDNEW_ZCAD_v2.sqlite");
        Check((string)(await Rpc("LIST_DBS"))["activePath"] == root, "root catalog");
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(data, "catalogs")).FullName, "copy.sqlite");
        File.Copy(root, path);
        await Rpc("SELECT_DB", new { path = "../copy.sqlite" }, "Неизвестная");
        await Rpc("SELECT_DB", new { path });
        await Rpc("SEL_UPDATE", new { database = root, items = Array.Empty<object>() }, "другом окне");
        var tree = await Rpc("GET_TREE");
        Check(tree["categories"][0]["children"][0]["children"][0]["series"].Any(), "nested series");
        var cards = await Rpc("GET_DEVICES", new { categoryId = 4, seriesId = 2, search = "автомат" });
        var card = cards["devices"].Single();
        Check((int)card["id"] == 2 && (string)card["symbol"]["ugo_svg"] == "catalog-assets/symbols/qf_1p.svg"
            && card["templateParameters"].Count() == 3 && (await Rpc("GET_ENUMS"))["enums"].Count() == 2, "card metadata");
        var item = new { deviceId = 2 };
        card["name"] = "Updated";
        card["parameters"][1]["value"] = 20;
        card["parameters"][2]["enumKey"] = "bad";
        await Rpc("SAVE_DEVICE", new { device = card }, "ключ перечисления");
        Check((string)(await Rpc("GET_DEVICE", item))["name"] != "Updated", "invalid enum rolls back device");
        card["parameters"][2]["enumKey"] = "C";
        var saved = await Rpc("SAVE_DEVICE", new { device = card });
        Check((double)saved["parameters"][1]["value"] == 20, "typed parameter");
        card["id"] = 0;
        card["code"] = "NEW";
        Check((long)(await Rpc("SAVE_DEVICE", new { device = card }))["id"] > 3, "insert device");
        await Rpc("SEL_UPDATE", new { items = new[] { new { deviceId = 2, quantity = 2.5 } } });
        await Rpc("SEL_UPDATE", new { items = new[] { new { deviceId = 99999, quantity = 1 } } }, "FOREIGN KEY");
        Check((double)(await Rpc("SEL_GET"))["items"].Single()["quantity"] == 2.5, "foreign key rollback");
        var url = (string)(await Rpc("SEL_EXPORT_XLSX", new { templateName = "electrical" }))["downloadUrl"];
        using (var stream = new MemoryStream(await client.GetByteArrayAsync(url)))
        using (var book = new XLWorkbook(stream))
            Check(book.Worksheet(1).Cell("A2").GetString() == "Updated" &&
                book.Worksheet(1).Cell("F2").GetDouble() == 2.5, "specification download");

        var map = new { deviceId = 2, profileId = "electrical", handles = new[] { "1a52" } };
        var commits = drawing.Commits;
        var preview = await Rpc("MAP_TO_DWG", map);
        Check(preview["pendingChanges"].Count() == 2 && drawing.Commits == commits, "detached preview");
        var session = new { session = (string)preview["session"] };
        switchTo(new SampleDrawing());
        await Rpc("WRITE_TO_DWG", session, "предпросмотр");
        switchTo(drawing);
        await Rpc("WRITE_TO_DWG", session);
        await Rpc("WRITE_TO_DWG", session, "предпросмотр");
        Check(drawing.Commits == commits + 1 && drawing.Objects["1A52"].XData.Any(v => Equals(v.Value, "Updated")),
            "confirmed once");
        var generic = new { map.deviceId, map.handles, profileId = "catalog_default" };
        Check((await Rpc("MAP_TO_DWG", generic))["pendingChanges"].Count() == 3, "template codes");
        var script = Path.Combine(data, "catalog_default", "map_catalog.lua");
        File.WriteAllText(script, @"function map_catalog(d, es)
            assert(#catalog.get_enums() == 2 and catalog.get_device(d.code).name == 'Updated')
            assert(#catalog.find('SWITCHGEAR', {ELCurrent=20, TripCurve='C'}) == 2)
            assert(es[1].attributes and #es[1].xdata > 0)
            return {{handle=es[1].handle, block=d.symbol.code}} end");
        var symbol = await Rpc("MAP_TO_DWG", generic);
        Check((string)symbol["pendingChanges"][0]["block"] == "QF_1P",
            "script reload, raw data, catalog facade and symbol operation");
        await Rpc("WRITE_TO_DWG", new { session = (string)symbol["session"] });
        Check(drawing.Symbols.Single() == "1A52/QF_1P", "confirmed symbol insertion");
        File.WriteAllText(script, @"function map_catalog(d, es)
            return {{handle=es[1].handle, key='Label', value='rollback'}, {handle=es[1].handle, block='Missing'}} end");
        var mixed = await Rpc("MAP_TO_DWG", generic);
        await Rpc("WRITE_TO_DWG", new { session = (string)mixed["session"] }, "Нет блока");
        Check(drawing.Commits == commits + 2 && drawing.Objects["1A52"].XData.Any(v => Equals(v.Value, "Updated")),
            "symbol failure rolls back field edits");
        File.WriteAllText(script, "function map_catalog() return {{handle='BAD',key='Label',value='x'}} end");
        await Rpc("MAP_TO_DWG", generic, "операция");
        File.WriteAllText(script, "function map_catalog() catalog.find = nil end");
        await Rpc("MAP_TO_DWG", generic, "read-only");
    }
}
