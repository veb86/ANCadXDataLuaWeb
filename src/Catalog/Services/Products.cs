using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb.Catalog;

// Accessed on the same Idle dispatch thread as the drawing.
public sealed class Products
{
    private readonly string directory;
    private readonly Dictionary<string, string> paths = new();
    private readonly Dictionary<string, (DateTime Stamp, JObject Card)> cards = new();
    private readonly Dictionary<string, DateTime> validated = new();
    private DateTime registryStamp;
    private JArray registry = new();

    public Products(string root) => directory = Path.Combine(root, "data");

    private void Refresh()
    {
        string path = Path.Combine(directory, "system.sqlite");
        if (!File.Exists(path))
        {
            paths.Clear();
            registry.Clear();
            registryStamp = default;
        }
        else if (registryStamp != File.GetLastWriteTimeUtc(path))
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            using var db = new CatalogDb(path, pool:true);
            registry = JArray.FromObject(db.Rows("SELECT code,name,website,kind,version,active,catalogDatabase FROM Manufacturer ORDER BY code"));
            paths.Clear();
            cards.Clear();
            foreach (JObject row in registry)
            {
                var file = Path.GetFullPath(Path.Combine(directory, (string)row["catalogDatabase"]));
                row.Remove("catalogDatabase");
                if (!file.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Путь каталога вне data");
                if ((int)row["active"] == 1) paths.Add((string)row["code"], file);
            }
            registryStamp = stamp;
        }
    }

    public JArray List(bool connected)
    {
        Refresh();
        return new JArray(registry.Where(r => !connected || (int)r["active"] == 1));
    }

    private string FileFor(string code)
    {
        Refresh();
        return code != null && paths.TryGetValue(code, out var path) && File.Exists(path)
            ? path : throw new ArgumentException("Каталог не подключён");
    }

