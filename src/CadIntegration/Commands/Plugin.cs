using System;
using System.Diagnostics;
using System.IO;
using AutoCADHttp;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(ANcadXDataLuaWeb.Plugin))]
[assembly: CommandClass(typeof(ANcadXDataLuaWeb.Plugin))]

namespace ANcadXDataLuaWeb;

public sealed class Plugin : IExtensionApplication
{
    private static PipelineModule module;
    public void Initialize()
    {
        // Both SDK builds share the profiles in Contents.
        var root = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (Path.GetFileName(root) is "AutoCAD2020" or "AutoCAD2021-2024")
            root = Path.GetDirectoryName(root);
        module = new PipelineModule(HttpServerPlugin.Ipc, () => new AutoCadDrawing(),
            Path.Combine(root, "profiles"), Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments), "ANcadXDataLuaWeb"), root);
        Application.DocumentManager.DocumentToBeDestroyed += Closing;
    }

    private static void Closing(object sender, DocumentCollectionEventArgs e) => module.Close(e.Document);

    public void Terminate()
    {
        Application.DocumentManager.DocumentToBeDestroyed -= Closing;
        module?.Dispose();
    }

    [CommandMethod("XDW_WEB", CommandFlags.Modal)]
    public static void Web()
    {
        try
        {
            var ipc = HttpServerPlugin.Ipc;
            if (!ipc.ListeningPort.HasValue) new HttpServerPlugin().HttpStart();
            if (!ipc.ListeningPort.HasValue) throw new InvalidOperationException("Проверьте HTTPSTATUS.");
            if (ipc.WidgetsDirectory == null || !File.Exists(Path.Combine(ipc.WidgetsDirectory, "ancad-web", "index.html")))
                throw new FileNotFoundException("Проверьте widgetsDirectory и установку ancad-web.");
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{ipc.ListeningPort}/widgets/ancad-web/index.html")
                { UseShellExecute = true });
        }
        catch (System.Exception ex) { Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nXDW_WEB — " + ex.Message); }
    }

    [CommandMethod("XDW_RELOAD", CommandFlags.Modal)]
    public static void Reload()
    {
        module.Reload();
        Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nКэши Lua и SQLite очищены.");
    }
}
