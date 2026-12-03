using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine;

/// <summary>
/// Public CAD engine facade exposing reusable native AutoCAD 2D/3D geometry,
/// extrusion, and Boolean operations independent of WPF UI or backend services.
/// </summary>
public sealed class CadEngineService
{
    private readonly Geometry2D _geometry2D = new();
    private readonly Geometry3D _geometry3D = new();
    private readonly ExtrusionService _extrusionService = new();
    private readonly BooleanService _booleanService = new();

    public CadOperationResult CreateLine(Document document, LineParameters parameters) =>
        _geometry2D.CreateLine(document, parameters);

    public CadOperationResult CreateRectangle(Document document, RectangleParameters parameters) =>
        _geometry2D.CreateRectangle(document, parameters);

    public CadOperationResult CreateCircle(Document document, CircleParameters parameters) =>
        _geometry2D.CreateCircle(document, parameters);

    public CadOperationResult CreateBox(Document document, BoxParameters parameters) =>
        _geometry3D.CreateBox(document, parameters);

    /// <summary>
    /// Compatibility overload returning the generated Solid3d ObjectId (default 100 x 60 x 5 mm).
    /// </summary>
    public ObjectId CreateBox(Document document, double length = 100.0, double width = 60.0, double height = 5.0) =>
        _geometry3D.CreateBox(document, new BoxParameters(new Point3D(0, 0, 0), length, width, height)).EntityId;

    public CadOperationResult CreateCylinder(Document document, CylinderParameters parameters) =>
        _geometry3D.CreateCylinder(document, parameters);

    public CadOperationResult ExtrudeProfile(Document document, Curve profile, double height) =>
        _extrusionService.ExtrudeProfile(document, profile, height);

    public CadOperationResult ExtrudeRectangle(Document document, RectangleParameters rectangle, double height) =>
        _extrusionService.ExtrudeRectangle(document, rectangle, height);

    public CadOperationResult CreatePlateWithHole(Document document, PlateWithHoleParameters parameters) =>
        _booleanService.CreatePlateWithHole(document, parameters);

    public CadOperationResult CreateMountingPlate(Document document, MountingPlateParameters parameters) =>
        _booleanService.CreateMountingPlate(document, parameters);

    /// <summary>
    /// Day 1 specification bridge: creates the base envelope solid from validated parameters.
    /// Day 2 expands this into multi-hole mounting plates, brackets, and flanges.
    /// </summary>
    public ObjectId GenerateFromSpecification(Document document, DesignSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(specification);

        if (specification.Parameters.Length is not double length ||
            specification.Parameters.Width is not double width ||
            specification.Parameters.Thickness is not double thickness)
        {
            throw new ArgumentException(
                "Specification must supply positive length, width, and thickness values.",
                nameof(specification));
        }

        return CreateBox(document, length, width, thickness);
    }
}
