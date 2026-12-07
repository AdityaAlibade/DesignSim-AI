using Autodesk.AutoCAD.Runtime;
using DesignSim.CadEngine.Models;
using DesignSim.Core.Models;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(DesignSim.CadEngine.Commands.CadTestCommands))]

namespace DesignSim.CadEngine.Commands;

/// <summary>
/// Standalone AutoCAD diagnostic commands for verifying Day 1 & Day 2 Member 2 CAD engine operations
/// independently of the WPF sidebar and Python backend.
/// </summary>
public sealed class CadTestCommands
{
    [CommandMethod("DSLINE")]
    public void TestLine()
    {
        ExecuteOperationCommand("DSLINE", (doc, engine) =>
            engine.CreateLine(doc, new LineParameters(new Point3D(0, 0, 0), new Point3D(100, 50, 0))));
    }

    [CommandMethod("DSRECTANGLE")]
    public void TestRectangle()
    {
        ExecuteOperationCommand("DSRECTANGLE", (doc, engine) =>
            engine.CreateRectangle(doc, new RectangleParameters(new Point3D(0, 0, 0), 100.0, 60.0)));
    }

    [CommandMethod("DSCIRCLE")]
    public void TestCircle()
    {
        ExecuteOperationCommand("DSCIRCLE", (doc, engine) =>
            engine.CreateCircle(doc, new CircleParameters(new Point3D(0, 0, 0), 25.0)));
    }

    [CommandMethod("CREATEBOX")]
    public void TestBox()
    {
        ExecuteOperationCommand("CREATEBOX", (doc, engine) =>
            engine.CreateBox(doc, new BoxParameters(new Point3D(0, 0, 0), 100.0, 60.0, 5.0)));
    }

    [CommandMethod("DSCYLINDER")]
    public void TestCylinder()
    {
        ExecuteOperationCommand("DSCYLINDER", (doc, engine) =>
            engine.CreateCylinder(doc, new CylinderParameters(new Point3D(0, 0, 0), 20.0, 50.0)));
    }

    [CommandMethod("DSEXTRUDE")]
    public void TestExtrude()
    {
        ExecuteOperationCommand("DSEXTRUDE", (doc, engine) =>
            engine.ExtrudeRectangle(
                doc,
                new RectangleParameters(new Point3D(0, 0, 0), 100.0, 60.0),
                10.0));
    }

    [CommandMethod("DSBOOLEAN")]
    public void TestBooleanPlateWithHole()
    {
        ExecuteOperationCommand("DSBOOLEAN", (doc, engine) =>
            engine.CreatePlateWithHole(
                doc,
                new PlateWithHoleParameters(
                    new Point3D(0, 0, 0),
                    Length: 100.0,
                    Width: 60.0,
                    Thickness: 5.0,
                    HoleDiameter: 10.0,
                    HoleCenterX: 50.0,
                    HoleCenterY: 30.0)));
    }

    [CommandMethod("DSPLATE")]
    public void TestRectangularPlate()
    {
        var spec = new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = "ready",
            ModelType = "rectangular_plate",
            Units = "mm",
            Parameters = new DesignParameters
            {
                Length = 100.0,
                Width = 60.0,
                Thickness = 5.0,
            }
        };

