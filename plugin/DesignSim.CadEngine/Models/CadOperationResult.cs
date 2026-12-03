using Autodesk.AutoCAD.DatabaseServices;

namespace DesignSim.CadEngine.Models;

/// <summary>
/// Result of a native AutoCAD geometry operation, carrying the database ObjectId
/// and measured geometric properties where applicable.
/// </summary>
public sealed record CadOperationResult(
    ObjectId EntityId,
    string EntityType,
    string Summary,
    double? MeasuredVolume = null,
    double? ExpectedVolume = null);
