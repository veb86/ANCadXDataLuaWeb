"""Stage local widget assets and assemble the Release bundle after npm ci and dotnet build."""
import argparse
import hashlib
from pathlib import Path
import re
import shutil
import sys
import subprocess
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile

version = ET.parse("src/ANcadXDataLuaWeb.csproj").findtext("PropertyGroup/Version")
if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version or ""):
    raise SystemExit("Expected a numeric major.minor.patch project version")
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--version", action="version", version=version)
parser.add_argument("--reuse-widgets", action="store_true", help="use output of build.ps1")
parser.add_argument("--widgets", action="store_true", help="only stage browser assets")
parser.add_argument("--external-http", action="store_true", help="only build the plain bundle without AcadHttpServer")
args = parser.parse_args()

widget = Path("web/widgets/ancad-web")
if not args.reuse_widgets:
    vendor = Path("widgets/ancad-web/vendor")
    vendor.mkdir(parents=True, exist_ok=True)
    for package, files in {
        "jquery": ["dist/jquery.min.js", "LICENSE.txt"],
        "tabulator-tables": ["dist/js/tabulator.min.js", "dist/css/tabulator.min.css", "LICENSE"],
        "jstree": ["dist/jstree.min.js", "dist/themes/default/style.min.css",
                   "dist/themes/default/32px.png", "dist/themes/default/40px.png",
                   "dist/themes/default/throbber.gif", "LICENSE-MIT"],
    }.items():
        for file in files:
            name = package + ".LICENSE.txt" if file.startswith("LICENSE") else Path(file).name
            shutil.copyfile(Path("node_modules", package, file), vendor / name)

    subprocess.run(["node", "node_modules/vite/bin/vite.js", "build", "web/app"], check=True)
    shutil.copytree("catalog/graphics", widget / "catalog-assets")
if args.widgets:
    sys.exit()

bundle = Path("dist/ANCadXDataLuaWeb.bundle")
if bundle.exists():
    shutil.rmtree(bundle)
contents = bundle / "Contents"
manifest = ET.parse("bundle/PackageContents.xml")
manifest.getroot().set("AppVersion", version)
if args.external_http:
    for components in manifest.findall("Components"):
        components.remove(components.find("ComponentEntry[@AppName='AcadHttpServer']"))

for folder, output in {
    "AutoCAD2020": Path("src/bin/Release/23.1.0/net48"),
    "AutoCAD2021-2024": Path("src/bin/Release/net48"),
}.items():
    target = contents / folder
    target.mkdir(parents=True)
    for dll in output.glob("*.dll"):
        if args.external_http and dll.name == "AutoCADHttp.dll":
            continue
        shutil.copy(dll, target)
    required = ["ANcadXDataLuaWeb", "AcadPaletteSetXData.Core", "MoonSharp.Interpreter",
                "Microsoft.Data.Sqlite", "ClosedXML", "ANcad.Shared", "ANcad.Catalog"]
    if not args.external_http:
        required.append("AutoCADHttp")
        shutil.copy("bundle/AutoCADHttp.settings.json", target)
    for dll in required:
        if not (target / (dll + ".dll")).is_file():
            raise SystemExit(f"Missing assembly {dll} in {output}")
    native = Path("runtimes/win-x64/native")
    (target / native).mkdir(parents=True)
    shutil.copy(output / native / "e_sqlite3.dll", target / native)

manifest.write(bundle / "PackageContents.xml", encoding="utf-8", xml_declaration=True)
web = contents / "widgets/ancad-web"
shutil.copytree(widget, web)
shutil.copy("BDNEW_ZCAD_v2.sqlite", contents)
shutil.copytree("catalog/graphics", contents / "catalog/graphics")
for path in Path("profiles").iterdir():
    if not path.is_dir():
        continue
    shutil.copytree(path, contents / "profiles" / path.name, ignore=shutil.ignore_patterns("widgets"))
    if (path / "widgets").is_dir():
        shutil.copytree(path / "widgets", web / "profiles" / path.name)
print(bundle)
plain = Path(shutil.make_archive(str(bundle), "zip", bundle.parent, bundle.name))
external = bundle.parent / f"ANCadXDataLuaWeb-external-http-v{version}.zip"
if args.external_http:
    shutil.copyfile(plain, external)
print(plain)

if not args.external_http:
    archive = bundle.parent / f"ANCadXDataLuaWeb-manual-install-v{version}.zip"
    plugins = Path("AppData/Roaming/Autodesk/ApplicationPlugins")
    with ZipFile(archive, "w", ZIP_DEFLATED) as package:
        for name in ("INSTALL.md", "install.cmd", "uninstall.cmd"):
            package.write(Path("installer_manual", name), name)
        for path in sorted(bundle.rglob("*")):
            if path.is_file():
                package.write(path, plugins / path.relative_to(bundle.parent))
    with (bundle.parent / "release-manifest.txt").open("w", encoding="ascii", newline="\n") as manifest:
        for artifact in [archive, external]:
            if artifact.exists():
                with artifact.open("rb") as file:
                    digest = hashlib.file_digest(file, "sha256").hexdigest()
                manifest.write(f"{digest}  {artifact.name}\n")
    print(archive)
