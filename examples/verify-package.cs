// Run from the repository root with .NET 10 after python package.py.
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

const string bundle = "ANCadXDataLuaWeb.bundle";
const string relative = "Autodesk/ApplicationPlugins/" + bundle;
var version = XDocument.Load("src/ANcadXDataLuaWeb.csproj").Descendants("Version").Single().Value;
var external = args.Contains("--external-http");
var name = external ? $"{bundle}.zip" : $"ANCadXDataLuaWeb-manual-install-v{version}.zip";
var zip = Path.Combine("dist", name);
var temp = Directory.CreateTempSubdirectory("ANCad test (x64) ");
try
{
    var archive = Path.Combine(temp.FullName, "archive");
    var prefix = external ? bundle : "AppData/Roaming/" + relative;
    using (var package = ZipFile.OpenRead(zip))
    {
        // Check the exact name even on case-insensitive Windows volumes.
        Check(package.GetEntry(prefix + "/PackageContents.xml") != null, prefix);
        foreach (var entry in package.Entries)
            Check(entry.FullName.StartsWith(prefix + "/", StringComparison.Ordinal) ||
                (!external && entry.FullName is "INSTALL.md" or "install.cmd" or "uninstall.cmd"), entry.FullName);
        package.ExtractToDirectory(archive);
    }
    var root = Path.Combine(archive, prefix);
    if (!external)
    {
        using var stream = File.OpenRead(zip);
        var digest = Convert.ToHexStringLower(SHA256.HashData(stream));
        Check(File.ReadAllLines("dist/release-manifest.txt").Contains($"{digest}  {name}"), "SHA-256");
        foreach (var file in new[] { "INSTALL.md", "install.cmd", "uninstall.cmd" })
            Require(archive, file);
        if (OperatingSystem.IsWindows()) TestScripts(archive, root);
    }

    var manifest = XElement.Load(Require(root, "PackageContents.xml"));
    Check((string?)manifest.Attribute("AppVersion") == version, "AppVersion");
    var groups = manifest.Elements("Components").ToArray();
    Check(groups.Length == 2, "Expected two SDK ranges");
    foreach (var (folder, min, max) in new[] {
        ("AutoCAD2020", "R23.1", "R23.1"), ("AutoCAD2021-2024", "R24.0", "R24.3") })
    {
        var group = groups.Single(g => (string?)g.Element("RuntimeRequirements")?.Attribute("SeriesMin") == min);
        var runtime = group.Element("RuntimeRequirements")!;
        Check((string?)runtime.Attribute("SeriesMax") == max && (string?)runtime.Attribute("OS") == "Win64"
            && (string?)runtime.Attribute("Platform") == "AutoCAD*", folder);
        var entries = group.Elements("ComponentEntry").Reverse().ToArray(); // AutoCAD loads bottom up.
        var modules = external ? new[] { "ANcadXDataLuaWeb.dll" } : new[] { "AutoCADHttp.dll", "ANcadXDataLuaWeb.dll" };
        Check(entries.Length == modules.Length, "Module count");
        for (int i = 0; i < modules.Length; i++)
        {
            var path = $"./Contents/{folder}/{modules[i]}";
            Check((string?)entries[i].Attribute("ModuleName") == path &&
                (string?)entries[i].Attribute("LoadOnAutoCADStartup") == "True", path);
            CheckAssembly(Require(root, path), min[1..]);
        }
        Check(entries[^1].Descendants("Command").Select(c => (string?)c.Attribute("Global"))
            .ToHashSet().SetEquals(["XDW_WEB", "XDW_RELOAD"]), "Commands");

        var bin = Path.Combine(root, "Contents", folder);
        foreach (var file in new[] { "ANcad.Catalog.dll", "ANcad.Shared.dll", "AcadPaletteSetXData.Core.dll", "NCalc.dll", "MoonSharp.Interpreter.dll",
            "Newtonsoft.Json.dll", "ClosedXML.dll", "Microsoft.Data.Sqlite.dll", "SQLitePCLRaw.batteries_v2.dll",
            "SQLitePCLRaw.provider.dynamic_cdecl.dll", "runtimes/win-x64/native/e_sqlite3.dll" })
            Require(bin, file);
        var settings = Path.Combine(bin, "AutoCADHttp.settings.json");
        if (external)
            Check(!File.Exists(settings) && !File.Exists(Path.Combine(bin, "AutoCADHttp.dll")), "External HTTP");
        else
        {
            using var json = JsonDocument.Parse(File.ReadAllText(settings));
            var config = json.RootElement;
            Check(config.GetProperty("address").GetString() == "127.0.0.1" &&
                config.GetProperty("port").GetInt32() == 0 &&
                config.GetProperty("widgetsDirectory").GetString() == "../widgets", "HTTP settings");
        }
    }
    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        Check(Path.GetFileName(file).ToLowerInvariant() is not ("acmgd.dll" or "acdbmgd.dll" or "accoremgd.dll"), file);
    Require(root, "Contents/BDNEW_ZCAD_v2.sqlite");
    Require(root, "Contents/catalog/graphics/symbols/qf_1p.dxf");
    Require(root, "Contents/widgets/ancad-web/catalog-assets/symbols/qf_1p.svg");
    foreach (var file in new[] { "index.html", "app.js", "app.css", "vendor/jquery.min.js", "vendor/jstree.min.js",
        "vendor/style.min.css", "vendor/tabulator.min.js", "vendor/tabulator.min.css" })
        Require(root, "Contents/widgets/ancad-web/" + file);
    foreach (var file in Directory.EnumerateFiles("profiles", "*", SearchOption.AllDirectories))
        if (!file.Split(Path.DirectorySeparatorChar).Contains("widgets"))
            Require(root, "Contents/" + file);
    Console.WriteLine($"Verified {name}");
}
finally
{
    temp.Delete(true);
}

