using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine;

/// <summary>
/// Compatibility wrapper delegating box generation to <see cref="Geometry3D"/>.
/// </summary>
public sealed class SolidBoxGenerator
{
    private readonly Geometry3D _geometry3D = new();

    public ObjectId CreateBox(
        Document document,
        double length,
        double width,
        double height,
        bool placeCornerAtOrigin = true)
    {
        var origin = placeCornerAtOrigin
            ? new Point3D(0, 0, 0)
            : new Point3D(-length / 2.0, -width / 2.0, -height / 2.0);

        return _geometry3D.CreateBox(document, new BoxParameters(origin, length, width, height)).EntityId;
    }
}
