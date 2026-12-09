using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Bounded interface for allowlisted native parametric CAD operations.
/// </summary>
public interface IFeatureOperation
{
    string OperationType { get; }
    string OutputKind { get; }

    /// <summary>
    /// Executes the operation cleanly inside an active AutoCAD transaction and registers its output in context.
    /// Returns a brief diagnostic message.
    /// </summary>
    string Execute(FeatureDefinition feature, FeatureExecutionContext context);
}
