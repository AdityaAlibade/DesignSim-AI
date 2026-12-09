using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features.Operations;

internal sealed class ProfileFeatureOperation : IFeatureOperation
{
    private readonly Func<FeatureDefinition, FeatureExecutionContext, Curve> _builder;

    public string OperationType { get; }
    public string OutputKind => "profile";

    public ProfileFeatureOperation(string operationType, Func<FeatureDefinition, FeatureExecutionContext, Curve> builder)
    {
        OperationType = operationType;
        _builder = builder;
    }

    public string Execute(FeatureDefinition feature, FeatureExecutionContext context)
    {
        Curve curve = _builder(feature, context);
        context.RegisterProfile(feature.Id, curve);
        return $"Built closed planar {OperationType} '{feature.Id}'.";
    }
}
