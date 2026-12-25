using System;
using System.Globalization;
using System.IO;
using System.Linq;
using ANcadXDataLuaWeb.Shared;

namespace ANcadXDataLuaWeb.Catalog;

public sealed partial class CatalogService : ICatalogService
{
    private readonly string reference, directory;
    public string ActivePath { get; private set; }

    public CatalogService(string root, string storage)
    {
        reference = ActivePath = Path.GetFullPath(Path.Combine(root, "BDNEW_ZCAD_v2.sqlite"));
        directory = Path.GetFullPath(Path.Combine(storage, "catalogs"));
    }

    public string[] ListDatabases() => new[] { reference }.Concat(Directory.Exists(directory) &&
        !File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)
        ? Directory.GetFiles(directory, "*.sqlite").Where(p => Path.GetExtension(p).Equals(".sqlite",
            StringComparison.OrdinalIgnoreCase) && !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
        : Array.Empty<string>()).ToArray();

    public void SelectDatabase(string path)
    {
        if (!ListDatabases().Contains(path)) throw new ArgumentException("Неизвестная база каталога.");
        using var db = new CatalogDb(path);
        db.Rows("SELECT effective_value FROM v_DeviceFullParameters LIMIT 1");
        db.Rows("SELECT quantity FROM SelDevices LIMIT 1");
        db.Rows(@"SELECT c.id,s.id,t.id,ct.id,i.id,fd.id,fs.id,f.id,e.id,ei.id,ss.id
            FROM Categories c,Series s,TemplateParameters t,CadTemplates ct,InsertUGO i,FileDevice fd,
            FileSeries fs,FileType f,Enums e,EnumItems ei,SelDevicesSet ss LIMIT 0");
        ActivePath = path;
    }

    public Metadata[] Tree()
    {
        using var db = new CatalogDb(ActivePath);
        var categories = db.Rows("SELECT * FROM Categories ORDER BY sort_order,id");
        var series = db.Rows("SELECT * FROM Series ORDER BY sort_order,id").ToLookup(s => s["category_id"]);
        var children = categories.ToLookup(c => c["parent_id"]);
        foreach (var category in categories)
        {
            category["series"] = series[category["id"]].ToArray();
            category["children"] = children[category["id"]].ToArray();
        }
        return children[null].ToArray();
    }

    public Metadata[] Enums()
    {
        using var db = new CatalogDb(ActivePath);
        return ReadEnums(db);
    }

    private static Metadata[] ReadEnums(CatalogDb db)
    {
        var enums = db.Rows("SELECT * FROM Enums ORDER BY id");
        var items = db.Rows("SELECT * FROM EnumItems ORDER BY sort_order,id").ToLookup(i => i["enum_id"]);
        foreach (var e in enums) e["items"] = items[e["id"]].ToArray();
        return enums;
    }

    public DeviceDto[] Devices(long? categoryId = null, long? seriesId = null, string search = null,
        string categoryCode = null, string code = null)
    {
        using var db = new CatalogDb(ActivePath);
        var ids = db.Rows(@"WITH RECURSIVE tree(id) AS (
            SELECT id FROM Categories WHERE ($0 IS NULL OR id=$0) AND ($1 IS NULL OR code=$1)
            UNION SELECT c.id FROM Categories c JOIN tree t ON t.id=c.parent_id)
            SELECT id,code,name,model,manufacturer FROM Devices WHERE category_id IN tree
            AND ($2 IS NULL OR series_id=$2) AND ($3 IS NULL OR code=$3) ORDER BY sort_order,id",
            categoryId, categoryCode, seriesId, code);
        var enums = ReadEnums(db);
        return ids.Where(r => string.IsNullOrWhiteSpace(search) ||
            r.Values.Any(v => v?.ToString().IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
            .Select(r => Read(db, (long)r["id"], enums)).ToArray();
    }

    public DeviceDto Device(long id)
    {
        using var db = new CatalogDb(ActivePath);
        return Read(db, id, ReadEnums(db));
    }

    private static DeviceDto Read(CatalogDb db, long id, Metadata[] enums)
    {
        var row = db.Rows(@"SELECT d.*,coalesce(d.template_id,s.default_template_id,c.default_template_id) resolved
            FROM Devices d JOIN Categories c ON c.id=d.category_id LEFT JOIN Series s ON s.id=d.series_id
            WHERE d.id=$0", id).SingleOrDefault() ?? throw new ArgumentException("Изделие не найдено.");
        var template = row["resolved"];
        var card = new DeviceDto {
            id = id, code = (string)row["code"], name = (string)row["name"], model = (string)row["model"],
            manufacturer = (string)row["manufacturer"], unit = (string)row["unit"],
            categoryId = (long)row["category_id"], seriesId = (long?)row["series_id"],
            templateId = (long?)row["template_id"], sortOrder = (long?)row["sort_order"] ?? 0,
            template = db.Rows("SELECT * FROM CadTemplates WHERE id=$0", template).SingleOrDefault(),
            templateParameters = db.Rows("SELECT * FROM TemplateParameters WHERE template_id=$0 ORDER BY sort1,sort2", template),
            files = db.Rows(@"SELECT f.id,f.device_id,NULL series_id,t.code file_type,f.title,f.file_name,f.file_path,f.is_primary
                FROM FileDevice f JOIN FileType t ON t.id=f.file_type_id WHERE device_id=$0
                UNION ALL SELECT f.id,NULL,f.series_id,t.code,f.title,f.file_name,f.file_path,f.is_primary
                FROM FileSeries f JOIN FileType t ON t.id=f.file_type_id WHERE series_id=$1",
                id, row["series_id"])
        };
        card.symbol = db.Rows("SELECT * FROM InsertUGO WHERE id=$0", card.template?["ugo_id"]).SingleOrDefault();
        if (card.symbol != null)
            foreach (var field in new[] { "ugo_svg", "ugo_dxf" })
                if (card.symbol[field] is string file && file.Length > 0)
                    card.symbol[field] = "catalog-assets/symbols/" + Uri.EscapeDataString(Path.GetFileName(file));
        card.parameters = db.Rows(@"SELECT v.*,p.enum_id,d.value_int,d.value_float,d.value_string,d.value_bool
            FROM v_DeviceFullParameters v JOIN Parameters p ON p.id=v.parameter_id
            LEFT JOIN DeviceParameters d ON d.device_id=v.device_id AND d.parameter_id=v.parameter_id
            WHERE v.device_id=$0 ORDER BY v.parameter_id", id).Select(p => new ParameterDto {
                id = (long)p["parameter_id"], code = (string)p["parameter_code"], name = (string)p["parameter_name"],
                unit = (string)p["parameter_unit"], dataType = (string)p["data_type"], enumId = (long?)p["enum_id"],
                enumKey = (string)p["enum_key"], effectiveValue = (string)p["effective_value"],
                value = p["value_int"] ?? p["value_float"] ?? p["value_string"] ??
                    (p["value_bool"] == null ? null : (object)Convert.ToBoolean(p["value_bool"]))
            }).ToArray();
        card.enums = enums.Where(e => card.parameters.Any(p => p.enumId == (long)e["id"])).ToArray();
        return card;
    }

    public DeviceDto Save(DeviceDto device)
    {
        using var db = new CatalogDb(ActivePath, true);
        if (string.IsNullOrWhiteSpace(device.code) || string.IsNullOrWhiteSpace(device.name) ||
            (device.seriesId.HasValue && db.Rows("SELECT id FROM Series WHERE id=$0 AND category_id=$1",
                device.seriesId, device.categoryId).Length == 0))
            throw new ArgumentException("Проверьте код, название и серию.");
        var fields = new object[] { device.categoryId, device.seriesId, device.templateId, device.code, device.name,
            device.manufacturer, device.model, device.unit ?? "шт", device.sortOrder };
        long id = device.id;
        if (id == 0)
        {
            db.Execute(@"INSERT INTO Devices(category_id,series_id,template_id,code,name,manufacturer,model,unit,sort_order)
                VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8)", fields);
            id = (long)db.Rows("SELECT last_insert_rowid() id")[0]["id"];
        }
        else if (db.Execute(@"UPDATE Devices SET category_id=$0,series_id=$1,template_id=$2,code=$3,name=$4,
            manufacturer=$5,model=$6,unit=$7,sort_order=$8 WHERE id=$9", fields.Append((object)id).ToArray()) != 1)
            throw new ArgumentException("Изделие не найдено.");

        foreach (var p in device.parameters ?? Array.Empty<ParameterDto>())
        {
            var definition = db.Rows(@"SELECT data_type,enum_id FROM Parameters p JOIN CategoryParameters c
                ON c.parameter_id=p.id WHERE p.id=$0 AND c.category_id=$1", p.id, device.categoryId).Single();
            object integer = null, number = null, text = null, boolean = null, choice = null;
            var raw = Convert.ToString(p.value, CultureInfo.InvariantCulture);
            if (p.value != null || p.enumKey != null)
                switch (definition["data_type"])
                {
                    case "int": integer = long.Parse(raw, CultureInfo.InvariantCulture); break;
                    case "float":
                        var n = double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                        if (double.IsInfinity(n) || double.IsNaN(n)) throw new FormatException(raw);
                        number = n;
                        break;
                    case "bool": boolean = bool.Parse(raw); break;
                    case "string": text = raw; break;
                    case "enum":
                        choice = db.Rows("SELECT id FROM EnumItems WHERE enum_id=$0 AND key=$1",
                            definition["enum_id"], p.enumKey ?? raw).SingleOrDefault()?["id"]
                            ?? throw new ArgumentException("Недопустимый ключ перечисления.");
                        break;
                    default: throw new ArgumentException("Неизвестный тип параметра.");
                }
            db.Execute(@"INSERT INTO DeviceParameters(device_id,parameter_id,value_int,value_float,value_string,value_bool,value_enum_id)
                VALUES($0,$1,$2,$3,$4,$5,$6) ON CONFLICT(device_id,parameter_id) DO UPDATE SET
                value_int=$2,value_float=$3,value_string=$4,value_bool=$5,value_enum_id=$6",
                id, p.id, integer, number, text, boolean, choice);
        }
        var result = Read(db, id, ReadEnums(db));
        db.Commit();
        return result;
    }
}
