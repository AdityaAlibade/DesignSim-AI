using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Services;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine.Validation;

/// <summary>
/// Pure C# validation service interface for validating specifications and typed geometry parameters.
/// </summary>
public interface IGeometryValidationService
{
    GeometryValidationResult Validate(DesignSpecification? specification);
}

/// <summary>
/// Default validation service backed by CadSpecificationMapper and GeometryValidator.
/// </summary>
public sealed class GeometryValidationService : IGeometryValidationService
{
    public GeometryValidationResult Validate(DesignSpecification? specification)
    {
        (GeometryValidationResult validation, _) = CadSpecificationMapper.TryMap(specification);
        return validation;
    }
}
