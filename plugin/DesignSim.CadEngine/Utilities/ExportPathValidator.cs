using System.IO;
using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Pure C# validation for native CAD export paths, file formats, and overwrite safety.
/// </summary>
public static class ExportPathValidator
{
    public static (bool IsValid, string? ErrorCode, string? ErrorMessage, string NormalizedPath) Validate(
        string? outputPath,
        CadExportFormat format,
        bool overwrite,
        bool? overrideTargetExists = null)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return (false, CadErrorCodes.ExportFailed, "Export output path cannot be empty.", string.Empty);
        }

        string trimmed = outputPath.Trim();
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(trimmed);
        }
        catch (Exception ex)
        {
            return (false, CadErrorCodes.ExportFailed, $"Invalid export file path: {ex.Message}", string.Empty);
        }

        string expectedExt = format == CadExportFormat.Dxf ? ".dxf" : ".dwg";
        if (!string.Equals(Path.GetExtension(fullPath), expectedExt, StringComparison.OrdinalIgnoreCase))
        {
            return (
                false,
                CadErrorCodes.ExportFailed,
                $"Export path extension must match format '{expectedExt}' (received '{fullPath}').",
                fullPath);
        }

        if (Directory.Exists(fullPath))
        {
            return (
                false,
                CadErrorCodes.ExportFailed,
                $"Target export path points to an existing directory: '{fullPath}'.",
                fullPath);
        }

        bool exists = overrideTargetExists ?? File.Exists(fullPath);
        if (exists && !overwrite)
        {
            return (
                false,
                CadErrorCodes.ExportFailed,
                $"Target export file already exists and overwrite is disabled: '{fullPath}'.",
                fullPath);
        }

        return (true, null, null, fullPath);
    }
}
