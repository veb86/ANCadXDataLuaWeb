using System;
using System.IO;
using System.Linq;
using ANcadXDataLuaWeb.Shared;
using ClosedXML.Excel;

namespace ANcadXDataLuaWeb.Catalog;

public sealed partial class CatalogService
{
    public Specification Selection()
    {
        using var db = new CatalogDb(ActivePath);
        var columns = db.Rows("SELECT * FROM SelDevicesSet ORDER BY sort_order,id");
        var parameters = db.Rows(@"SELECT device_id,parameter_id,effective_value FROM v_DeviceFullParameters
            WHERE device_id IN (SELECT device_id FROM SelDevices)")
            .ToDictionary(p => (p["device_id"], p["parameter_id"]), p => p["effective_value"]);
        var items = db.Rows(@"SELECT d.*,s.device_id,s.quantity,s.note FROM SelDevices s
            JOIN Devices d ON d.id=s.device_id ORDER BY s.sort_order,s.id").Select(row =>
        {
            var cells = new Metadata();
            foreach (var column in columns)
            {
                object value;
                if ((string)column["source_type"] == "parameter")
                    parameters.TryGetValue((row["device_id"], column["parameter_id"]), out value);
                else row.TryGetValue((string)column["column_name"], out value);
                cells[column["id"].ToString()] = value;
            }
            return new SelectionItem { deviceId = (long)row["device_id"], quantity = Convert.ToDouble(row["quantity"]),
                note = (string)row["note"], cells = cells };
        }).ToArray();
        return new Specification { columns = columns, items = items };
    }

    public void Update(SelectionItem[] items)
    {
        using var db = new CatalogDb(ActivePath, true);
        db.Execute("DELETE FROM SelDevices");
        int order = 0;
        foreach (var item in items)
        {
            if (!(item.quantity > 0) || double.IsInfinity(item.quantity))
                throw new ArgumentException("Количество должно быть положительным.");
            db.Execute("INSERT INTO SelDevices(device_id,quantity,note,sort_order) VALUES($0,$1,$2,$3)",
                item.deviceId, item.quantity, item.note, ++order);
        }
        db.Commit();
    }

    public string Export(string widgets, string template)
    {
        var selection = Selection();
        var columns = selection.columns.Where(c => (long?)c["is_visible"] == 1).ToArray();
        using var book = template == null ? new XLWorkbook() : new XLWorkbook(template);
        var sheet = book.Worksheets.FirstOrDefault() ?? book.AddWorksheet("Спецификация");
        for (int i = 0; i < columns.Length; i++)
        {
            sheet.Column(i + 1).Width = 24;
            var header = sheet.Cell(1, i + 1);
            header.Value = (string)columns[i]["caption"];
            header.Style.Font.Bold = true;
            int row = 2;
            foreach (var item in selection.items)
                sheet.Cell(row++, i + 1).Value = XLCellValue.FromObject(item.cells[columns[i]["id"].ToString()]);
        }
        if (string.IsNullOrEmpty(widgets) || Directory.CreateDirectory(widgets).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Проверьте WidgetsDirectory.");
        var dir = Directory.CreateDirectory(Path.Combine(widgets, "_exports"));
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Ссылка на каталог _exports.");
        var file = "catalog_" + Guid.NewGuid().ToString("N") + ".xlsx";
        var path = Path.Combine(dir.FullName, file);
        try
        {
            book.SaveAs(path);
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("Отчёт превышает 8 МБ.");
        }
        catch { File.Delete(path); throw; }
        return "/widgets/_exports/" + file;
    }
}
