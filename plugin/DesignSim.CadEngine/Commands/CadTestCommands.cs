using Autodesk.AutoCAD.Runtime;
using DesignSim.CadEngine.Models;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(DesignSim.CadEngine.Commands.CadTestCommands))]

namespace DesignSim.CadEngine.Commands;

/// <summary>
/// Standalone AutoCAD test commands for verifying Day 1 Member 2 CAD engine operations
/// independently of the WPF sidebar and Python backend.
/// </summary>
public sealed class CadTestCommands
{
    [CommandMethod("DSLINE")]
    public void TestLine()
    {
        ExecuteCommand("DSLINE", (doc, engine) =>
            engine.CreateLine(doc, new LineParameters(new Point3D(0, 0, 0), new Point3D(100, 50, 0))));
    }

    [CommandMethod("DSRECTANGLE")]
    public void TestRectangle()
    {
        ExecuteCommand("DSRECTANGLE", (doc, engine) =>
            engine.CreateRectangle(doc, new RectangleParameters(new Point3D(0, 0, 0), 100.0, 60.0)));
    }

    [CommandMethod("DSCIRCLE")]
    public void TestCircle()
    {
        ExecuteCommand("DSCIRCLE", (doc, engine) =>
            engine.CreateCircle(doc, new CircleParameters(new Point3D(0, 0, 0), 25.0)));
    }

    [CommandMethod("CREATEBOX")]
    public void TestBox()
    {
        ExecuteCommand("CREATEBOX", (doc, engine) =>
            engine.CreateBox(doc, new BoxParameters(new Point3D(0, 0, 0), 100.0, 60.0, 5.0)));
    }

    [CommandMethod("DSCYLINDER")]
    public void TestCylinder()
    {
        ExecuteCommand("DSCYLINDER", (doc, engine) =>
            engine.CreateCylinder(doc, new CylinderParameters(new Point3D(0, 0, 0), 20.0, 50.0)));
    }

    [CommandMethod("DSEXTRUDE")]
    public void TestExtrude()
    {
        ExecuteCommand("DSEXTRUDE", (doc, engine) =>
            engine.ExtrudeRectangle(
                doc,
                new RectangleParameters(new Point3D(0, 0, 0), 100.0, 60.0),
                10.0));
    }

    [CommandMethod("DSBOOLEAN")]
    public void TestBooleanPlateWithHole()
    {
        ExecuteCommand("DSBOOLEAN", (doc, engine) =>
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

    private static void ExecuteCommand(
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
}