    private CatalogDb Open(string path)
    {
        var db = new CatalogDb(path, pool:true);
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (!validated.TryGetValue(path, out var previous) || previous != stamp)
            {
                var tables = db.Rows("SELECT name FROM sqlite_master WHERE type='table'").Select(t => (string)t["name"]);
                var required = new[] { "Device", "DeviceGeometry", "DeviceParameters", "DeviceBOM",
                    "DeviceCompatibility", "JointConsumption", "FormConsumption" };
                if (Convert.ToInt32(db.Rows("PRAGMA user_version")[0]["user_version"]) != 1 ||
                    required.Except(tables).Any())
                    throw new InvalidDataException("Неизвестная версия структуры каталога");
                validated[path] = stamp;
            }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public JObject Filters(string code)
    {
        using var db = Open(FileFor(code));
        var fields = new JObject();
        foreach (var key in new[] { "family", "series", "deviceType", "coating" })
            fields[key] = new JArray(db.Rows($"SELECT DISTINCT {key} FROM Device WHERE manufacturer=$0 " +
                $"AND active=1 AND {key} IS NOT NULL ORDER BY {key} LIMIT 100",code).Select(row => row[key]));
        return fields;
    }

    public JArray Search(JObject args)
    {
        string code = (string)args["manufacturer"];
        using var db = Open(FileFor(code));
        var values = new List<object> { code };
        string Bind(object value)
        {
            values.Add(value);
            return "$" + (values.Count-1);
        }
        var where = new List<string> { "manufacturer=$0", "active=1" };
        foreach (var field in new[] { "family","series","deviceType","generator","category","coating","material",
                                       "width","height","length","angle","radius","thickness","perforated","article" })
            if (args[field] is JValue v && !string.IsNullOrEmpty(v.ToString()))
                where.Add(field + "=" + Bind(v.Value));
        if (!string.IsNullOrEmpty((string)args["search"]))
        {
            var text = Bind((string)args["search"]);
            where.Add($"(instr(article,{text}) OR instr(name,{text}))");
        }
        if (args["parameters"] is JObject parameters)
            foreach (var f in parameters.Properties())
                where.Add($"id IN (SELECT device FROM DeviceParameters WHERE key={Bind(f.Name)} AND value={Bind(((JValue)f.Value).Value)})");
        if (args["ratings"] is JObject ratings)
            foreach (var field in new[] { "voltage","current","poles","breakingCapacity","tripCurve","mounting" })
                if (ratings[field] is JValue v)
                    where.Add($"id IN (SELECT device FROM ElectricalRatings WHERE {field}={Bind(v.Value)})");
        // Build the tree from all matches, before paging individual branches.
        var levels = new[] { "family", "category", "deviceType" };
        if ((bool?)args["groups"] == true)
        {
            var columns = string.Join(",", levels);
            return JArray.FromObject(db.Rows($"SELECT {columns}, COUNT(*) AS total FROM Device WHERE " +
                string.Join(" AND ", where) + $" GROUP BY {columns} ORDER BY family, category='Лотки' DESC, category, deviceType",
                values.ToArray()));
        }
        if (args["branch"] is JObject branch)
            foreach (var field in levels)
                if (branch[field] is JValue value)
                    where.Add(field + (value.Type == JTokenType.Null ? " IS NULL" : "=" + Bind(value.Value)));
        int limit = Math.Min(100, Math.Max(1, (int?)args["limit"] ?? 25));
        int offset = Math.Max(0, (int?)args["offset"] ?? 0);
        return JArray.FromObject(db.Rows("SELECT *,manufacturer||':'||article AS uid FROM Device WHERE " +
            string.Join(" AND ", where) + $" ORDER BY article LIMIT {limit} OFFSET {offset}", values.ToArray()));
    }

    public JObject Card(string uid)
    {
        var key = (uid ?? "").Split(new[] { ':' }, 2);
        if (key.Length != 2) throw new ArgumentException("Ожидается код производителя и артикул");
        var path = FileFor(key[0]);
        var stamp = File.GetLastWriteTimeUtc(path);
        if (cards.TryGetValue(uid, out var cached) && stamp == cached.Stamp) return cached.Card;
        using var db = Open(path);
        var row = db.Rows("SELECT * FROM Device WHERE manufacturer=$0 AND article=$1", key[0], key[1]).SingleOrDefault()
            ?? throw new ArgumentException("Нет изделия " + uid);
        var card = JObject.FromObject(row);
        card["uid"] = uid;
        JArray Read(string table) => JArray.FromObject(db.Rows("SELECT * FROM " + table + " WHERE device=$0", row["id"]));
        card["parameters"] = Read("DeviceParameters");
        card["geometry"] = Read("DeviceGeometry");
        foreach (JObject g in card["geometry"])
        {
            if (!Uri.TryCreate((string)g["filePath"], UriKind.Absolute, out var url) || url.Scheme != "https")
                g.Remove("filePath");
            g["parameters"] = JObject.Parse((string)g["parameters"] ?? "{}");
        }
        card["bom"] = Read("DeviceBOM");
        card["forming"] = Read("FormConsumption");
        card["joints"] = Read("JointConsumption");
        card["links"] = Read("DeviceCompatibility");
        if (registry.Any(r => (string)r["code"] == key[0] && (string)r["kind"] == "equipment"))
            card["ratings"] = Read("ElectricalRatings");
        if (cards.Count >= 128) cards.Clear();
        cards[uid] = (stamp, card);
        return card;
    }

    private static JToken Field(JObject card, string field)
    {
        if (card[field] is JValue value && value.Type != JTokenType.Null) return value;
        return card["parameters"].FirstOrDefault(p => (string)p["key"] == field && (int)p["verified"] == 1)?["value"];
    }

    public string Check(string from, string to, string type)
    {
        var a = Card(from);
        var b = Card(to);
        var rule = a["links"].SingleOrDefault(r => (string)r["target"] == to && (string)r["type"] == type);
        if (rule == null || (int)a["verified"] != 1 || (int)b["verified"] != 1) return "unknown";
        if ((int)rule["incompatible"] == 1) return "incompatible";
        var fields = JArray.Parse((string)rule["condition"] ?? "[]").Values<string>().ToArray();
        foreach (var field in fields)
        {
            var left = Field(a, field);
            var right = Field(b, field);
            if (left?.Type is null or JTokenType.Null || right?.Type is null or JTokenType.Null) return "unknown";
            if (!JToken.DeepEquals(left,right)) return "incompatible";
        }
        if ((int)rule["verified"] == 1 && !string.IsNullOrWhiteSpace((string)rule["source"])) return "confirmed";
        var construction = new[] { "profile","family","material","coating","connectionType","wireDiameter","perforated","series" };
        return fields.Intersect(construction).Any() && fields.Any(f => f == "width" || f == "height")
            ? "calculated" : "unknown";
    }

    public JArray Accessories(string uid)
    {
        var links = (JArray)Card(uid)["links"].DeepClone();
        foreach (var link in links)
        {
            try
            {
                var target = (string)link["target"];
                link["status"] = Check(uid, target, (string)link["type"]);
                var card = Card(target);
                link["requiresInlet"] = card["parameters"].Any(p => (string)p["key"] == "inletProfiles");
                foreach (var field in new[] { "name", "generator", "verified", "active", "image" })
                    link[field] = card[field];
            }
            catch (ArgumentException) { link["status"] = "unknown"; }
        }
        return links;
    }
}
