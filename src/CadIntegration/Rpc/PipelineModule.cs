using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AutoCADHttp.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ANcadXDataLuaWeb;

internal sealed class Profile
{
    public string Id { get; }
    public string Title { get; }
    public string Directory { get; }
    public ISet<string> SystemTypes { get; }
    public bool HasWidget(string widgets) => widgets != null &&
        File.Exists(Path.Combine(widgets, "ancad-web", "profiles", Id, "index.html"));

    public Profile(string path)
    {
        Directory = path;
        Id = Path.GetFileName(path);
        var config = JObject.Parse(File.ReadAllText(Path.Combine(path, "profile.json")));
        Title = (string)config["title"] ?? Id;
        SystemTypes = new HashSet<string>(config["systemTypes"]?.Values<string>() ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class SessionState
{
    public readonly string Id = Guid.NewGuid().ToString("N");
    private readonly HashSet<string> handles;
    public JObject Data { get; private set; }
    public JArray Updates => (JArray)Data["updates"];

    public SessionState(JArray entities)
    {
        handles = new HashSet<string>(entities.Select(e => (string)e["handle"]));
    }

    public IpcMessage Publish(string requestId, JObject result)
    {
        if (!(result["ui"] is JObject ui) || !(ui["tables"] is JArray)
            || !(ui["tree"] is JArray) || !(ui["diagnostics"] is JArray)
            || !(result["updates"] is JArray updates))
            throw new InvalidDataException("Lua — требуются массивы ui.tree, ui.tables, ui.diagnostics и updates.");
        foreach (var update in updates)
            if (!handles.Contains((string)update["handle"]) || string.IsNullOrEmpty((string)update["id"]) ||
                !(update["value"] is JValue scalar) || scalar.Value == null)
                throw new InvalidDataException("Lua — проверьте handle, id и value в updates.");
        // The server checks nesting and byte limits during response creation. A rejected
        // response must never replace the state the browser last saw.
        var response = IpcMessage.CreateResponse(requestId,
            JsonConvert.SerializeObject(new { ui, pendingUpdatesCount = updates.Count, session = Id }));
        Data = result;
        return response;
    }
}

// AcadHttpServer dispatches all commands sequentially on Application.Idle.
internal sealed class PipelineModule : IDisposable
{
    private readonly IpcModule module;
    private readonly IIpcService ipc;
    private readonly Func<IDrawing> active;
    private readonly string profiles, storage;
    private readonly LuaPipelineHost lua;
    private readonly CatalogModule catalogModule;
    private readonly CatalogProvider catalogs = new();
    private readonly Dictionary<(object Document, string Profile), SessionState> sessions = new();

    public PipelineModule(IIpcService ipc, Func<IDrawing> active, string profiles, string storage, string root)
    {
        this.ipc = ipc;
        this.active = active;
        this.profiles = profiles;
        this.storage = storage;
        module = new IpcModule(ipc, "ANcadXDataLuaWeb");
        try
        {
            var service = new Catalog.CatalogService(root, storage);
            lua = new LuaPipelineHost(service);
            foreach (var name in new[] { "GET_PROFILES", "SYNC_FROM_DWG", "UPDATE_STATE", "WRITE_TO_DWG",
                                         "SELECT_IN_DWG", "EXPORT_XLSX", "SAVE_SNAPSHOT" })
                module.RegisterCommand("XDW_" + name, Dispatch);
            catalogModule = new CatalogModule(ipc, active, service, lua, profiles);
        }
        catch { module.Dispose(); throw; }
    }

    public void Dispose() { catalogModule.Dispose(); module.Dispose(); }
    public void Close(object document)
    {
        catalogModule.Close(document);
        foreach (var key in sessions.Keys.Where(k => k.Document == document).ToArray()) sessions.Remove(key);
    }

    public void Reload()
    {
        lua.Clear();
        catalogs.Clear();
    }

    private IEnumerable<Profile> Profiles() => Directory.EnumerateDirectories(profiles)
        .Where(d => Regex.IsMatch(Path.GetFileName(d), @"\A[A-Za-z0-9_-]+\z") &&
            File.Exists(Path.Combine(d, "profile.json")) && File.Exists(Path.Combine(d, "pipeline.lua")))
        .OrderBy(d => d, StringComparer.Ordinal).Select(d => new Profile(d));

    private IpcMessage Dispatch(IpcMessage request)
    {
        try
        {
            using var reader = new JsonTextReader(new StringReader(request.ParametersJson)) { DateParseHandling = DateParseHandling.None };
            return Execute(request.Id, request.Command.ToUpperInvariant(), JObject.Load(reader));
        }
        catch (Exception error)
        {
            return IpcMessage.CreateError(request.Id, error.Message);
        }
    }

    private IpcMessage Execute(string requestId, string command, JObject args)
    {
        IpcMessage Reply(object result) => IpcMessage.CreateResponse(requestId, JsonConvert.SerializeObject(result));
        if (command == "XDW_GET_PROFILES")
            return Reply(new { profiles = Profiles().Select(p => new { id = p.Id, title = p.Title, widget = p.HasWidget(ipc.WidgetsDirectory) }) });

        var drawing = active();
        string token = (string)args["session"];
        if (command == "XDW_SELECT_IN_DWG")
        {
            if (token != null && !sessions.Any(pair => pair.Key.Document == drawing.Document && pair.Value.Id == token))
                throw StaleSession();
            var handles = args["handles"] as JArray ?? throw new ArgumentException("Ожидается массив handles.");
            return Reply(new { selected = drawing.Select(handles.Values<string>().ToArray(), (bool?)args["zoom"] ?? false) });
        }

        var profile = Profiles().SingleOrDefault(p => p.Id == (string)args["profile"])
            ?? throw new ArgumentException("Неизвестный профиль.");
        var key = (drawing.Document, profile.Id);
        if (command == "XDW_SYNC_FROM_DWG")
        {
            var scope = (string)args["scope"] ?? "modelspace";
            if (scope != "modelspace" && scope != "selection") throw new ArgumentException("Неизвестная область чтения.");
            var entities = drawing.Read(scope, profile.SystemTypes);
            var context = new JObject { ["profile"] = profile.Id, ["scope"] = scope };
            var data = lua.Run(profile.Directory, catalogs.Get(profile.Directory), entities, context);
            var fresh = new SessionState(entities);
            var response = fresh.Publish(requestId, data);
            sessions[key] = fresh;
            return response;
        }
        if (!sessions.TryGetValue(key, out var state) || token != null && state.Id != token) throw StaleSession();

        switch (command)
        {
            case "XDW_UPDATE_STATE":
                var change = new JObject { ["entityId"] = args["entityId"], ["field"] = args["field"], ["value"] = args["value"] };
                var updated = lua.Edit(profile.Directory, catalogs.Get(profile.Directory), state.Data, change);
                return state.Publish(requestId, updated);
            case "XDW_WRITE_TO_DWG":
                try
                {
                    var count = drawing.Write(state.Updates);
                    state.Updates.Clear();
                    return Reply(new { updatedEntities = count, errors = Array.Empty<string>() });
                }
                catch (Exception ex) { return Reply(new { updatedEntities = 0, errors = new[] { ex.Message } }); }
            case "XDW_EXPORT_XLSX":
                return Reply(new { downloadUrl = Storage.Export(ipc.WidgetsDirectory, profile, state.Data, (string)args["sheet"]) });
            case "XDW_SAVE_SNAPSHOT":
                return Reply(new { saved = true, path = Storage.Snapshot(storage, (string)args["path"], profile.Id, state.Data) });
            default: throw new ArgumentException(command);
        }
    }

    private static Exception StaleSession() => new InvalidOperationException("Сначала прочитайте активный чертёж.");
}
