using System.Reflection;

static class SelectionChecks
{
    public static void Run(Type modType, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        object? Get(string name) => modType.GetField(name, flags)!.GetValue(null);
        void Set(string name, object? value) => modType.GetField(name, flags)!.SetValue(null, value);
        int Value(string name) => (int)Get(name)!;
        void Call(string name, params object?[] args) => modType.GetMethod(name, flags)!.Invoke(null, args);
        var fields = modType.GetFields(flags).Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
        var saved = fields.Select(f => f.GetValue(null)).ToArray();
        try
        {
            Set("document", null);
            foreach (string name in new[] { "selectedLabel", "selectedDetail", "selectedText", "selectedKitten", "selectedSpec", "selectedTable", "selectedCanvasView" }) Set(name, 7);
            Call("SelectHeight", 102);
            check(Value("selectedHeight") == 102 && new[] { "selectedLabel", "selectedDetail", "selectedText", "selectedKitten", "selectedSpec", "selectedTable", "selectedCanvasView" }.All(n => Value(n) == -1),
                "Selecting a dimension persists its owning view ID and clears other delete targets");
            foreach (string name in new[] { "hoveredLabel", "hoveredText", "hoveredSpec", "hoveredKitten" }) Set(name, 8);
            Call("RequestAnnotationEdit", 1);
            check(Value("requestedHeightDelete") == 102 && Value("requestedDelete") == -1 && Value("requestedReference") == -1 && Value("requestedViewDelete") == -1,
                "Delete targets the selected dimension even when another object is hovered");
            Call("SelectCanvasView", 103);
            check(Value("selectedHeight") == -1 && Value("selectedCanvasView") == 103 && Value("selectedLabel") == -1 && Value("selectedDetail") == -1,
                "Caption selection selects a main view exclusively");
            Call("RequestAnnotationEdit", 1);
            check(Value("requestedViewDelete") == 103 && Value("requestedHeightDelete") == -1 && Value("requestedDelete") == -1 && Value("requestedReference") == -1,
                "Delete targets the selected view even when another object is hovered");
            Call("RequestAnnotationEdit", 4);
            check(Value("requestedReference") == 8 && Value("selectedCanvasView") == 103 && Value("selectedKitten") == -1,
                "F targets the outlined reference without requiring or changing selection");
            Set("selectedCanvasView", -1);
            Set("selectedKitten", 7);
            Call("RequestAnnotationEdit", 4);
            check(Value("requestedReference") == 8, "F prefers the hovered reference over a different selected reference");
            Set("hoveredKitten", -1);
            Call("RequestAnnotationEdit", 4);
            check(Value("requestedReference") == 7, "F still flips the selected reference when none is hovered");
            Call("SelectHeight", 102);
            Call("SelectLabel", 9);
            check(Value("selectedHeight") == -1, "Selecting a label clears dimension selection");
            Call("SelectHeight", 102);
            Call("SelectDetail", 5);
            check(Value("selectedHeight") == -1, "Selecting a detail clears dimension selection");
            Call("SelectHeight", 102);
            Call("CancelPlacement");
            check(Value("selectedHeight") == -1 && Value("selectedCanvasView") == -1,
                "Canceling the workspace clears dimension and view selection");

            var placeTool = modType.GetField("activePlaceTool", flags)!.FieldType;
            foreach (string tool in new[] { "Label", "Flagnote" })
            {
                var active = Enum.Parse(placeTool, tool);
                Set("activePlaceTool", active);
                Call("FinishLabelPlacement");
                check(Equals(Get("activePlaceTool"), active), tool + " stays armed after a completed placement");
                Set("pickingPartTool", true);
                Call("SelectLabel", 9);
                Call("LeavePlaceTab");
                check(Get("activePlaceTool")!.ToString() == "None" && Get("pickingPartTool") is false
                    && Value("selectedLabel") == 9, "Leaving Place disarms " + tool + " and keeps the selected label");
            }
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
        }
    }
}
