using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Services;

/// <summary>
/// Exports either an isolated DesignSim-owned native Solid3d (via Wblock DWG or DXF)
/// or saves the complete active AutoCAD drawing as DWG.
/// </summary>
public sealed class CadExportService
{
    public CadExportResult ExportEntity(
        Document? document,
        ObjectId entityId,
        string outputPath,
        CadExportFormat format = CadExportFormat.Dwg,
        bool overwrite = false)
    {
        (bool pathOk, string? errCode, string? errMsg, string fullPath) =
            ExportPathValidator.Validate(outputPath, format, overwrite);
        if (!pathOk)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.IsNull ? null : entityId.ToString(),
                ErrorCode: errCode,
                ErrorMessage: errMsg);
        }

        if (document is null)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.IsNull ? null : entityId.ToString(),
                ErrorCode: CadErrorCodes.NoActiveDocument,
                ErrorMessage: "No active AutoCAD document is available for CAD export.");
        }

        if (entityId.IsNull || !entityId.IsValid || entityId.IsErased)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.ToString(),
                ErrorCode: CadErrorCodes.MissingEntity,
                ErrorMessage: $"Entity {entityId} is invalid or erased and cannot be exported.");
        }

        if (entityId.Database != document.Database)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.ToString(),
                ErrorCode: CadErrorCodes.WrongDocument,
                ErrorMessage: $"Entity {entityId} does not belong to active drawing '{document.Name}'.");
        }

        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            using (document.LockDocument())
            {
                Database sourceDb = document.Database;
                using (Transaction tr = sourceDb.TransactionManager.StartTransaction())
                {
                    if (tr.GetObject(entityId, OpenMode.ForRead, openErased: false) is not Entity ent || ent.IsErased)
                    {
                        return new CadExportResult(
                            Success: false,
                            OutputPath: fullPath,
                            Format: format,
                            ExportScope: "SelectedDesignEntity",
                            EntityId: entityId.ToString(),
                            ErrorCode: CadErrorCodes.MissingEntity,
                            ErrorMessage: $"Entity {entityId} was deleted before export.");
                    }

                    tr.Commit();
                }

                var exportIds = new ObjectIdCollection { entityId };
                using Database exportDb = sourceDb.Wblock(exportIds, Point3d.Origin);
                exportDb.Insunits = sourceDb.Insunits;

                if (format == CadExportFormat.Dxf)
                {
                    exportDb.DxfOut(fullPath, 16, DwgVersion.Current);
                }
                else
                {
                    exportDb.SaveAs(fullPath, DwgVersion.Current);
                }
            }

            return new CadExportResult(
                Success: true,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.ToString(),
                ErrorCode: null,
                ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: format,
                ExportScope: "SelectedDesignEntity",
                EntityId: entityId.ToString(),
                ErrorCode: CadErrorCodes.ExportFailed,
                ErrorMessage: $"Failed to export native CAD entity: {ex.Message}");
        }
    }

    public CadExportResult SaveDrawingAs(
        Document? document,
        string outputPath,
        bool overwrite = false)
    {
        (bool pathOk, string? errCode, string? errMsg, string fullPath) =
            ExportPathValidator.Validate(outputPath, CadExportFormat.Dwg, overwrite);
        if (!pathOk)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: CadExportFormat.Dwg,
                ExportScope: "EntireDrawing",
                EntityId: null,
                ErrorCode: errCode,
                ErrorMessage: errMsg);
        }

        if (document is null)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: CadExportFormat.Dwg,
                ExportScope: "EntireDrawing",
                EntityId: null,
                ErrorCode: CadErrorCodes.NoActiveDocument,
                ErrorMessage: "No active AutoCAD document is available to save.");
        }

        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            using (document.LockDocument())
            {
                document.Database.SaveAs(fullPath, DwgVersion.Current);
            }

            return new CadExportResult(
                Success: true,
                OutputPath: fullPath,
                Format: CadExportFormat.Dwg,
                ExportScope: "EntireDrawing",
                EntityId: null,
                ErrorCode: null,
                ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new CadExportResult(
                Success: false,
                OutputPath: fullPath,
                Format: CadExportFormat.Dwg,
                ExportScope: "EntireDrawing",
                EntityId: null,
                ErrorCode: CadErrorCodes.ExportFailed,
                ErrorMessage: $"Failed to save active drawing as DWG: {ex.Message}");
        }
    }
}
