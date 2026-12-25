using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ANcadXDataLuaWeb.Shared;
using AutoCADHttp.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb;

internal sealed class CatalogModule : IDisposable
{
    private readonly IpcModule ipc;
    private readonly IIpcService server;
    private readonly ICatalogService catalog;
    private readonly Func<IDrawing> active;
    private readonly LuaPipelineHost lua;
    private readonly string profiles;
    private readonly Dictionary<object, (string Token, PendingChangeDto[] Changes)> pending = new();

    public CatalogModule(IIpcService server, Func<IDrawing> active, ICatalogService catalog,
        LuaPipelineHost lua, string profiles)
    {
        this.server = server;
        this.catalog = catalog;
        this.active = active;
        this.lua = lua;
        this.profiles = profiles;
        ipc = new IpcModule(server, "ANCadCatalog");
        try
        {
            foreach (var name in CatalogRpc.Commands) ipc.RegisterCommand("CATALOG." + name, Dispatch);
        }
        catch { ipc.Dispose(); throw; }
    }

    public void Dispose() => ipc.Dispose();
    public void Close(object document) => pending.Remove(document);

    private IpcMessage Dispatch(IpcMessage request)
    {
        try
        {
            using var reader = new JsonTextReader(new StringReader(request.ParametersJson)) { DateParseHandling = DateParseHandling.None };
            var args = JObject.Load(reader);
            var result = Execute(request.Command.ToUpperInvariant(), args);
            return IpcMessage.CreateResponse(request.Id, JsonConvert.SerializeObject(result));
        }
        catch (Exception ex) { return IpcMessage.CreateError(request.Id, ex.Message); }
    }

    private string ProfileFile(string id, string file)
    {
        if (!Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9_-]+\z")) throw new ArgumentException("Неизвестный профиль.");
        var path = Path.Combine(profiles, id, file);
        return File.Exists(path) ? path : throw new ArgumentException("Нет файла " + file);
    }

    private object Execute(string command, JObject args)
    {
        if (args["database"] is JValue db && db.Type == JTokenType.String && (string)db != catalog.ActivePath)
            throw new InvalidOperationException("База изменена в другом окне. Обновите страницу.");
        switch (command)
        {
            case "CATALOG.SELECT_DB":
                catalog.SelectDatabase((string)args["path"]);
                pending.Clear();
                goto case "CATALOG.LIST_DBS";
            case "CATALOG.LIST_DBS":
                return new { paths = catalog.ListDatabases(), activePath = catalog.ActivePath,
                    profiles = Directory.GetDirectories(profiles).Where(p => File.Exists(Path.Combine(p, "map_catalog.lua")))
                        .Select(Path.GetFileName).OrderBy(p => p) };
            case "CATALOG.GET_TREE": return new { categories = catalog.Tree() };
            case "CATALOG.GET_DEVICES":
                return new { devices = catalog.Devices((long?)args["categoryId"], (long?)args["seriesId"], (string)args["search"]) };
            case "CATALOG.GET_DEVICE": return catalog.Device((long)args["deviceId"]);
            case "CATALOG.SAVE_DEVICE": return catalog.Save(args["device"].ToObject<DeviceDto>());
            case "CATALOG.GET_ENUMS": return new { enums = catalog.Enums() };
            case "CATALOG.SEL_UPDATE":
                catalog.Update(args["items"].ToObject<SelectionItem[]>());
                goto case "CATALOG.SEL_GET";
            case "CATALOG.SEL_GET": return catalog.Selection();
            case "CATALOG.SEL_EXPORT_XLSX":
                var template = (string)args["templateName"];
                return new { downloadUrl = catalog.Export(server.WidgetsDirectory, string.IsNullOrEmpty(template)
                    ? null : ProfileFile(template, "template.xlsx")) };
            case "CATALOG.MAP_TO_DWG":
            {
                var drawing = active();
                var path = ProfileFile((string)args["profileId"], "map_catalog.lua");
                var device = catalog.Device((long)args["deviceId"]);
                var handles = args["handles"]?.ToObject<string[]>();
                if (handles == null || handles.Length == 0 || handles.Any(h => !Regex.IsMatch(h ?? "", @"\A[0-9a-fA-F]{1,16}\z")))
                    throw new ArgumentException("Укажите handles.");
                var entities = drawing.Raw(handles.Select(h => h.ToUpperInvariant()).Distinct().ToArray());
                var changes = lua.Map(path, device, entities);
                var token = Guid.NewGuid().ToString("N");
                pending[drawing.Document] = (token, changes);
                return new { session = token, pendingChanges = changes };
            }
            case "CATALOG.WRITE_TO_DWG":
            {
                var drawing = active();
                if (!pending.TryGetValue(drawing.Document, out var batch) || batch.Token != (string)args["session"])
                    throw new InvalidOperationException("Повторите предпросмотр.");
                int count = drawing.Write(JArray.FromObject(batch.Changes.Select(c =>
                    new { c.handle, id = c.key, c.value, c.block })));
                pending.Remove(drawing.Document);
                return new { updatedEntities = count };
            }
            default: throw new ArgumentException(command);
        }
    }
}
