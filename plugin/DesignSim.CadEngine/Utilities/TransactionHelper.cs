using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Reusable AutoCAD document locking, transaction management, and safe disposal utilities.
/// </summary>
public static class TransactionHelper
{
    /// <summary>
    /// Executes an operation inside a locked document and single database transaction,
    /// committing on success and explicitly aborting on any failure so partial entities are never left behind.
    /// </summary>
    public static T ExecuteInModelSpace<T>(
        Document document,
        Func<Database, Transaction, BlockTableRecord, T> action)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(action);

        Database db = document.Database;

        using (document.LockDocument())
        using (Transaction tr = db.TransactionManager.StartTransaction())
        {
            try
            {
                var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)tr.GetObject(
                    blockTable[BlockTableRecord.ModelSpace],
                    OpenMode.ForWrite);

                T result = action(db, tr, modelSpace);
                tr.Commit();
                return result;
            }
            catch
            {
                tr.Abort();
                throw;
            }
        }
    }

    /// <summary>
    /// Appends a newly created entity to ModelSpace and registers it with the active transaction.
    /// </summary>
    public static ObjectId AppendToModelSpace(
        Transaction tr,
        BlockTableRecord modelSpace,
        Entity entity)
    {
        ArgumentNullException.ThrowIfNull(tr);
        ArgumentNullException.ThrowIfNull(modelSpace);
        ArgumentNullException.ThrowIfNull(entity);

        ObjectId id = modelSpace.AppendEntity(entity);
        tr.AddNewlyCreatedDBObject(entity, true);
        return id;
    }

    public static void DisposeCollection(DBObjectCollection? collection)
    {
        if (collection is null)
        {
            return;
        }

        foreach (DBObject obj in collection)
        {
            obj?.Dispose();
        }

        collection.Dispose();
    }
}
