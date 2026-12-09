using System.Text.Json;

namespace DesignSim.Core.Features;

/// <summary>
/// Safe bounded evaluator for literal scalars, named parameter references,
/// and allowlisted binary arithmetic expressions (add/sub/mul/div). Never runs arbitrary eval().
/// </summary>
public static class FeatureParameter
{
    public const int MaxExpressionDepth = 6;

    public static bool TryResolveDouble(
        object? rawValue,
        IReadOnlyDictionary<string, double> namedParameters,
        out double value,
        out string? errorMessage,
        int depth = 0)
    {
        value = 0.0;
        errorMessage = null;

        if (depth > MaxExpressionDepth)
        {
            errorMessage = $"Parameter expression exceeds maximum depth ({MaxExpressionDepth}).";
            return false;
        }

        if (rawValue is null)
        {
            errorMessage = "Parameter value is null.";
            return false;
        }

        if (rawValue is double d)
        {
            return ValidateFinite(d, out value, out errorMessage);
        }
        if (rawValue is float f)
        {
            return ValidateFinite(f, out value, out errorMessage);
        }
        if (rawValue is int i)
        {
            value = i;
            return true;
        }
        if (rawValue is long l)
        {
            value = l;
            return true;
        }
        if (rawValue is decimal m)
        {
            value = (double)m;
            return true;
        }

        if (rawValue is JsonElement je)
        {
            return TryResolveJsonElement(je, namedParameters, out value, out errorMessage, depth);
        }

        if (rawValue is Dictionary<string, object?> dict)
        {
            if (dict.TryGetValue("parameter_ref", out object? refObj) && refObj is string refName)
            {
                return TryLookupParam(refName, namedParameters, out value, out errorMessage);
            }
            if (dict.TryGetValue("op", out object? opObj) && opObj is string op)
            {
                dict.TryGetValue("left", out object? leftObj);
                dict.TryGetValue("right", out object? rightObj);
                return TryEvalBinary(op, leftObj, rightObj, namedParameters, out value, out errorMessage, depth + 1);
            }
        }

        errorMessage = $"Unsupported parameter value type '{rawValue.GetType().Name}'.";
        return false;
    }

    private static bool TryResolveJsonElement(
        JsonElement el,
        IReadOnlyDictionary<string, double> namedParameters,
        out double value,
        out string? errorMessage,
        int depth)
    {
        value = 0.0;
        errorMessage = null;

        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetDouble(out double num))
            {
                return ValidateFinite(num, out value, out errorMessage);
            }
            errorMessage = "Invalid numeric JSON token.";
            return false;
        }

        if (el.ValueKind == JsonValueKind.Object)
        {
            if (el.TryGetProperty("parameter_ref", out JsonElement refEl) && refEl.ValueKind == JsonValueKind.String)
            {
                return TryLookupParam(refEl.GetString()!, namedParameters, out value, out errorMessage);
            }

            if (el.TryGetProperty("op", out JsonElement opEl) && opEl.ValueKind == JsonValueKind.String &&
                el.TryGetProperty("left", out JsonElement leftEl) &&
                el.TryGetProperty("right", out JsonElement rightEl))
            {
                return TryEvalBinary(opEl.GetString()!, leftEl, rightEl, namedParameters, out value, out errorMessage, depth + 1);
            }
        }

        errorMessage = $"Unsupported JSON value kind '{el.ValueKind}' for numeric parameter.";
        return false;
    }

    private static bool TryLookupParam(
        string paramName,
        IReadOnlyDictionary<string, double> namedParameters,
        out double value,
        out string? errorMessage)
    {
        if (namedParameters.TryGetValue(paramName, out double resolved))
        {
            return ValidateFinite(resolved, out value, out errorMessage);
        }
        value = 0.0;
        errorMessage = $"Referenced parameter '{paramName}' is missing.";
        return false;
    }

    private static bool TryEvalBinary(
        string op,
        object? leftObj,
        object? rightObj,
        IReadOnlyDictionary<string, double> namedParameters,
        out double value,
        out string? errorMessage,
        int depth)
    {
        value = 0.0;
        if (!TryResolveDouble(leftObj, namedParameters, out double left, out errorMessage, depth)) return false;
        if (!TryResolveDouble(rightObj, namedParameters, out double right, out errorMessage, depth)) return false;

        double raw = op.Trim().ToLowerInvariant() switch
        {
            "add" => left + right,
            "sub" or "subtract" => left - right,
            "mul" or "multiply" => left * right,
            "div" or "divide" when Math.Abs(right) > 1e-12 => left / right,
            "div" or "divide" => double.NaN,
            _ => double.NaN
        };

        if (double.IsNaN(raw) || double.IsInfinity(raw))
        {
            errorMessage = $"Expression operator '{op}' produced an invalid result or division by zero.";
            return false;
        }

        value = raw;
        return true;
    }

    private static bool ValidateFinite(double candidate, out double value, out string? errorMessage)
    {
        if (double.IsNaN(candidate) || double.IsInfinity(candidate))
        {
            value = 0.0;
            errorMessage = "Numeric parameter must be finite.";
            return false;
        }
        value = candidate;
        errorMessage = null;
        return true;
    }
}
