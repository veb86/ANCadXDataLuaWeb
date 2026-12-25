using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ANcadXDataLuaWeb;
using AutoCADHttp.Http;
using ClosedXML.Excel;

if (args.Length == 1 && args[0] == "--templates")
{
    foreach (var profile in new[] { "electrical", "inventory" })
    {
        using var book = new XLWorkbook();
        foreach (var sheet in profile == "electrical" ? new[] { "cables", "devices" } : new[] { "inventory" })
        {
            var ws = book.AddWorksheet(sheet);
            ws.SheetView.FreezeRows(1);
            ws.Columns(1, 6).Width = 22;
            var header = ws.Range("A1:F1");
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#16324F");
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Font.Bold = true;
        }
        book.SaveAs($"profiles/{profile}/template.xlsx");
    }
    return;
}

bool test = args.Length == 1 && args[0] == "--test";
var data = test ? Directory.CreateTempSubdirectory("xdw-").FullName : Path.GetFullPath("examples/Workbench/bin/demo");
var profiles = Path.GetFullPath("profiles");
var widgets = Path.GetFullPath("web/widgets");
if (test)
{
    widgets = Path.Combine(data, "widgets");
    foreach (string file in Directory.GetFiles(profiles, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(data, Path.GetRelativePath(profiles, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.Copy(file, target);
    }
    profiles = data;
}

try
{
    var drawing = new SampleDrawing();
    using var ipc = new IpcService(Console.WriteLine);
    using var module = new PipelineModule(ipc, () => drawing, profiles, data, Directory.GetCurrentDirectory());
    var router = new ApiRouter("Workbench", "1", ipc.Incoming, widgets, ipc, false);
    using var server = new LocalHttpServer(IPAddress.Loopback, 0, router.HandleAsync, Console.WriteLine);
    server.Start();
    ipc.SetListener(server.ActualPort, router.WidgetsDirectory);
    Console.WriteLine(server.BaseUrl + "widgets/ancad-web/index.html");
    using var stop = new CancellationTokenSource();
    var drain = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            ipc.Drain(32);
            await Task.Delay(10);
        }
    });
    try
    {
        if (test) await Checks.Run(server.BaseUrl, data, module, () => drawing, next => drawing = next);
        else Console.ReadLine();
    }
    finally
    {
        stop.Cancel();
        await drain;
        server.Stop();
    }
}
finally { if (test) Directory.Delete(data, true); }
