namespace ANcadXDataLuaWeb.Shared;

public interface ICatalogService
{
    string ActivePath { get; }
    string[] ListDatabases();
    void SelectDatabase(string path);
    Metadata[] Tree();
    DeviceDto[] Devices(long? categoryId = null, long? seriesId = null, string search = null,
        string categoryCode = null, string code = null);
    DeviceDto Device(long id);
    DeviceDto Save(DeviceDto device);
    Metadata[] Enums();
    Specification Selection();
    void Update(SelectionItem[] items);
    string Export(string widgets, string template);
}

public static class CatalogRpc
{
    public static readonly string[] Commands = {
        "LIST_DBS", "SELECT_DB", "GET_TREE", "GET_DEVICES", "GET_DEVICE", "SAVE_DEVICE",
        "GET_ENUMS", "SEL_GET", "SEL_UPDATE", "SEL_EXPORT_XLSX", "MAP_TO_DWG", "WRITE_TO_DWG"
    };
}
