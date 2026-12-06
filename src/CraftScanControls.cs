using Blueprint.Rendering;
using System.Diagnostics;
using KSA;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    sealed record CraftScan(DrawingAction Action, IEnumerator<int> Steps, long Started);
    static CraftScan? pendingScan;

    static void QueueScan(VehicleEditor editor, PageSize page, bool includeInternal, Action<CapturedCraft> complete)
    {
        var action = issuing ?? throw new InvalidOperationException("A craft scan needs a drawing operation.");
        var steps = CraftCapture.Scan(editor, page, RenderMemory.Retained(sheet, basePrint), true, includeInternal,
            action.Lifetime.Token, craft =>
            {
                action.Memory.StageCompleted?.Invoke("Craft scanned");
                complete(craft);
            });
        pendingScan = new(action, steps.GetEnumerator(), Stopwatch.GetTimestamp());
    }

    static void CancelCurrentRender()
    {
        if (pendingScan != null) CancelScan("cancelled");
        else cancellation?.Cancel();
    }

    static void CancelScan(string outcome)
    {
        if (pendingScan is not { } scan) return;
        pendingScan = null;
        scan.Action.Memory.Run(() => { scan.Steps.Dispose(); return true; });
        EndAction(scan.Action, outcome);
        creatingBlank = captureForView = captureForDetail = false;
    }

    static void PollScan()
    {
        if (pendingScan is not { } scan) return;
        if (!open || scan.Action.Key != OperationKey())
        {
            CancelScan("stale");
            return;
        }
        ExecuteDrawing(scan.Action, () =>
        {
            var frame = Stopwatch.StartNew();
            try
            {
                do
                {
                    if (!scan.Steps.MoveNext())
                    {
                        scan.Steps.Dispose();
                        pendingScan = null;
                        return;
                    }
                } while (frame.ElapsedMilliseconds < 4);
            }
            catch (Exception error)
            {
                pendingScan = null;
                scan.Steps.Dispose();
                creatingBlank = captureForView = captureForDetail = false;
                if (error is MemoryRefusal) throw;
                EndAction(scan.Action, "handled failure", error);
                PrintDiagnostics.Error("craft.scan", error);
                ReportCaptureFailure(error.Message);
            }
        });
    }
}
