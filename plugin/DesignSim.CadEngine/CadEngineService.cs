using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Generators;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Services;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine;

/// <summary>
/// Public facade for all DesignSim native AutoCAD 2D/3D geometry, extrusion, Boolean,
/// and parametric specification-driven CAD operations.
/// </summary>
public sealed class CadEngineService
{
    private readonly Geometry2D _geometry2D = new();
    private readonly Geometry3D _geometry3D = new();
    private readonly ExtrusionService _extrusionService = new();
    private readonly BooleanService _booleanService = new();
    private readonly RectangularPlateGenerator _plateGenerator = new();
    private readonly MountingPlateGenerator _mountingPlateGenerator = new();
    private readonly CylinderGenerator _cylinderGenerator = new();
    private readonly LBracketGenerator _lBracketGenerator = new();
    private readonly FlangeGenerator _flangeGenerator = new();
    private readonly CadGenerationService _generationService = new();
    private readonly CadExportService _exportService = new();

    public CadOperationResult CreateLine(Document document, LineParameters parameters) =>
        _geometry2D.CreateLine(document, parameters);

    public CadOperationResult CreateRectangle(Document document, RectangleParameters parameters) =>
        _geometry2D.CreateRectangle(document, parameters);

    public CadOperationResult CreateCircle(Document document, CircleParameters parameters) =>
        _geometry2D.CreateCircle(document, parameters);

    public CadOperationResult CreateBox(Document document, BoxParameters parameters) =>
        _geometry3D.CreateBox(document, parameters);

    public ObjectId CreateBox(Document document, double length = 100.0, double width = 60.0, double height = 5.0) =>
        _geometry3D.CreateBox(document, new BoxParameters(new Point3D(0, 0, 0), length, width, height)).EntityId;

    public CadOperationResult CreateRectangularPlate(Document document, RectangularPlateParameters parameters) =>
        _plateGenerator.Generate(document, parameters);

    public CadOperationResult CreateCylinder(Document document, CylinderParameters parameters) =>
        _cylinderGenerator.Generate(document, parameters);

    public CadOperationResult ExtrudeProfile(Document document, Curve profile, double height) =>
        _extrusionService.ExtrudeProfile(document, profile, height);

    public CadOperationResult ExtrudeRectangle(Document document, RectangleParameters rectangle, double height) =>
        _extrusionService.ExtrudeRectangle(document, rectangle, height);

    public CadOperationResult CreatePlateWithHole(Document document, PlateWithHoleParameters parameters) =>
        _booleanService.CreatePlateWithHole(document, parameters);

    public CadOperationResult CreateMountingPlate(Document document, MountingPlateParameters parameters) =>
        _mountingPlateGenerator.Generate(document, parameters);

    public CadOperationResult CreateLBracket(Document document, LBracketParameters parameters) =>
        _lBracketGenerator.Generate(document, parameters);

    public CadOperationResult CreateFlange(Document document, FlangeParameters parameters) =>
        _flangeGenerator.Generate(document, parameters);

    public GeometryValidationResult ValidateSpecification(DesignSpecification? specification) =>
        _generationService.ValidateSpecification(specification);

    public CadGenerationResult Generate(
        Document? document,
        DesignSpecification? specification,
        CadGenerationOptions? options = null) =>
        _generationService.Generate(document, specification, options);

    public CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId = null,
        CadGenerationOptions? options = null) =>
        _generationService.Regenerate(document, specification, previousEntityId, options);

    public CadGenerationResult RestoreRevision(
        Document? document,
        DesignSpecification? historicalSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null) =>
        _generationService.RestoreRevision(document, historicalSpecification, currentEntityId, targetRevision, options);

    public CadGenerationResult UndoLastGeometryChange(
        Document? document,
        DesignSpecification? previousSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null) =>
        _generationService.UndoLastGeometryChange(document, previousSpecification, currentEntityId, targetRevision, options);

    public CadEntityMetadata? TryReadEntityMetadata(Document? document, ObjectId entityId) =>
        _generationService.TryReadEntityMetadata(document, entityId);

    public CadExportResult ExportDesign(
        Document? document,
        ObjectId entityId,
        string outputPath,
        CadExportFormat format = CadExportFormat.Dwg,
        bool overwrite = false) =>
        _exportService.ExportEntity(document, entityId, outputPath, format, overwrite);

    public CadExportResult SaveDrawingAs(
        Document? document,
        string outputPath,
        bool overwrite = false) =>
        _exportService.SaveDrawingAs(document, outputPath, overwrite);

    public ObjectId GenerateFromSpecification(Document document, DesignSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(specification);

        (GeometryValidationResult validation, CadGenerationPlan? plan) = CadSpecificationMapper.TryMap(specification);
        if (!validation.IsValid || plan is null)
        {
            throw new InvalidOperationException(validation.ErrorMessage ?? "Invalid design specification.");
        }

        return _generationService.DispatchPlan(document, plan).EntityId;
    }
}
