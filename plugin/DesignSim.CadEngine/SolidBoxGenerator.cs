using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace DesignSim.CadEngine;

/// <summary>
/// Generates native AutoCAD 3D solid primitives inside ModelSpace using proper
/// document locking and transactions.
/// </summary>
public sealed class SolidBoxGenerator
{
    /// <summary>
    /// Creates a native AutoCAD 3D solid box with dimensions in drawing units (mm).
    /// </summary>
    public ObjectId CreateBox(
        Document document,
        double length,
        double width,
        double height,
        bool placeCornerAtOrigin = true)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (length <= 0 || width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                "Box dimensions (length, width, height) must all be strictly positive.");
        }

        Database db = document.Database;

        using (document.LockDocument())
        using (Transaction tr = db.TransactionManager.StartTransaction())
        {
            var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var modelSpace = (BlockTableRecord)tr.GetObject(
                blockTable[BlockTableRecord.ModelSpace],
                OpenMode.ForWrite);

            var solid = new Solid3d();
            solid.SetDatabaseDefaults(db);
            solid.CreateBox(length, width, height);

            if (placeCornerAtOrigin)
            {
                var displacement = new Vector3d(length / 2.0, width / 2.0, height / 2.0);
                solid.TransformBy(Matrix3d.Displacement(displacement));
            }

            ObjectId solidId = modelSpace.AppendEntity(solid);
            tr.AddNewlyCreatedDBObject(solid, true);
            tr.Commit();

            return solidId;
        }
    }
}

