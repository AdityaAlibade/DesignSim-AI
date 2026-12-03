using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Native AutoCAD 2D geometry builders (Line, closed Polyline rectangle, Circle).
/// </summary>
public sealed class Geometry2D
{
    public CadOperationResult CreateLine(Document document, LineParameters parameters)
    {
        GeometryValidator.ValidateLine(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            var start = new Point3d(parameters.Start.X, parameters.Start.Y, parameters.Start.Z);
            var end = new Point3d(parameters.End.X, parameters.End.Y, parameters.End.Z);

            var line = new Line(start, end);
            line.SetDatabaseDefaults(db);

            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, line);
            return new CadOperationResult(
                id,
                "Line",
                $"Created Line from ({start.X}, {start.Y}, {start.Z}) to ({end.X}, {end.Y}, {end.Z}) (length {line.Length:F2} mm).");
        });
    }

    public CadOperationResult CreateRectangle(Document document, RectangleParameters parameters)
    {
        GeometryValidator.ValidateRectangle(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Polyline rect = BuildClosedRectanglePolyline(parameters);
            rect.SetDatabaseDefaults(db);

            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, rect);
            return new CadOperationResult(
                id,
                "Polyline",
                $"Created closed rectangular Polyline {parameters.Length} x {parameters.Width} mm at ({parameters.Origin.X}, {parameters.Origin.Y}, {parameters.Origin.Z}).");
        });
    }

    public CadOperationResult CreateCircle(Document document, CircleParameters parameters)
    {
        GeometryValidator.ValidateCircle(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            var center = new Point3d(parameters.Center.X, parameters.Center.Y, parameters.Center.Z);
            var circle = new Circle(center, Vector3d.ZAxis, parameters.Radius);
            circle.SetDatabaseDefaults(db);

            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, circle);
            return new CadOperationResult(
                id,
                "Circle",
                $"Created Circle at ({center.X}, {center.Y}, {center.Z}) with radius {parameters.Radius} mm.");
        });
    }

    /// <summary>
    /// Builds an in-memory closed planar Polyline rectangle ready for ModelSpace insertion or extrusion.
    /// </summary>
    internal static Polyline BuildClosedRectanglePolyline(RectangleParameters parameters)
    {
        GeometryValidator.ValidateRectangle(parameters);

        double x0 = parameters.Origin.X;
        double y0 = parameters.Origin.Y;
        double x1 = x0 + parameters.Length;
        double y1 = y0 + parameters.Width;

        var polyline = new Polyline(4)
        {
            Elevation = parameters.Origin.Z,
            Normal = Vector3d.ZAxis,
            Closed = true
        };

        polyline.AddVertexAt(0, new Point2d(x0, y0), 0.0, 0.0, 0.0);
        polyline.AddVertexAt(1, new Point2d(x1, y0), 0.0, 0.0, 0.0);
        polyline.AddVertexAt(2, new Point2d(x1, y1), 0.0, 0.0, 0.0);
        polyline.AddVertexAt(3, new Point2d(x0, y1), 0.0, 0.0, 0.0);

        return polyline;
    }
}
