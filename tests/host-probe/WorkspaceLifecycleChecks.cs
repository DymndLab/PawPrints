using System.Reflection;
using System.Runtime.CompilerServices;

static class WorkspaceLifecycleChecks
{
    public static void Run(Type mod, Type editorType, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        object? Get(string name) => mod.GetField(name, flags)!.GetValue(null);
        void Set(string name, object? value) => mod.GetField(name, flags)!.SetValue(null, value);

        var close = mod.GetNestedType("EditorClosedPatch", BindingFlags.NonPublic)!.GetMethod("Prefix", flags)!;
        var fields = mod.GetFields(flags).Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
        var saved = fields.Select(f => f.GetValue(null)).ToArray();
        var owner = RuntimeHelpers.GetUninitializedObject(editorType);
        var other = RuntimeHelpers.GetUninitializedObject(editorType);
        var draft = RuntimeHelpers.GetUninitializedObject(mod.GetNestedType("NewDrawingDraft", BindingFlags.NonPublic)!);
        var stageType = mod.GetNestedType("SetupStage", BindingFlags.NonPublic)!;
        try
        {
            // An open setup has no sheet or capture owner until the first render.
            Set("sheet", null);
            Set("sourceEditor", null);
            Set("newDrawing", draft);
            Set("setupStage", Enum.Parse(stageType, "SelectViews"));
            Set("setupGridOpened", true);
            Set("open", true);
            Set("workspaceEditor", owner);
            Set("annotationKeysActive", true);
            Set("spaceHeld", true);

            // A slow census gives the UI another frame. The next frame can
            // finish the same operation, or closing the editor can cancel it.
            Set("enabled", false); // No active native editor for this headless probe.
            var memoryType = mod.Assembly.GetType("Blueprint.Rendering.DrawingMemory", true)!;
            var actionType = mod.GetNestedType("DrawingAction", BindingFlags.NonPublic)!;
            var scanType = mod.GetNestedType("CraftScan", BindingFlags.NonPublic)!;
            var poll = mod.GetMethod("PollScan", flags)!;
            bool finished = false, disposed = false;
            IEnumerable<int> Steps()
            {
                try
                {
                    Thread.Sleep(8);
                    yield return 0;
                    finished = true;
                }
                finally { disposed = true; }
            }
            CancellationTokenSource Queue()
            {
                var lifetime = new CancellationTokenSource();
                var memory = Activator.CreateInstance(memoryType, "generate", -1L, -1L, false, null)!;
                var action = Activator.CreateInstance(actionType, memory, null, (Action)(() => { }), false, lifetime)!;
                var scan = Activator.CreateInstance(scanType, action, Steps().GetEnumerator(), 0L)!;
                Set("pendingScan", scan);
                return lifetime;
            }
            var first = Queue();
            poll.Invoke(null, null);
            check(Get("pendingScan") != null && !finished && !first.IsCancellationRequested,
                "An unfinished craft scan yields a frame and retains its operation");
            poll.Invoke(null, null);
            check(Get("pendingScan") == null && finished && disposed && first.IsCancellationRequested,
                "A completed scan releases its native iterator and retires the operation");
            finished = disposed = false;
            var second = Queue();
            poll.Invoke(null, null);

            close.Invoke(null, [other]);
            check(Get("open") is true && ReferenceEquals(Get("newDrawing"), draft),
                "Disposing an unrelated native editor keeps the current setup open");
            close.Invoke(null, [owner]);
            check(Get("open") is false && Get("workspaceEditor") == null && Get("newDrawing") == null &&
                Get("setupGridOpened") is false && Get("setupStage")!.ToString() == "Choose",
                "Leaving the native editor closes New Drawing even before a sheet exists");
            check(disposed && !finished && second.IsCancellationRequested && Get("pendingScan") == null,
                "Closing the editor cancels an unfinished scan before it can publish");
            check(Get("annotationKeysActive") is false && Get("spaceHeld") is false,
                "Closing a native session releases PawPrints keyboard input");
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++)
                fields[i].SetValue(null, saved[i]);
        }
    }
}