static void Check(bool ok, string detail)
{
    if (!ok) throw new InvalidDataException(detail);
}

static string Require(string directory, string file)
{
    var path = Path.Combine(directory, file);
    Check(new FileInfo(path) is { Exists: true, Length: > 0 }, path);
    return path;
}

void CheckAssembly(string path, string sdk)
{
    using var pe = new PEReader(File.OpenRead(path));
    Check(pe.PEHeaders.CoffHeader.Machine == Machine.Amd64, path);
    var metadata = pe.GetMetadataReader();
    var core = metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
        .Single(a => metadata.GetString(a.Name).Equals("AcCoreMgd", StringComparison.OrdinalIgnoreCase));
    Check(core.Version.ToString(2) == sdk, $"Wrong AutoCAD SDK in {path}");
    if (path.EndsWith("ANcadXDataLuaWeb.dll"))
        Check(metadata.GetAssemblyDefinition().Version.ToString(3) == version, "Plugin version");
}

void TestScripts(string archive, string source)
{
    var profile = Path.Combine(temp.FullName, "Roaming");
    var target = Path.Combine(profile, relative);
    void Run(string script, int expected)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/d /c {script}.cmd /quiet")
            { WorkingDirectory = archive, UseShellExecute = false };
        start.Environment["APPDATA"] = profile;
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Check(process.ExitCode == expected, $"{script} returned {process.ExitCode}");
    }

    Run("install", 0);
    var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(source, f)).ToArray();
    Check(Directory.EnumerateFiles(profile, "*", SearchOption.AllDirectories).Count() == files.Length, "Extra files");
    foreach (var file in files)
        Check(File.ReadAllBytes(Path.Combine(source, file)).SequenceEqual(File.ReadAllBytes(Require(target, file))), file);
    var custom = Path.Combine(target, "Contents/profiles/inventory/pipeline.lua");
    File.WriteAllText(custom, "-- custom");
    Run("install", 1);
    Check(File.ReadAllText(custom) == "-- custom", "Profile overwritten");
    var sibling = Path.Combine(profile, "Autodesk/ApplicationPlugins/other.bundle");
    Directory.CreateDirectory(sibling);
    Run("uninstall", 0);
    Check(!Directory.Exists(target) && Directory.Exists(sibling), "Removal scope");
    Console.WriteLine("Verified Windows installation and removal under temporary APPDATA");
}
