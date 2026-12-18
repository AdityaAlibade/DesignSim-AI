using DesignSim.CadEngine.Features.Operations;
using Autodesk.AutoCAD.DatabaseServices;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Strict allowlist registry mapping canonical FeatureType names to compiled C# handlers.
/// Zero reflection, zero dynamic code generation, zero unvalidated dispatch.
/// </summary>
public sealed class FeatureOperationRegistry
{
    private readonly Dictionary<string, IFeatureOperation> _operations = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> RegisteredTypes => _operations.Keys;

    public void Register(IFeatureOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        _operations[operation.OperationType] = operation;
    }

    public bool TryGetOperation(string? operationType, out IFeatureOperation? operation)
    {
        operation = null;
        return !string.IsNullOrWhiteSpace(operationType) && _operations.TryGetValue(operationType, out operation);
    }

    public static FeatureOperationRegistry CreateDefault()
    {
        var registry = new FeatureOperationRegistry();

        // Profiles & Helical Curves (8)
        registry.Register(new ProfileFeatureOperation("rectangle_profile", ProfileBuilder.BuildRectangle));
        registry.Register(new ProfileFeatureOperation("circle_profile", ProfileBuilder.BuildCircle));
        registry.Register(new ProfileFeatureOperation("polygon_profile", ProfileBuilder.BuildRegularPolygon));
        registry.Register(new ProfileFeatureOperation("explicit_polygon_profile", ProfileBuilder.BuildExplicitPolygon));
        registry.Register(new ProfileFeatureOperation("rounded_rectangle_profile", ProfileBuilder.BuildRoundedRectangle));
        registry.Register(new ProfileFeatureOperation("slot_profile", ProfileBuilder.BuildSlotProfile));
        registry.Register(new ProfileFeatureOperation("involute_gear_profile", ProfileBuilder.BuildInvoluteGearProfile));
        registry.Register(new ProfileFeatureOperation("helix_path", ProfileBuilder.BuildHelixPath));

        // Solids & Primitives (8)
        registry.Register(new ExtrudeFeatureOperation());
        registry.Register(new RevolveFeatureOperation());
        registry.Register(new SweepFeatureOperation());
        registry.Register(new BoxSolidFeatureOperation());
        registry.Register(new CylinderSolidFeatureOperation());
        registry.Register(new ConeSolidFeatureOperation());
        registry.Register(new SphereSolidFeatureOperation());
        registry.Register(new HollowBoxFeatureOperation());

        // Booleans & Cutouts (7)
        registry.Register(new BooleanFeatureOperation("boolean_union", BooleanOperationType.BoolUnite));
        registry.Register(new BooleanFeatureOperation("boolean_subtract", BooleanOperationType.BoolSubtract));
        registry.Register(new BooleanFeatureOperation("boolean_intersect", BooleanOperationType.BoolIntersect));
        registry.Register(new HoleFeatureOperation());
        registry.Register(new HolePatternFeatureOperation());
        registry.Register(new RectangularCutoutFeatureOperation());
        registry.Register(new SlotFeatureOperation());

        // Patterns, Edge Modifiers, Threads & Transforms (8)
        registry.Register(new LinearPatternFeatureOperation());
        registry.Register(new RectangularPatternFeatureOperation());
        registry.Register(new CircularPatternFeatureOperation());
        registry.Register(new ChamferFeatureOperation());
        registry.Register(new FilletFeatureOperation());
        registry.Register(new ExternalThreadFeatureOperation());
        registry.Register(new InternalThreadFeatureOperation());
        registry.Register(new TransformFeatureOperation());

        return registry;
    }
}
