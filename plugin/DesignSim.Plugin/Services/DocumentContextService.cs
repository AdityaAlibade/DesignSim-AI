using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Autodesk.AutoCAD.ApplicationServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DesignSim.Plugin.Services;

/// <summary>
/// Lightweight snapshot of the active drawing context without leaking unmanaged AutoCAD handles into WPF view models.
/// </summary>
public sealed record ActiveDrawingInfo(
    bool HasActiveDocument,
    string DocumentKey,
    string DocumentName);

/// <summary>
/// Provides the active CAD drawing identity and change notifications so per-document design contexts stay isolated.
/// </summary>
public interface IDocumentContextProvider : IDisposable
{
    ActiveDrawingInfo GetActiveDrawing();
    event EventHandler<ActiveDrawingInfo>? ActiveDrawingChanged;
    event EventHandler<string>? DrawingClosed;
}

/// <summary>
/// AutoCAD-backed document context provider subscribing safely to DocumentManager lifecycle events.
/// </summary>
public sealed class AutoCadDocumentContextProvider : IDocumentContextProvider
{
    private static long _documentInstanceCounter;
    private static readonly ConcurrentDictionary<long, string> ActivePointerKeys = new();
    private bool _subscribed;

    public AutoCadDocumentContextProvider()
    {
        TrySubscribe();
    }

    public event EventHandler<ActiveDrawingInfo>? ActiveDrawingChanged;
    public event EventHandler<string>? DrawingClosed;

    public ActiveDrawingInfo GetActiveDrawing()
    {
        try
        {
            Document? doc = AcApp.DocumentManager?.MdiActiveDocument;
            return ToInfo(doc);
        }
        catch
        {
            return new ActiveDrawingInfo(false, "no-active-drawing", "No active drawing");
        }
    }

    public static string ComputeDocumentKey(Document doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        long ptr = doc.UnmanagedObject.ToInt64();
        if (ptr != 0)
        {
            return ActivePointerKeys.GetOrAdd(ptr, p =>
            {
                long seq = Interlocked.Increment(ref _documentInstanceCounter);
                return $"doc-{p:X}-{seq}";
            });
        }
        return $"doc-{doc.Name}";
    }

    private static string ReleaseDocumentKey(Document doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        long ptr = doc.UnmanagedObject.ToInt64();
        if (ptr != 0 && ActivePointerKeys.TryRemove(ptr, out string? existing))
        {
            return existing;
        }
        return ComputeDocumentKey(doc);
    }

    private static ActiveDrawingInfo ToInfo(Document? doc)
    {
        if (doc is null)
        {
            return new ActiveDrawingInfo(false, "no-active-drawing", "No active drawing");
        }

        string key = ComputeDocumentKey(doc);
        string displayName = string.IsNullOrWhiteSpace(doc.Name)
            ? "Untitled Drawing"
            : Path.GetFileName(doc.Name);
        return new ActiveDrawingInfo(true, key, displayName);
    }

    private void TrySubscribe()
    {
        if (_subscribed)
        {
            return;
        }

        try
        {
            var manager = AcApp.DocumentManager;
            if (manager is null)
            {
                return;
            }

            manager.DocumentActivated += OnDocumentActivated;
            manager.DocumentCreated += OnDocumentCreated;
            manager.DocumentToBeDestroyed += OnDocumentToBeDestroyed;
            _subscribed = true;
        }
        catch
        {
            // Host-independent test mode may not have AutoCAD DocumentManager initialized.
        }
    }

    private void OnDocumentCreated(object sender, DocumentCollectionEventArgs e)
    {
        if (e.Document is not null)
        {
            ActiveDrawingChanged?.Invoke(this, ToInfo(e.Document));
        }
    }

    private void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
    {
        ActiveDrawingChanged?.Invoke(this, ToInfo(e.Document));
    }

    private void OnDocumentToBeDestroyed(object sender, DocumentCollectionEventArgs e)
    {
        if (e.Document is not null)
        {
            string key = ReleaseDocumentKey(e.Document);
            DrawingClosed?.Invoke(this, key);
        }
    }

    public void Dispose()
    {
        if (!_subscribed)
        {
            return;
        }

        try
        {
            var manager = AcApp.DocumentManager;
            if (manager is not null)
            {
                manager.DocumentActivated -= OnDocumentActivated;
                manager.DocumentCreated -= OnDocumentCreated;
                manager.DocumentToBeDestroyed -= OnDocumentToBeDestroyed;
            }
        }
        catch
        {
            // Ignore shutdown cleanup errors.
        }
        finally
        {
            _subscribed = false;
        }
    }
}
