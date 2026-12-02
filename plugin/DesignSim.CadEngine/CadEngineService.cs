using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine;

/// <summary>
/// High-level entry point for converting DesignSim specifications into native AutoCAD 3D solids.
/// </summary>
public sealed class CadEngineService
{
    private readonly SolidBoxGenerator _boxGenerator = new();

    /// <summary>
    /// Generates the Day 1 baseline 3D solid box (default 100 x 60 x 5 mm).
    /// </summary>
    public ObjectId CreateBox(Document document, double length = 100.0, double width = 60.0, double height = 5.0)
    {
        return _boxGenerator.CreateBox(document, length, width, height, placeCornerAtOrigin: true);
    }

    /// <summary>
    /// Builds native AutoCAD geometry from a validated <see cref="DesignSpecification"/>.
    /// Day 1 supports the base solid plate envelope; Day 2+ adds hole subtraction and additional shapes.
    /// </summary>
    public ObjectId GenerateFromSpecification(Document document, DesignSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(specification);

        double length = specification.Parameters.Length ?? 100.0;
        double width = specification.Parameters.Width ?? 60.0;
        double thickness = specification.Parameters.Thickness ?? 5.0;

        return _boxGenerator.CreateBox(document, length, width, thickness, placeCornerAtOrigin: true);
    }
}

