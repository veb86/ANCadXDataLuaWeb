using ANcadXDataLuaWeb.Shared;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AcadPaletteSetXData.AutoCAD;
using AcadPaletteSetXData.Core;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Newtonsoft.Json.Linq;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace ANcadXDataLuaWeb;

internal sealed class AutoCadDrawing : IDrawing
{
    private readonly Document document = Application.DocumentManager.MdiActiveDocument
        ?? throw new InvalidOperationException("Нет активного документа.");
    public object Document => document;
    private Database Db => document.Database;

    private SchemaSnapshot Schema(Transaction tx) =>
        BobrovDwgReader.Schema(() => AutoCadSchemaNod.Read(tx, Db).ToResult());

    public DwgEntityDto[] Raw(string[] handles)
    {
        using var locked = document.LockDocument();
        using var tx = Db.TransactionManager.StartOpenCloseTransaction();
        var reader = new AutoCadDataReader(tx);
        var schema = Schema(tx);
        return handles.Select(h =>
        {
            var entity = tx.GetObject(Resolve(h), OpenMode.ForRead) as Entity
                ?? throw new InvalidOperationException("Объект не является примитивом.");
            return BobrovDwgReader.Raw(reader.ReadEntity(entity), schema);
        }).ToArray();
    }

    public JArray Read(string scope, ISet<string> systemTypes)
    {
        using var locked = document.LockDocument();
        using var tx = Db.TransactionManager.StartOpenCloseTransaction();
        var reader = new AutoCadDataReader(tx);
        IEnumerable<ObjectId> ids;
        if (scope == "selection")
        {
            var selection = document.Editor.SelectImplied();
            ids = selection.Status == PromptStatus.OK ? selection.Value.GetObjectIds() : Array.Empty<ObjectId>();
        }
        else
        {
            var blocks = (BlockTable)tx.GetObject(Db.BlockTableId, OpenMode.ForRead);
            var model = (BlockTableRecord)tx.GetObject(blocks[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            ids = model.Cast<ObjectId>();
        }

        IEnumerable<EntityDataSnapshot> ReadObjects()
        {
            foreach (var id in ids)
            {
                if (!(tx.GetObject(id, OpenMode.ForRead) is Entity entity)) continue;
                using var buffer = entity.GetXDataForApplication(DrawingNames.RegApp);
                if (buffer != null) yield return reader.ReadEntity(entity);
            }
        }
        var result = BobrovDwgReader.Collect(ReadObjects(), Schema(tx), systemTypes);
        tx.Commit();
        return result;
    }

    private ObjectId Resolve(string handle)
    {
        if (long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)
            && Db.TryGetObjectId(new Handle(number), out var id) && !id.IsNull && id.IsValid && !id.IsErased)
            return id;
        throw new InvalidOperationException("Объект не найден — " + handle);
    }

    public int Write(JArray updates)
    {
        if (!document.Editor.IsQuiescent) throw new InvalidOperationException("Завершите команду AutoCAD.");
        // The release embeds its own Core and exposes the document cache via an internal class.
        // Resolve its public methods before writing, without casting between the two assemblies.
        var caches = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("AcadPaletteSetXData.AutoCAD.AutoCadSchemaCaches"))
            .Where(t => t != null)
            .Select(t => t.GetMethod("ValuesFor").Invoke(null, new object[] { document }))
            .Select(c => (Action<IEnumerable<string>>)Delegate.CreateDelegate(
                typeof(Action<IEnumerable<string>>), c, "Invalidate")).ToArray();

        int count = BobrovWriter.Write(updates, handles => new AutoCadXDataWriteTransaction(
            document, handles, handles.Select(Resolve).ToArray(), ("XDW_WRITE_TO_DWG", "Запись XDATA")),
            () => Schema(Db.TransactionManager.TopTransaction), InsertSymbol);
        foreach (var invalidate in caches) invalidate(updates.Select(u => (string)u["handle"]));
        return count;
    }

    private void InsertSymbol(IXDataWriteTransaction batch, string handle, string name)
    {
        var tx = Db.TransactionManager.TopTransaction;
        var source = (Entity)tx.GetObject(Resolve(handle), OpenMode.ForRead);
        var owner = (BlockTableRecord)tx.GetObject(source.OwnerId, OpenMode.ForWrite);
        var blocks = (BlockTable)tx.GetObject(Db.BlockTableId, OpenMode.ForRead);
        if (!blocks.Has(name)) throw new InvalidOperationException("Нет блока " + name);
        var point = source is BlockReference block ? block.Position : source.GeometricExtents.MinPoint;
        using var symbol = new BlockReference(point, blocks[name]);
        owner.AppendEntity(symbol);
        tx.AddNewlyCreatedDBObject(symbol, true);
    }

    public int Select(string[] handles, bool zoom)
    {
        var editor = document.Editor;
        if (!editor.IsQuiescent) throw new InvalidOperationException("Завершите команду AutoCAD.");
        using var locked = document.LockDocument();
        var ids = handles.Select(Resolve).Distinct().ToArray();
        Extents3d? bounds = null;
        var showModel = zoom && !Db.TileMode && ids.Length != 0;
        using (var tx = Db.TransactionManager.StartOpenCloseTransaction())
        {
            var model = showModel ? ((BlockTable)tx.GetObject(Db.BlockTableId, OpenMode.ForRead))
                [BlockTableRecord.ModelSpace] : ObjectId.Null;
            foreach (var id in ids)
            {
                if (!(tx.GetObject(id, OpenMode.ForRead) is Entity entity))
                    throw new InvalidOperationException("Объект не является примитивом.");
                showModel &= entity.OwnerId == model;
                if (!zoom || !(entity.Bounds is Extents3d extents)) continue;
                if (bounds.HasValue) extents.AddExtents(bounds.Value);
                bounds = extents;
            }
        }
        if (showModel) LayoutManager.Current.CurrentLayout = "Model";
        if (bounds.HasValue) Zoom(bounds.Value);
        editor.SetImpliedSelection(ids);
        editor.UpdateScreen();
        return ids.Length;
    }

    private void Zoom(Extents3d bounds)
    {
        using var view = document.Editor.GetCurrentView();
        bounds.TransformBy((Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)
            * Matrix3d.Displacement(view.Target - Point3d.Origin)
            * Matrix3d.PlaneToWorld(view.ViewDirection)).Inverse());
        var size = bounds.MaxPoint - bounds.MinPoint;
        var aspect = view.Width / view.Height;
        view.CenterPoint = new Point2d(bounds.MinPoint.X + size.X / 2, bounds.MinPoint.Y + size.Y / 2);
        view.Height = Math.Max(view.Height / 20, Math.Max(size.Y, size.X / aspect) * 1.2);
        view.Width = view.Height * aspect;
        document.Editor.SetCurrentView(view);
    }
}
