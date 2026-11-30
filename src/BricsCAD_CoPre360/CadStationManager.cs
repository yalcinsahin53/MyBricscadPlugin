using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadCoPre360;

internal static class CadStationManager
{
    public const string LayerName = "COPRE360_CAMERAS";
    public const string BlockName = "_COPRE360_STATION";
    private const string RecordName = "COPRE360_DATA";

    // Legacy v0.1/v0.2 block importer is kept only for backwards compatibility/readability.
    // v0.3 uses TransientOverlayManager and does not create DWG entities.
    public static int Import(Bricscad.ApplicationServices.Document doc, CoPreProject project)
    {
        if (project.CameraCrs == null) throw new InvalidOperationException("Kamera CRS tespit edilmeden istasyon oluşturulamaz.");
        if (project.ProjectCrs == null) throw new InvalidOperationException("Proje CRS tespit edilmeden istasyon oluşturulamaz.");

        var positioned = ProjCrsEngine.TransformStations(project.Stations, project.CameraCrs, project.ProjectCrs);
        var db = doc.Database;
        int count = 0;

        using (doc.LockDocument())
        using (var tr = db.TransactionManager.StartTransaction())
        {
            EnsureLayer(db, tr);
            var blockId = EnsureBlock(db, tr);
            EraseExisting(db, tr);

            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            foreach (var ps in positioned)
            {
                var s = ps.Source;
                var br = new BlockReference(new Point3d(ps.X, ps.Y, ps.Z), blockId)
                {
                    Layer = LayerName,
                    Rotation = Math.PI / 2.0 - s.Heading * Math.PI / 180.0
                };
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);

                WriteData(br, tr, new StationEntityData(
                    project.AutoSolveFolder, s.ImagePath, s.Id, s.GpsTime, s.Heading,
                    project.CameraCrs.Epsg, project.ProjectCrs.Epsg ?? 0, project.ProjectCrs.Name));
                count++;
            }
            tr.Commit();
        }
        return count;
    }

    public static int RemoveLegacyBlocks(Bricscad.ApplicationServices.Document doc)
    {
        int removed = 0;
        using (doc.LockDocument())
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            removed = EraseExisting(doc.Database, tr);
            tr.Commit();
        }
        return removed;
    }

    public static StationEntityData? ReadData(Database db, ObjectId id)
    {
        if (id.IsNull) return null;
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var obj = tr.GetObject(id, OpenMode.ForRead, false);
        if (obj is not BlockReference br || !br.BlockTableRecord.IsValid) return null;
        var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
        if (!btr.Name.Equals(BlockName, StringComparison.OrdinalIgnoreCase)) return null;
        if (br.ExtensionDictionary.IsNull) return null;
        var dict = (DBDictionary)tr.GetObject(br.ExtensionDictionary, OpenMode.ForRead);
        if (!dict.Contains(RecordName)) return null;
        var xr = (Xrecord)tr.GetObject(dict.GetAt(RecordName), OpenMode.ForRead);
        var vals = xr.Data?.AsArray();
        if (vals == null || vals.Length < 7) return null;

        string S(int i) => Convert.ToString(vals[i].Value) ?? "";
        double D(int i) => Convert.ToDouble(vals[i].Value, System.Globalization.CultureInfo.InvariantCulture);
        int I(int i) => Convert.ToInt32(vals[i].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (vals.Length == 7)
            return new StationEntityData(S(0), S(1), S(2), D(3), D(4), I(5), I(5), S(6));
        return new StationEntityData(S(0), S(1), S(2), D(3), D(4), I(5), I(6), S(7));
    }

    private static void WriteData(BlockReference br, Transaction tr, StationEntityData d)
    {
        br.CreateExtensionDictionary();
        var dict = (DBDictionary)tr.GetObject(br.ExtensionDictionary, OpenMode.ForWrite);
        var xr = new Xrecord
        {
            Data = new ResultBuffer(
                new TypedValue((int)DxfCode.Text, d.AutoSolveFolder),
                new TypedValue((int)DxfCode.Text, d.ImagePath),
                new TypedValue((int)DxfCode.Text, d.StationId),
                new TypedValue((int)DxfCode.Real, d.GpsTime),
                new TypedValue((int)DxfCode.Real, d.Heading),
                new TypedValue((int)DxfCode.Int32, d.SourceEpsg),
                new TypedValue((int)DxfCode.Int32, d.TargetEpsg),
                new TypedValue((int)DxfCode.Text, d.TargetCrsName))
        };
        dict.SetAt(RecordName, xr);
        tr.AddNewlyCreatedDBObject(xr, true);
    }

    private static void EnsureLayer(Database db, Transaction tr)
    {
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (lt.Has(LayerName)) return;
        lt.UpgradeOpen();
        var rec = new LayerTableRecord { Name = LayerName };
        lt.Add(rec);
        tr.AddNewlyCreatedDBObject(rec, true);
    }

    private static ObjectId EnsureBlock(Database db, Transaction tr)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(BlockName)) return bt[BlockName];
        bt.UpgradeOpen();
        var btr = new BlockTableRecord { Name = BlockName, Origin = Point3d.Origin };
        var id = bt.Add(btr);
        tr.AddNewlyCreatedDBObject(btr, true);
        void Add(Entity e) { btr.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
        Add(new Circle(Point3d.Origin, Vector3d.ZAxis, 0.35));
        Add(new Line(new Point3d(-0.45, 0, 0), new Point3d(0.45, 0, 0)));
        Add(new Line(new Point3d(0, -0.45, 0), new Point3d(0, 0.45, 0)));
        Add(new Line(Point3d.Origin, new Point3d(0.85, 0, 0)));
        return id;
    }

    private static int EraseExisting(Database db, Transaction tr)
    {
        int removed = 0;
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (tr.GetObject(id, OpenMode.ForRead, false) is not BlockReference br) continue;
            var def = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
            if (!def.Name.Equals(BlockName, StringComparison.OrdinalIgnoreCase)) continue;
            br.UpgradeOpen();
            br.Erase();
            removed++;
        }
        return removed;
    }
}