        ExecuteGenerationCommand("DSPLATE", spec);
    }

    [CommandMethod("DSMOUNTINGPLATE")]
    public void TestMountingPlate()
    {
        var spec = new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = "ready",
            ModelType = "mounting_plate",
            Units = "mm",
            Parameters = new DesignParameters
            {
                Length = 100.0,
                Width = 60.0,
                Thickness = 5.0,
                HoleCount = 4,
                HoleDiameter = 8.0,
                EdgeOffset = 10.0,
            }
        };

        ExecuteGenerationCommand("DSMOUNTINGPLATE", spec);
    }

    [CommandMethod("DSLBRACKET")]
    public void TestLBracket()
    {
        var spec = new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = "ready",
            ModelType = "l_bracket",
            Units = "mm",
            Parameters = new DesignParameters
            {
                Length = 80.0,
                Width = 50.0,
                Height = 60.0,
                Thickness = 5.0,
            }
        };

        ExecuteGenerationCommand("DSLBRACKET", spec);
    }

    [CommandMethod("DSFLANGE")]
    public void TestCircularFlange()
    {
        var spec = new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = "ready",
            ModelType = "circular_flange",
            Units = "mm",
            Parameters = new DesignParameters
            {
                OuterDiameter = 100.0,
                InnerDiameter = 40.0,
                Thickness = 10.0,
                BoltHoleCount = 4,
                BoltHoleDiameter = 8.0,
                BoltCircleDiameter = 70.0,
            }
        };

        ExecuteGenerationCommand("DSFLANGE", spec);
    }

    [CommandMethod("DSREGENERATE")]
    public void TestRegenerateSelectedSolid()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var promptOpts = new Autodesk.AutoCAD.EditorInput.PromptEntityOptions(
            "\n[DesignSim CAD] Select a DesignSim 3D solid to regenerate (as 100x60x8 mm mounting plate): ");
        promptOpts.SetRejectMessage("\nSelected object must be a 3D Solid.");
        promptOpts.AddAllowedClass(typeof(Autodesk.AutoCAD.DatabaseServices.Solid3d), exactMatch: true);

        var promptRes = doc.Editor.GetEntity(promptOpts);
        if (promptRes.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK)
        {
            doc.Editor.WriteMessage("\n[DesignSim CAD] DSREGENERATE cancelled.\n");
            return;
        }

        var updatedSpec = new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = "ready",
            ModelType = "mounting_plate",
            Units = "mm",
            Material = "aluminium",
            Parameters = new DesignParameters
            {
                Length = 100.0,
                Width = 60.0,
                Thickness = 8.0,
                HoleCount = 4,
                HoleDiameter = 8.0,
                EdgeOffset = 10.0,
            }
        };

        var engine = new CadEngineService();
        CadGenerationResult result = engine.Regenerate(
            doc,
            updatedSpec,
            promptRes.ObjectId,
            new CadGenerationOptions(PreservePlacement: true, PreserveVisualProperties: true, Revision: 2));

        if (!result.Success)
        {
            doc.Editor.WriteMessage(
                $"\n[DesignSim CAD] DSREGENERATE failed [{result.ErrorCode}]: {result.ErrorMessage}\n");
            return;
        }

        string volInfo = result.MeasuredVolume.HasValue ? $" | Measured Volume: {result.MeasuredVolume.Value:F2} mm^3" : string.Empty;
        doc.Editor.WriteMessage(
            $"\n[DesignSim CAD] DSREGENERATE replaced {result.PreviousEntityId} -> {result.EntityId} (PlacementPreserved={result.PlacementPreserved}){volInfo}\n");
    }

    [CommandMethod("DSEXPORT")]
    public void TestExportSelectedSolid()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var promptOpts = new Autodesk.AutoCAD.EditorInput.PromptEntityOptions(
            "\n[DesignSim CAD] Select a DesignSim 3D solid to export as isolated DWG: ");
        promptOpts.SetRejectMessage("\nSelected object must be a 3D Solid.");
        promptOpts.AddAllowedClass(typeof(Autodesk.AutoCAD.DatabaseServices.Solid3d), exactMatch: true);

        var promptRes = doc.Editor.GetEntity(promptOpts);
        if (promptRes.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK)
        {
            doc.Editor.WriteMessage("\n[DesignSim CAD] DSEXPORT cancelled.\n");
            return;
        }

        string fileName = $"designsim_export_{DateTime.Now:yyyyMMdd_HHmmss}.dwg";
        string outputPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName);
        var engine = new CadEngineService();
        CadExportResult exportResult = engine.ExportDesign(
            doc,
            promptRes.ObjectId,
            outputPath,
            CadExportFormat.Dwg,
            overwrite: true);

        if (!exportResult.Success)
        {
            doc.Editor.WriteMessage($"\n[DesignSim CAD] DSEXPORT failed [{exportResult.ErrorCode}]: {exportResult.ErrorMessage}\n");
            return;
        }

        doc.Editor.WriteMessage($"\n[DesignSim CAD] DSEXPORT wrote {exportResult.ExportScope} ({exportResult.Format}) to: {exportResult.OutputPath}\n");
    }

    private static void ExecuteOperationCommand(
        string commandName,
        Func<Autodesk.AutoCAD.ApplicationServices.Document, CadEngineService, CadOperationResult> action)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        try
        {
            var engine = new CadEngineService();
            CadOperationResult result = action(doc, engine);

            string volumeInfo = result.MeasuredVolume.HasValue
                ? $" | Measured Volume: {result.MeasuredVolume.Value:F2} mm^3"
                : string.Empty;

            string expectedInfo = result.ExpectedVolume.HasValue
                ? $" (Expected: {result.ExpectedVolume.Value:F2} mm^3)"
                : string.Empty;

            doc.Editor.WriteMessage(
                $"\n[DesignSim CAD] {commandName}: {result.Summary} ObjectId={result.EntityId}{volumeInfo}{expectedInfo}\n");
        }
        catch (System.Exception ex)
        {
            doc.Editor.WriteMessage($"\n[DesignSim CAD] {commandName} failed: {ex.Message}\n");
        }
    }

    private static void ExecuteGenerationCommand(string commandName, DesignSpecification specification)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var engine = new CadEngineService();
        CadGenerationResult result = engine.Generate(doc, specification);

        if (!result.Success)
        {
            doc.Editor.WriteMessage(
                $"\n[DesignSim CAD] {commandName} failed [{result.ErrorCode}]: {result.ErrorMessage}\n");
            return;
        }

        string volumeInfo = result.MeasuredVolume.HasValue
            ? $" | Measured Volume: {result.MeasuredVolume.Value:F2} mm^3"
            : string.Empty;

        string expectedInfo = result.ExpectedVolume.HasValue
            ? $" (Expected: {result.ExpectedVolume.Value:F2} mm^3)"
            : string.Empty;

        doc.Editor.WriteMessage(
            $"\n[DesignSim CAD] {commandName} ({result.ModelType}): {result.Summary} ObjectId={result.EntityId}{volumeInfo}{expectedInfo}\n");

        foreach (string warning in result.Warnings)
        {
            doc.Editor.WriteMessage($"\n[DesignSim CAD] WARNING ({commandName}): {warning}\n");
        }
    }
}
