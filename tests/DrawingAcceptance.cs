using System.Reflection;
using System.Text.Json;
using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
static class DrawingAcceptance
{
    static int phase, frames, index;
    static bool finished, startedBlank;
    static float ratio;
    static object? before;
    static string native = "";
    static readonly string[] crafts = ["Lander_1", "Gemini7", "Rocket"];
    static readonly List<object> evidence = [];
    static Type Mod => AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "PawPrints").GetType("Blueprint.BlueprintMod")!;

    static Type T(string n) => Mod.Assembly.GetType("Blueprint.Rendering." + n)!;

    static object? Field(string n) => (Mod.GetField(n, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException(Mod.FullName, n)).GetValue(null);

    static void Set(string n, object? value) => (Mod.GetField(n, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException(Mod.FullName, n)).SetValue(null, value);

    static object Get(object o, string n) => o.GetType().GetProperty(n)?.GetValue(o) ?? o.GetType().GetField(n)?.GetValue(o) ?? throw new Exception("Missing " + n);

    static object? Call(string n, params object?[] args) => (Mod.GetMethod(n, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMethodException(Mod.FullName, n)).Invoke(null, args);

    static object Copy(object o, params (string Name, object Value)[] values)
    {
        var c = o.GetType().GetMethod("<Clone>$")!.Invoke(o, null)!;
        foreach (var v in values)
            c.GetType().GetProperty(v.Name)!.SetValue(c, v.Value);
        return c;
    }
    static object Sheet => Field("sheet") ?? throw new Exception("No sheet: " + Field("status"));
    static object Scene => Get(Sheet, "Scene");
    static object Drawing => Get(Scene, "Drawing");
    static object[] Views => ((Array)Get(Drawing, "Views")).Cast<object>().ToArray();

    static string State() => string.Join(";", KSA.Program.Editor!.EditingSpace.Parts!.Parts.ToArray().SelectMany(p => p.SubParts.ToArray().Prepend(p)).Distinct().OrderBy(p => p.InstanceId).Select(p => $"{p.InstanceId}:{p.PositionParentAsmb}:{p.Asmb2ParentAsmb}:{p.Scale}"));

    static void Begin(int? parent, int camera)
    {
        Call("BeginView", parent);
        Set("viewDraft", Copy(Field("viewDraft")!, ("Camera", camera), ("Axes", null!), ("RollDirection", -1)));
        Set("draftRatio", ratio);
        Call("PrepareView");
    }

    // The fixture supplies its own canvas coordinates. A pointer hovering the
    // background game window must not choose a second projection direction.
    static void IgnorePhysicalHover(ref bool hovered) => hovered = false;

    static void BeginRoll(int parent, int direction)
    {
        Set("projectionStyle", 0);
        Call("BeginView", parent);
        var source = Views.Single(v => (int)Get(v, "Id") == parent);
        var draft = T("DrawingPlacements").GetMethod("Roll")!.Invoke(null, [Field("viewDraft"), source, direction, 3])!;
        Set("viewDraft", draft);
        Set("draftRatio", ratio);
        Call("PrepareView");
    }

    static bool Commit(float x, float y, bool view = true)
    {
        if (Field("ghostTask") != null)
            return false;
        var pixels = Field("ghostPixels") ?? throw new Exception("No placement preview: " + Field("status"));
        float w = Convert.ToSingle(Get(pixels, "Width")), h = Convert.ToSingle(Get(pixels, "Height"));
        float caption = view ? 98 : 0;
        var box = Activator.CreateInstance(T("Box"), x * (int)Get(Sheet, "PixelWidth") - w / 2, y * (int)Get(Sheet, "PixelHeight") - (h - caption) / 2, w, h)!;
        if (Field("ghostPosition") is Delegate position)
            box = position.DynamicInvoke(box)!;
        if (Field("ghostValid") is Delegate valid && valid.DynamicInvoke(box) is false)
            throw new Exception("Fixture placement rejected at " + x + "," + y + ": " + JsonSerializer.Serialize(box, new JsonSerializerOptions { IncludeFields = true }));
        var commit = (Delegate)Field("ghostCommit")!;
        Call("CancelGhost");
        commit.DynamicInvoke(box);
        return true;
    }

    static void LoadVehicle(string vehicles, string name)
    {
        using var reader = File.OpenText(Path.Combine(vehicles, name, "vehicle.xml"));
        var data = (VehicleSaveData)VehicleSaves.VehicleSerializer.Deserialize(reader)!;
        data.OnDataLoad(KSA.Mod.Empty);
        var parts = PartTree.Deserialize(new PartTreeData { Root = data.RootPartInstance!, SequenceEnvironments = data.SequenceEnvironments, FuelLinks = data.FuelLinks });
        if (KSA.Program.Editor != null)
            KSA.Program.Editor.LaunchNewVehicle = false;
        KSA.Program.Editor?.Dispose();
        KSA.Program.Editor = new VehicleEditor(null, true);
        KSA.Program.EditorFlag = true;
        Universe.SetSimulationSpeed(0);
        KSA.Program.Editor.EditingSpace.Id = name;
        KSA.Program.Editor.LoadVehicle(parts);
    }

    static readonly string? largeFixture = Environment.GetEnvironmentVariable("BLUEPRINT_LARGE_CRAFT_QA");
    static long scanResumeAt, decisionUntil;

    static bool AdvanceScan() => Environment.TickCount64 >= scanResumeAt;

    static void Finish()
    {
        finished = true;
        if (Environment.GetEnvironmentVariable("BLUEPRINT_ACCEPTANCE_HOLD") != "1")
            KSA.Program.Instance.RequestExit();
    }

    static void CheckReport(string instance)
    {
        Call("OpenReport", new object?[] { null });
        string preview = (string)Field("reportText")!;
        string path = Path.Combine(instance, $"diagnostic-acceptance-{Guid.NewGuid():N}.zip");
        Call("SaveReportFile", path, false);
        ((Task)Field("reportSave")!).GetAwaiter().GetResult();
        Call("PollReportSave");
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("report.txt")!.Open());
        if (Field("savedReport") is not true || preview.Length == 0 || reader.ReadToEnd() != preview ||
            (zip.GetEntry("vehicle.xml") != null) != (Field("includeCraftFile") is true))
            throw new Exception("Saved diagnostic report differs from its preview");
        evidence.Add(new { reportFile = path, matchesPreview = true });
        Set("reportOpen", false);
    }

    static readonly bool multiView = Environment.GetEnvironmentVariable("BLUEPRINT_MULTI_VIEW") == "1";
    static readonly int[] trialCameras = [4, 2, 1, 3];
    static readonly bool fourViewStarter = Environment.GetEnvironmentVariable("BLUEPRINT_TEMPLATE_TRIAL") == "1";
    static readonly bool legacyFixture = Environment.GetEnvironmentVariable("BLUEPRINT_LEGACY_PLACEMENT_QA") == "1";
    static int trialView;
    static long viewStarted;

    static void StartTrialView()
    {
        viewStarted = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Call("BeginViewDraft", null, trialCameras[trialView]);
    }

    static void LargeCraft(string instance)
    {
        var (width, height, preset) = Environment.GetEnvironmentVariable("BLUEPRINT_TRIAL_HEIGHT") switch
        {
            "1080" => (1920, 1080, 0),
            "1440" => (2560, 1440, 1),
            null or "2160" => (3840, 2160, 2),
            _ => throw new ArgumentException("Unknown large craft resolution")
        };
        var result = Path.Combine(instance, "large-craft-acceptance.json");
        void Record(object value) => File.WriteAllText(result, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        if (phase == 30)
        {
            if (string.IsNullOrWhiteSpace(largeFixture) || Path.GetFileName(largeFixture) != largeFixture)
                throw new Exception("Expected a craft directory name in the disposable profile");
            Record(new { craft = largeFixture, stage = "loading in KSA" });
            PlacementCounters.Start(Mod.Assembly);
            LoadVehicle(Path.Combine(instance, "Vehicles"), largeFixture);
            phase = 31;
            frames = 0;
            return;
        }
        if (phase == 38)
        {
            if (Environment.TickCount64 < decisionUntil) return;
            Call("CancelMemoryQuestion", "declined");
            CheckReport(instance);
            WriteEvidence(instance);
            Finish();
            return;
        }
        if (Field("memoryQuestion") is { } question)
        {
            var refusal = Get(question, "Refusal");
            var decision = Get(refusal, "Decision");
            Record(new { craft = largeFixture, stage = Get(decision, "Stage").ToString(),
                outcome = Get(decision, "Kind").ToString(), reason = Get(decision, "Reason").ToString(),
                resourceUsed = decision.GetType().GetProperty("ResourceUsed")!.GetValue(decision),
                resourceLimit = decision.GetType().GetProperty("ResourceLimit")!.GetValue(decision),
                additionalBytes = Get(decision, "Additional"), retainedBytes = Get(decision, "Retained"),
                message = ((Exception)refusal).Message, acceptedViews = Field("sheet") == null ? 0 : Views.Length, overrideAttempted = false });
            decisionUntil = Environment.TickCount64 + 45000;
            phase = 38;
            return;
        }
        if (Field("pendingScan") != null || Field("renderTask") != null || Field("ghostTask") != null || Field("saveTask") != null)
            return;
        if (phase == 39)
        {
            if (ReferenceEquals(before, Sheet)) throw new Exception("Legacy drawing did not reopen.");
            Count(3);
            var first = Views[0];
            var center = new Vector2((float)Get(first, "X") * (int)Get(Sheet, "PixelWidth") + 8,
                (float)Get(first, "Y") * (int)Get(Sheet, "PixelHeight") + 8);
            var moved = T("DrawingPlacements").GetMethod("Move")!.Invoke(null,
                [Drawing, Get(first, "Id"), center, Get(Sheet, "Options"), false])!;
            before = Drawing;
            Call("QueueDrawing", moved, false, -1, null);
            phase = 40;
            return;
        }
        if (phase == 40)
        {
            Count(3);
            if (Drawing.Equals(before)) throw new Exception("Could not edit converted views.");
            evidence.Add(new { legacyReopenedAndEdited = true });
            WriteEvidence(instance);
            Finish();
            return;
        }
        if (phase == 31)
        {
            if (frames < 90 || Acceptance.LoadPending(KSA.Program.Editor!)) return;
            Call("OpenExport");
            Call("DiscardDrawingDraft");
            Set("outputTarget", 0);
            Set("pageOrientation", 3);
            Set("desktopPreset", preset);
            Set("customWidth", width);
            Set("customHeight", height);
            Call("ChooseLayout", null, false, Field("setupStage"), false, false);
            if (fourViewStarter)
            {
                var starters = (Array)T("StarterDrawings").GetField("All")!.GetValue(null)!;
                var entry = starters.Cast<object>().Single(e => Equals(Get(e, "Item1"), "Orthographic + ISO"));
                var template = Get(entry, "Item2");
                var oriented = T("StarterDrawings").GetMethod("ForAngle")!.Invoke(null, [template, 3]);
                Call("SelectNewDrawingTemplate", template, oriented, true);
                viewStarted = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            Call("StartDrawing", KSA.Program.Editor);
            phase = fourViewStarter ? 34 : 32;
        }
        else if (phase == 32)
        {
            Count(0);
            if (legacyFixture)
            {
                var fixedLayout = Copy(Field("boxLayout")!, ("Template", 0), ("A", 3), ("B", -1), ("C", 1), ("D", 3));
                var options = Copy(Get(Sheet, "Options"), ("Drawing", null!), ("Boxes", fixedLayout), ("WearSeed", 1234567u));
                viewStarted = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Call("GenerateDrawing", KSA.Program.Editor!, true, null, false, options);
                phase = 34;
                return;
            }
            if ((int)Get(Get(Sheet, "Options"), "CustomWidth") != width || (int)Get(Get(Sheet, "Options"), "CustomHeight") != height)
                throw new Exception("Unexpected large craft page dimensions");
            StartTrialView();
            Record(new { craft = largeFixture, stage = "requested first isometric view", queuedScan = Field("pendingScan") != null });
            phase = 33;
        }
        else if (phase == 33)
        {
            if (!multiView)
            {
                if (Commit(.5f, .42f)) phase = 34;
                return;
            }
            var ghost = Field("ghostPixels") ?? throw new Exception("View preview failed: " + Field("status"));
            float fit = Math.Max(Convert.ToSingle(Get(ghost, "Width")) / (.42f * (int)Get(Sheet, "PixelWidth")),
                Convert.ToSingle(Get(ghost, "Height")) / (.34f * (int)Get(Sheet, "PixelHeight")));
            if (fit > 1.02f)
            {
                PlacementCounters.Record($"view {trialView+1} initial ready");
                Set("draftRatio", (float)Field("draftRatio")! * fit * 1.1f);
                Call("PrepareView");
                return;
            }
            PlacementCounters.Record($"view {trialView+1} final draft ready");
            if (Commit(trialView % 2 == 0 ? .26f : .74f, trialView < 2 ? .25f : .59f)) phase = 34;
        }
        else if (phase == 34)
        {
            Count(legacyFixture ? 3 : fourViewStarter ? 4 : trialView + 1);
            PlacementCounters.Record($"view {trialView+1} accepted");
            Call("Save");
            phase = 35;
        }
        else if (phase == 35)
        {
            string status = (string)Field("status")!;
            if (!status.StartsWith("Saved: ")) throw new Exception("Large craft export: " + status);
            using var png = File.OpenRead(status[7..]);
            Span<byte> header = stackalloc byte[24];
            png.ReadExactly(header);
            if (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..]) != width ||
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..]) != height)
                throw new Exception("Unexpected large craft PNG dimensions");
            if (multiView)
            {
                var cameras = Views.Select(v => (int)Get(v, "Camera")).ToArray();
                if (!cameras.SequenceEqual(trialCameras.Take(trialView + 1))) throw new Exception("Unexpected cameras");
                var row = new { count = trialView + 1, cameras, start = viewStarted,
                    end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), path = status[7..] };
                File.AppendAllText(Path.Combine(instance, $"blip-views-{height}.jsonl"), JsonSerializer.Serialize(row) + Environment.NewLine);
                if (++trialView < trialCameras.Length)
                {
                    StartTrialView();
                    phase = 33;
                    frames = 0;
                    return;
                }
            }
            Record(new { craft = largeFixture, outcome = "exported", width, height, path = status[7..],
                views = Views.Select(v => new { camera = Get(v, "Camera"), parent = v.GetType().GetProperty("Parent")!.GetValue(v) }).ToArray(),
                start = viewStarted, end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            PlacementCounters.Record("exported");
            PlacementCounters.Save(instance);
            if (legacyFixture)
            {
                if (!Views.Select(v => (int)Get(v, "Camera")).SequenceEqual([3,1,3]))
                    throw new Exception("Fixed conversion lost an assigned or repeated camera.");
                if (Call("SaveDrawingProject") is not true) throw new Exception("Fixed project save failed.");
                before = Sheet;
                Call("OpenDrawingProject", KSA.Program.Editor!, Field("savedProjectName"));
                phase = 39;
                return;
            }
            if (Environment.GetEnvironmentVariable("BLUEPRINT_PLACEMENT_STABILITY") == "1")
            {
                native = State();
                detailStage = 1;
                return;
            }
            CheckReport(instance);
            WriteEvidence(instance);
            Finish();
        }
    }

    static int detailStage, canceledDrafts;
    static long detailBegin, detailConfirm;
    static string? savedDrawing;
    static object? beforeDetail;
    static string? detailPixels, detailOwners;
    static string Digest(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

    static int frontStep;
    static bool frontSequenceDone, movedSource;
    static int[]? frontSequence;
    static string? frontInk;
    static object? originalLens;
    static bool CheckFrontRoundTrip(object tile)
    {
        bool Current() => (bool)Mod.GetProperty("PrintIsCurrent", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        if (frontSequence == null)
        {
            int original = (int)Field("frontDirection")!;
            frontSequence = new[] { original }.Concat(((Array)T("FrontFaces").GetField("All")!.GetValue(null)!).Cast<object>()
                .Select(f => (int)Get(f, "Camera")).Where(id => id != original)).Append(original).ToArray();
            originalLens = Get(Get(tile, "Definition"), "Magnification");
            frontInk = Digest((byte[])Get(Get(tile, "Pixels"), "Ink"));
        }
        if (!Current()) throw new Exception("Choosing a front left the accepted drawing locked");
        if (frontStep > 0 && (int)Field("frontDirection")! != frontSequence[Math.Min(frontStep, frontSequence.Length) - 1])
            throw new Exception("Accepted front differs from picker choice");
        if (frontStep == frontSequence.Length)
        {
            frontStep++;
            Call("Generate", KSA.Program.Editor!, false, null, false);
            return true;
        }
        if (frontStep > frontSequence.Length)
        {
            if (!Equals(originalLens, Get(Get(tile, "Definition"), "Magnification")) ||
                frontInk != Digest((byte[])Get(Get(tile, "Pixels"), "Ink")))
                throw new Exception("Front round trip and regeneration changed the original detail source or ink");
            return false;
        }
        var gameContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext(default);
        try
        {
            ImGui.SetCurrentContext(context);
            var input = ImGui.GetIO();
            input.IniFilename = default;
            input.DisplaySize = new float2(1800, 1200);
            input.DeltaTime = 1f / 60;
            input.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            input.Fonts.AddFontDefault();
            PickFrontFace(frontSequence[frontStep++]);
        }
        finally { ImGui.DestroyContext(context); ImGui.SetCurrentContext(gameContext); }
        return true;
    }

    static void PickFrontFace(int camera)
    {
        var io = ImGui.GetIO();
        float2 button = default;
        bool Frame(float2 mouse, bool down)
        {
            io.AddMousePosEvent(mouse.X, mouse.Y);
            io.AddMouseButtonEvent(0, down);
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new float2(24), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new float2(400, 160), ImGuiCond.Always);
            ImGui.Begin("Front selection regression"u8);
            try
            {
                Call("DrawFrontDirection");
                button = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * .5f;
                return ImGui.IsPopupOpen("Select Front Face");
            }
            finally { ImGui.End(); ImGui.Render(); }
        }
        Frame(new float2(0), false);
        var face = ((Array)T("FrontFaces").GetField("All")!.GetValue(null)!).Cast<object>().Single(f => (int)Get(f, "Camera") == camera);
        bool changing = (int)Field("frontDirection")! != camera;
        Frame(button, false);
        Frame(button, true);
        if (!Frame(button, false)) throw new Exception("Front picker did not open");
        if (Field("frontOutline") is not { } outline || ((Array)Get(outline, "Faces")).Length == 0)
            throw new Exception("Front picker lacks the loaded Lander outline");
        var center = (Vector2)Get(face, "Center");
        var pointer = io.DisplaySize * .5f + new float2(center.X, center.Y) * (340 * .28f);
        Frame(pointer, false); Frame(pointer, false);
        if (!Frame(pointer, true) || Frame(pointer, false) || (Field("renderTask") != null) != changing)
            throw new Exception("Front selection did not submit exactly one edit for a changed face: " + camera);
    }

    static float sourceRadiusBefore, insetScaleBefore;
    static int detailFontEdits;
    static void EnlargeDetailLabel(object tile, bool letter)
    {
        if (++detailFontEdits > 2) throw new Exception("The applied detail lettering size did not reach the document");
        var definition = Get(tile, "Definition");
        var lens = Get(definition, "Magnification");
        var parent = ((Array)Get(Scene, "Views")).Cast<object>().Single(v => Equals(Get(v, "Id"), Get(lens, "Parent")));
        int size = (int)definition.GetType().GetMethod("LetterFont")!.Invoke(definition, [Get(Scene, "Options")])!;
        var mark = lens.GetType().GetMethod("SourceMark")!.Invoke(lens, [parent, size])!;
        var box = letter ? Get(mark, "Letter") : Get(tile, "CaptionBounds");
        var point = new Vector2(((Vector2)Get(box, "Center")).X, (float)Get(box, "Y") + 10);
        string popup = letter ? "Detail source letter" : "Exploded detail actions";
        var gameContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext(default);
        var oldTarget = Field("canvasTarget");
        try
        {
            ImGui.SetCurrentContext(context);
            var io = ImGui.GetIO();
            io.IniFilename = default;
            io.DisplaySize = new float2(1600, 1000);
            io.DeltaTime = 1f / 60;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            io.Fonts.AddFontDefault();
            var pick = T("CanvasObjects").GetMethod("Pick")!.Invoke(null, [Sheet, Scene, Get(Field("document")!, "Labels"), point, 1f, null]);
            if (!letter && !Equals(Get(pick!, "Id"), Get(definition, "ViewId"))) throw new Exception("Inset caption was not pickable");
            Set("canvasTarget", pick);
            Set("partMenuOpen", false);
            float2 apply = default, sliderEnd = default;
            void Frame(float2 cursor, bool left = false, bool right = false)
            {
                io.AddMousePosEvent(cursor.X, cursor.Y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new float2(10));
                ImGui.SetNextWindowSize(new float2(1200, 800));
                ImGui.Begin("Detail lettering regression"u8);
                if (letter) Call("DrawSourceCircleResize", point, 1f, new float2(0), true, true);
                else Call("DrawDetailCanvas", point, point, 1f, new float2(0), true, true);
                if (ImGui.BeginPopup(popup))
                {
                    var style = ImGui.GetStyle();
                    var pos = ImGui.GetWindowPos() + style.WindowPadding;
                    apply = new(pos.X + 20, ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y - style.WindowPadding.Y - ImGui.GetFrameHeight() / 2);
                    sliderEnd = new(pos.X + 238, apply.Y - ImGui.GetFrameHeight() - style.ItemSpacing.Y);
                    ImGui.EndPopup();
                }
                ImGui.End();
                ImGui.Render();
            }
            var click = new float2(300);
            Frame(click); Frame(click, right: true); Frame(click); Frame(click);
            if (apply.X <= 0) throw new Exception("Right-click did not open " + popup);
            Frame(sliderEnd); Frame(sliderEnd, left: true); Frame(sliderEnd);
            if (!Equals(Field("detailFontSize"), 72)) throw new Exception("Detail font slider did not reach 72 px");
            Frame(apply); Frame(apply, left: true); Frame(apply);
            if (Field("renderTask") == null) throw new Exception("Applying " + popup + " did not submit its size");
        }
        finally
        {
            Set("canvasTarget", oldTarget);
            Set("partMenuOpen", false);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(gameContext);
        }
    }

    static Vector2? beforeMove;
    static void DragSource(object tile, bool move)
    {
        var definition = Get(tile, "Definition");
        var lens = Get(definition, "Magnification");
        var parent = ((Array)Get(Scene, "Views")).Cast<object>().Single(v => Equals(Get(v, "Id"), Get(lens, "Parent")));
        var fontSize = (int)definition.GetType().GetMethod("LetterFont")!.Invoke(definition, [Get(Scene, "Options")])!;
        var mark = lens.GetType().GetMethod("SourceMark")!.Invoke(lens, [parent, fontSize])!;
        var letter = (Vector2)Get(Get(mark, "Letter"), "Center");
        var center = (Vector2)Get(mark, "Center");
        if (move) beforeMove = center;
        var start = move ? letter : center + Vector2.UnitX * (float)Get(mark, "Radius");
        var outward = start + (move ? new Vector2(12, 5) : new Vector2(24, 0));
        sourceRadiusBefore = (float)Get(lens, "Radius");
        insetScaleBefore = (float)Get(Get(tile, "Frame"), "Scale");

        // Send synthetic buttons only to this temporary ImGui context. The
        // player's cursor and the game's input queue retain their own state.
        var gameContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext(default);
        try
        {
            ImGui.SetCurrentContext(context);
            var io = ImGui.GetIO();
            io.IniFilename = default;
            io.DisplaySize = new float2(1800, 1200);
            io.DeltaTime = 1f / 60;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            io.Fonts.AddFontDefault();

            void Frame(Vector2 point, bool left, bool right = false)
            {
                io.AddMousePosEvent(point.X, point.Y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                ImGui.NewFrame();
                ImGui.Begin("Source circle regression"u8);
                try { Call("DrawSourceCircleResize", point, 1f, new float2(0, 0), true, true); }
                finally { ImGui.End(); ImGui.Render(); }
            }
            Frame(start, false);
            Frame(start, true);
            if (Field("circleResize") is not { } resize || ((Array)Get(resize, "LetterInk")).Length == 0)
                throw new Exception("Pressing the source control did not start a drag with the printed caption glyph.");
            Frame(outward, true);
            Frame(outward, true, true);
            Frame(start, false);
            if (Field("circleResize") != null || Field("renderTask") != null)
                throw new Exception("Cancelling a source resize submitted a render.");
            Frame(start, true);
            Frame(start, false);
            if (Field("renderTask") != null) throw new Exception("Clicking the letter without dragging changed the sheet.");
            Frame(start, true);
            Frame(outward, true);
            Frame(outward, false);
            if (Field("renderTask") == null) throw new Exception("Releasing the resized source did not queue its render.");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(gameContext);
        }
    }

    static void PlaceFeatureDetail()
    {
        var parent = ((Array)Get(Scene, "Views")).Cast<object>().First();
        int id = (int)Get(parent, "Id");
        var visible = (System.Collections.IDictionary)Get(Scene, "Visible");
        var surface = visible.Keys.Cast<(int View, int Part)>().Where(k => k.View == id)
            .Select(k => visible[k]!).MaxBy(v => (int)Get(v, "Area"))!;
        var edges = (Vector2[])Get(surface, "Edges");
        var point = edges.Length > 0 ? edges[edges.Length / 2] : (Vector2)Get(Get(surface, "Bounds"), "Center");
        var frame = Get(parent, "Frame");
        float scale = (float)Get(frame, "Scale");
        var center = T("CircularDetail").GetMethod("Unproject")!.Invoke(null, [parent, point]);
        var lens = Activator.CreateInstance(T("CircularDetail"), id, center, 55 / scale)!;
        int density = (int)T("PrintScale").GetMethod("Density")!.Invoke(null, [Get(Sheet, "Options")])!;
        var sizing = Activator.CreateInstance(T("DetailSizing"), density / (2 * scale), null, null, 0, 0)!;
        var root = (uint)T("ExplodedPainting").GetMethod("WholeCraftRoot")!.Invoke(null, [Get(Get(Sheet, "PoseSource"), "Assembly")])!;
        var draft = Call("NewDetail", root, root, "")!;
        var bounds = Activator.CreateInstance(T("Box"), 95f, 90f, 246f, 366f)!;
        Call("QueueDetail", Copy(draft, ("View", Get(parent, "CameraView")), ("Magnification", lens), ("Sizing", sizing), ("Bounds", bounds), ("Guides", false)));
    }

    static void PlacementStability(string instance)
    {
        if (Field("pendingScan") != null || Field("renderTask") != null || Field("saveTask") != null) return;
        if (State() != native) throw new Exception("Placement changed the editor craft.");
        if (detailStage == 1 && canceledDrafts < 3)
        {
            var accepted = Sheet;
            Call("BeginViewDraft", null, 4);
            Call("CancelGhost");
            if (!ReferenceEquals(accepted, Sheet) || Field("ghostTask") != null || Field("ghostPixels") != null)
                throw new Exception("Cancel failed to retain the accepted drawing.");
            canceledDrafts++;
            return;
        }
        if (detailStage == 1)
        {
            var assembly = Get(Get(Sheet, "PoseSource"), "Assembly");
            var root = (uint)T("ExplodedPainting").GetMethod("WholeCraftRoot")!.Invoke(null, [assembly])!;
            var detail = Call("NewDetail", root, root, "Placement fixture")!;
            beforeDetail = Sheet;
            detailBegin = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Call("PreviewDetail", detail);
            detailStage++;
        }
        else if (detailStage == 2 && Field("ghostTask") == null)
        {
            detailConfirm = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (Commit(.5f, .45f, false)) detailStage++;
        }
        else if (detailStage == 3)
        {
            if (ReferenceEquals(beforeDetail, Sheet)) throw new Exception("Exploded placement failed: " + Field("status"));
            var tile = ((Array)Get(Scene, "Details")).GetValue(0)!;
            var pixels = Get(tile, "Pixels");
            detailPixels = Digest((byte[])Get(pixels, "Ink"));
            detailOwners = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(((int[])Get(pixels, "MeshOwners")).AsSpan())));
            evidence.Add(new { canceledDrafts, detailBegin, detailConfirm, end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                detailPixels, detailOwners });
            if (Call("SaveDrawingProject") is not true) throw new Exception("Editable save failed: " + Field("status"));
            savedDrawing = (string)Field("savedProjectName")!;
            beforeDetail = Sheet;
            Call("OpenDrawingProject", KSA.Program.Editor!, savedDrawing);
            detailStage++;
        }
        else if (detailStage == 4)
        {
            Count(4);
            if (ReferenceEquals(beforeDetail, Sheet)) throw new Exception("Reopen failed: " + Field("status"));
            var tile = ((Array)Get(Scene, "Details")).GetValue(0)!;
            var pixels = Get(tile, "Pixels");
            if (detailPixels != Digest((byte[])Get(pixels, "Ink")) ||
                detailOwners != Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(((int[])Get(pixels, "MeshOwners")).AsSpan()))))
                throw new Exception("Reopening changed the exploded tile or mesh owners.");
            evidence.Add(new { reopened = true, nativeUnchanged = true });
            WriteEvidence(instance);
            Finish();
        }
    }

    static void WriteEvidence(string instance) =>
        File.WriteAllText(Path.Combine(instance, "drawing-acceptance.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));

    static string lastCommand = "";
    static string? button;
    static string? checkbox;
    static bool expandReport;

    static void PressButton(Brutal.ImGuiApi.ImString __0, ref bool __result)
    {
        if (button == null || __0.ToString() != button) return;
        button = null;
        __result = true;
    }

    static void ToggleCheckbox(Brutal.ImGuiApi.ImString __0, ref bool __1, ref bool __result)
    {
        if (checkbox == null || __0.ToString() != checkbox) return;
        checkbox = null;
        __1 = !__1;
        __result = true;
    }

    static void ExpandReport(Brutal.ImGuiApi.ImString __0)
    {
        if (!expandReport || __0.ToString() != "Report details") return;
        expandReport = false;
        Brutal.ImGuiApi.ImGui.SetNextItemOpen(true);
    }

    static bool diagnosticsReviewed;

    static void DiagnosticScreens(string instance)
    {
        var commandPath = Path.Combine(instance, "diagnostic-qa-command.txt");
        var responsePath = Path.Combine(instance, "diagnostic-qa-response.txt");
        if (lastCommand == "")
        {
            var gui = typeof(Brutal.ImGuiApi.ImGui);
            var harmony = new HarmonyLib.Harmony("blueprint.acceptance");
            foreach (var method in gui.GetMethods().Where(m => m.Name == "Button" && m.ReturnType == typeof(bool)
                && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(Brutal.ImGuiApi.ImString)))
                harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(DrawingAcceptance)
                    .GetMethod(nameof(PressButton), BindingFlags.Static | BindingFlags.NonPublic)!));
            foreach (var method in gui.GetMethods().Where(m => m.Name == "Checkbox" && m.ReturnType == typeof(bool)
                && m.GetParameters() is [var label, var value] && label.ParameterType == typeof(Brutal.ImGuiApi.ImString)
                && value.ParameterType == typeof(bool).MakeByRefType()))
                harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(DrawingAcceptance)
                    .GetMethod(nameof(ToggleCheckbox), BindingFlags.Static | BindingFlags.NonPublic)!));
            foreach (var method in gui.GetMethods().Where(m => m.Name == "CollapsingHeader" &&
                m.GetParameters().FirstOrDefault()?.ParameterType == typeof(Brutal.ImGuiApi.ImString)))
                harmony.Patch(method, prefix: new HarmonyLib.HarmonyMethod(typeof(DrawingAcceptance)
                    .GetMethod(nameof(ExpandReport), BindingFlags.Static | BindingFlags.NonPublic)!));
            File.WriteAllText(responsePath, lastCommand = "ready");
        }
        if (!File.Exists(commandPath)) return;
        string command;
        try { command = File.ReadAllText(commandPath).Trim(); }
        catch (IOException) { return; }
        if (command == lastCommand || command.Length == 0) return;
        lastCommand = command;
        try
        {
            var parts = command.Split('|', 3);
            switch (parts[1])
            {
                case "button": button = parts[2]; break;
                case "consent": Set("consentDialog", true); break;
                case "preferences": Set("requestedSettingsTab", "Preferences"); break;
                case "disable-pc": checkbox = "Include PC details in local logs"; break;
                case "checkbox": checkbox = parts[2]; break;
                case "expand-report": expandReport = true; break;
                case "save-visible-report": Call("SaveReportFile", Path.Combine(instance, "selected-options.zip"), false); break;
                case "notice": Call("AddActivity", "project.saved", "Drawing saved.", true); break;
                case "paper":
                    Call("CancelPlacement");
                    Set("theme", int.Parse(parts[2]));
                    Call("Generate", KSA.Program.Editor!, false, null, false);
                    break;
                case "draft-view": Call("BeginViewDraft", null, 4); break;
                case "cancel-placement": Call("CancelPlacement"); break;
                case "check-live":
                    CheckLiveDecision(parts[2]);
                    break;
                case "report": Call("OpenReport", new object?[] { null }); break;
                case "warnings":
                    EnterDiagnosticWarning(parts[2]);
                    break;
                case "recovery":
                    var store = Field("incidents")!;
                    var id = (Guid)store.GetType().GetMethod("Begin")!.Invoke(store, ["export"])!;
                    var incident = ((Array)store.GetType().GetMethod("History")!.Invoke(store, null)!).Cast<object>()
                        .Single(r => Equals(Get(r, "Id"), id));
                    incident = Copy(incident, ("Outcome", "interrupted"), ("Stage", "Saving PNG"), ("LastCompletedStage", "PNG encoded"));
                    store.GetType().GetProperty("PendingNotice")!.SetValue(store, incident);
                    break;
                case "picker":
                    var picker = Mod.Assembly.GetType("Blueprint.LogoPicker")!;
                    using (var process = System.Diagnostics.Process.GetCurrentProcess())
                        Set("reportPicker", picker.GetMethod("ChooseReport")!.Invoke(null, [process.MainWindowHandle]));
                    break;
                case "inspect":
                    var preview = Field("reportText") as string ?? "";
                    File.WriteAllText(Path.Combine(instance, "diagnostic-qa-preview.txt"), preview);
                    break;
                case "checkzip":
                    CheckReport(instance);
                    break;
                case "resume": diagnosticsReviewed = true; break;
                case "exit": finished = true; KSA.Program.Instance.RequestExit(); break;
                default: throw new InvalidOperationException("Unknown test command.");
            }
            File.WriteAllText(responsePath, command + " OK");
        }
        catch (Exception error) { File.WriteAllText(responsePath, command + " " + error); }
    }

    static void CheckLiveDecision(string state)
    {
        bool ran = false;
        void Probe(bool automatic)
        {
            Action work = () =>
            {
                ran = true;
                var policy = T("DrawingMemory").GetProperty("Current")!.GetValue(null)!;
                if (!Equals(Get(policy, "AllowAutomaticMemoryWarning"), automatic && state == "resumed"))
                    throw new Exception("Incorrect live memory approval for " + state);
            };
            Call("SubmitDrawing", "preview", work, work);
        }
        Call("DuringAutomaticDrawing", (Action)(() => Probe(true)));
        if (ran == (state == "paused")) throw new Exception("Incorrect automatic redraw state: " + state);
        Probe(false);
    }

    static void EnterDiagnosticWarning(string variant)
    {
        long additional = 1_428_206_448, headroom = 1_215_902_188;
        var policyType = T("DrawingMemory");
        var pressureType = T("Pressure");
        var pressure = Activator.CreateInstance(pressureType, 1L, headroom + 1 + (128L << 20));
        var policy = Activator.CreateInstance(policyType, "preview", -1L, -1L, false, null)!;
        var decision = policyType.GetMethod("Evaluate")!.Invoke(policy, [variant == "interior" ? "capture-interior" : "preview",
            additional, 0L, pressure]);
        var refusal = (Exception)Activator.CreateInstance(T("MemoryRefusal"), decision, null)!;
        Action action = () => throw refusal;
        Action retry = () => Call("BeginFinalExport", false);
        try
        {
            if (variant == "automatic") Set("automaticDrawing", true);
            Call("SubmitDrawing", "diagnostics acceptance", retry, action);
        }
        finally { Set("automaticDrawing", false); }
    }

    static void Count(int count)
    {
        if (Views.Length != count)
            throw new Exception($"Expected {count} views, found {Views.Length}: {Field("status")}");
    }

    public static void Tick(string instance)
    {
        if (finished)
            return;
        if (!diagnosticsReviewed && Environment.GetEnvironmentVariable("BLUEPRINT_DIAGNOSTICS_QA") == "1" && phase == 9 && Field("pendingScan") == null && Field("renderTask") == null)
        {
            DiagnosticScreens(instance);
            return;
        }
        try
        {
            if (++frames > 18000)
                throw new Exception("Timed out in phase " + phase + ": " + Field("status"));
            if (phase == 0 && index == 0 && largeFixture != null &&
                Environment.GetEnvironmentVariable("BLUEPRINT_LARGE_CRAFT_ONLY") == "1")
                phase = 30;
            if (detailStage != 0) { PlacementStability(instance); return; }
            if (phase >= 30) { LargeCraft(instance); return; }
            if (phase == 0)
            {
                if (index == 0)
                {
                    var ghost = Mod.GetMethod("DrawGhost", BindingFlags.NonPublic | BindingFlags.Static)!;
                    var prefix = typeof(DrawingAcceptance).GetMethod(nameof(IgnorePhysicalHover), BindingFlags.NonPublic | BindingFlags.Static)!;
                    new HarmonyLib.Harmony("blueprint.acceptance").Patch(ghost, prefix: new HarmonyLib.HarmonyMethod(prefix));
                }
                // Stock craft must come from the inspected game build. Disposable
                // profiles may retain saves from a game with different connections.
                string vehicles = crafts[index] == "Lander_1" ? Path.Combine(instance, "Vehicles") :
                    Path.Combine(Path.GetDirectoryName(typeof(PartTree).Assembly.Location)!, "Content", "Core", "defaultvehicles");
                LoadVehicle(vehicles, crafts[index]);
                Set("partsTable", false);
                Set("flagTable", false);
                Set("zones", true);
                Set("pageOrientation", 0);
                Set("pageAspect", 0);
                startedBlank = false;
                phase = 1;
                frames = 0;
            }
            else if (phase == 1 && frames > 90 && Field("pendingScan") == null && Field("renderTask") == null)
            {
                if (!startedBlank)
                {
                    // LoadVehicle schedules a native history commit. Capture the craft
                    // only once that commit has reached the regular editor frame.
                    if (Acceptance.LoadPending(KSA.Program.Editor!))
                        return;
                    Call("OpenExport");
                    Call("ChooseLayout", null, false, Field("setupStage"), false, false);
                    Call("StartDrawing", KSA.Program.Editor);
                    startedBlank = true;
                    return;
                }
                Count(0);
                native = State();
                ratio = 0;
                if (index == 0 && Environment.GetEnvironmentVariable("BLUEPRINT_SCAN_SCREENSHOT") == "1")
                {
                    var poll = Mod.GetMethod("PollScan", BindingFlags.NonPublic | BindingFlags.Static)!;
                    var advance = typeof(DrawingAcceptance).GetMethod(nameof(AdvanceScan), BindingFlags.NonPublic | BindingFlags.Static)!;
                    new HarmonyLib.Harmony("blueprint.acceptance").Patch(poll, prefix: new HarmonyLib.HarmonyMethod(advance));
                    scanResumeAt = Environment.TickCount64 + 45000;
                    File.WriteAllText(Path.Combine(instance, "scan-screenshot-ready.txt"), DateTime.UtcNow.ToString("O"));
                }
                Call("BeginViewDraft", null, 2);
                phase = 2;
            }
            else if (phase == 2)
            {
                if (Field("pendingScan") != null || Field("renderTask") != null)
                    return;
                if (ratio == 0)
                {
                    if (Field("ghostTask") != null) return;
                    if (Field("viewDraft") == null)
                        throw new Exception("Initial capture did not start placement: " + Field("status"));
                    ratio = (float)Field("draftRatio")! * 3;
                    Set("draftRatio", ratio);
                    Call("PrepareView");
                    return;
                }
                if (Commit(.28f, .48f))
                    phase = 3;
            }
            else if (Field("pendingScan") == null && Field("renderTask") == null && phase >= 3)
            {
                if (State() != native)
                    throw new Exception("Placement changed native craft geometry");
                if (phase == 3)
                {
                    Count(1);
                    BeginRoll(100, 1);
                    phase = 4;
                }
                else if (phase == 4)
                {
                    if (Commit(.28f, .2f))
                        phase = 5;
                }
                else if (phase == 5)
                {
                    Count(2);
                    BeginRoll(101, 0);
                    phase = 6;
                }
                else if (phase == 6)
                {
                    if (Commit(.7f, .2f))
                        phase = 7;
                }
                else if (phase == 7)
                {
                    Count(3);
                    Begin(null, 4);
                    phase = 8;
                }
                else if (phase == 8)
                {
                    if (Commit(.7f, .58f))
                        phase = 9;
                }
                else if (phase == 9)
                {
                    Count(4);
                    before = Drawing;
                    if ((int)Get(Views[2], "Parent") != 101)
                        throw new Exception("Projection chain lost");
                    if ((int)Get(Views[1], "Camera") != 3 || (Vector3)Get(Get(Views[1], "Axes"), "Right") != Vector3.UnitX
                        || (Vector3)Get(Get(Views[2], "Axes"), "Up") != Vector3.UnitY)
                        throw new Exception("Rolled projection orientation lost");
                    var v = Views[0];
                    var moved = T("DrawingPlacements").GetMethod("Move")!.Invoke(null, [Drawing, 100, new Vector2((float)Get(v, "X") * (int)Get(Sheet, "PixelWidth") + 40, (float)Get(v, "Y") * (int)Get(Sheet, "PixelHeight") + 30), Get(Sheet, "Options"), false])!;
                    Call("QueueDrawing", moved, false, -1, null);
                    phase = 10;
                }
                else if (phase == 10)
                {
                    if (Drawing.Equals(before))
                        throw new Exception("Move failed: " + Field("status"));
                    Call("UndoAnnotations", false);
                    phase = 11;
                }
                else if (phase == 11)
                {
                    if (!Drawing.Equals(before))
                        throw new Exception("View Undo failed: " + Field("status"));
                    Call("UndoAnnotations", true);
                    phase = 12;
                }
                else if (phase == 12)
                {
                    if (Drawing.Equals(before))
                        throw new Exception("View Redo failed");
                    before = Drawing;
                    Call("Generate", KSA.Program.Editor!, false, null, false);
                    phase = 13;
                }
                else if (phase == 13)
                {
                    if (!Drawing.Equals(before))
                        throw new Exception("Generate moved views");
                    // The Layout checkbox changes the pending print settings.
                    // Exercise the same preview update the workspace submits.
                    Set("partsTable", true);
                    Call("StartSettingsPreview", Mod.GetProperty("Options", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
                    phase = 15;
                }
                else if (phase == 15)
                {
                    if (Get(Get(Sheet, "Options"), "PartsTable") is not true)
                        throw new Exception("Parts table setting was not applied: " + Field("status"));
                    Call("UndoAnnotations", false);
                    phase = 16;
                }
                else if (phase == 16)
                {
                    if (Get(Get(Sheet, "Options"), "PartsTable") is not false)
                        throw new Exception("Table Undo failed");
                    Call("UndoAnnotations", true);
                    phase = 17;
                }
                else if (phase == 17)
                {
                    if (Get(Get(Sheet, "Options"), "PartsTable") is not true)
                        throw new Exception("Table Redo failed");
                    string image = Path.Combine(instance, "drawing-" + crafts[index] + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
                    T("Png").GetMethod("Write")!.Invoke(null, [image, Get(Sheet, "PixelWidth"), Get(Sheet, "PixelHeight"), Get(Sheet, "Rgb"), null]);
                    evidence.Add(new
                    {
                        craft = crafts[index],
                        blankPaper = true,
                        renderedPreviews = true,
                        primary = true,
                        projectionChain = true,
                        independentIsometric = true,
                        sharedRatio = ratio,
                        moveUndoRedo = true,
                        generatePreserved = true,
                        tablePlacementUndoRedo = true,
                        nativeUnchanged = true,
                        image
                    });
                    Set("pageOrientation", 3);
                    Set("desktopPreset", index == 0 ? 2 : 0);
                    Set("customWidth", index == 0 ? 3840 : 1920);
                    Set("customHeight", index == 0 ? 2160 : 1080);
                    Call("Generate", KSA.Program.Editor!, false, null, false);
                    phase = 18;
                }
                else if (phase == 18)
                {
                    if ((int)Get(Get(Sheet, "Options"), "Orientation") != 3)
                        throw new Exception("Desktop repage failed: " + Field("status"));
                    Count(4);
                    if (index == 0 && Environment.GetEnvironmentVariable("PAWPRINTS_DETAIL_QA") == "1")
                    {
                        PlaceFeatureDetail();
                        phase = 27;
                    }
                    else { Call("Save"); phase = 19; }
                }
                else if (phase == 27)
                {
                    var tile = ((Array)Get(Scene, "Details")).Cast<object>().Single();
                    var definition = Get(tile, "Definition");
                    if (Environment.GetEnvironmentVariable("PAWPRINTS_FRONT_PICKER_QA") == "1" && frontSequenceDone == false)
                    {
                        if (CheckFrontRoundTrip(tile)) return;
                        frontSequenceDone = true;
                        evidence.Add(new { craft = crafts[index], frontChoices = frontSequence, editableAfterEach = true, regeneratedDetailInkRetained = true });
                    }
                    if (Environment.GetEnvironmentVariable("PAWPRINTS_DETAIL_FONT_QA") == "1")
                    {
                        if (!Equals(definition.GetType().GetProperty("SourceLetterSize")!.GetValue(definition), 72))
                        { EnlargeDetailLabel(tile, letter: true); return; }
                        if ((int)Get(tile, "CaptionFont") != 72)
                        { EnlargeDetailLabel(tile, letter: false); return; }
                    }
                    if (Environment.GetEnvironmentVariable("PAWPRINTS_SOURCE_RESIZE_QA") == "1")
                    {
                        if (beforeMove == null) { DragSource(tile, true); return; }
                        if (!movedSource)
                        {
                            var lens = Get(definition, "Magnification");
                            var parent = ((Array)Get(Scene, "Views")).Cast<object>().Single(v => Equals(Get(v, "Id"), Get(lens, "Parent")));
                            var mark = lens.GetType().GetMethod("SourceMark")!.Invoke(lens, [parent, 44])!;
                            if (Vector2.Distance((Vector2)Get(mark, "Center"), beforeMove.Value + new Vector2(12, 5)) > .01f ||
                                (float)Get(lens, "Radius") != sourceRadiusBefore || (float)Get(Get(tile, "Frame"), "Scale") != insetScaleBefore)
                                throw new Exception("Moving the source letter lost the new center, radius or inset scale");
                            movedSource = true;
                            DragSource(tile, false);
                            return;
                        }
                        var radius = (float)Get(Get(Get(tile, "Definition"), "Magnification"), "Radius");
                        if (radius <= sourceRadiusBefore || (float)Get(Get(tile, "Frame"), "Scale") != insetScaleBefore)
                            throw new Exception("Source resizing lost the chosen coverage or inset scale.");
                        evidence.Add(new { craft = crafts[index], sourceLetterMoved = true, sourceRimResized = true, radiusBefore = sourceRadiusBefore, radiusAfter = radius, insetScale = insetScaleBefore });
                    }
                    var pixels = Get(tile, "Pixels");
                    if (!((int[])Get(pixels, "MeshOwners")).Any(owner => owner >= 0))
                        throw new Exception("Circular detail did not render any craft geometry");
                    detailPixels = Digest((byte[])Get(pixels, "Ink"));
                    string name = "Lander feature study " + Guid.NewGuid().ToString("N")[..8];
                    if (Call("WriteDrawingProject", name) is not true || (string?)Field("savedProjectName") != name + ".pawprint")
                        throw new Exception("Named editable save failed");
                    beforeDetail = Sheet;
                    Call("OpenDrawingProject", KSA.Program.Editor!, Field("savedProjectName"));
                    phase = 28;
                }
                else if (phase == 28)
                {
                    var tile = ((Array)Get(Scene, "Details")).Cast<object>().Single();
                    if (ReferenceEquals(Sheet, beforeDetail) || Digest((byte[])Get(Get(tile, "Pixels"), "Ink")) != detailPixels)
                        throw new Exception("Named project reopen changed the circular detail");
                    if (Environment.GetEnvironmentVariable("PAWPRINTS_DETAIL_FONT_QA") == "1")
                    {
                        if ((int)Get(Get(tile, "Definition"), "SourceLetterSize") != 72 || (int)Get(tile, "CaptionFont") != 72)
                            throw new Exception("Reopening lost the detail lettering sizes");
                        evidence.Add(new { craft = crafts[index], sourceLetterRightClickPx = 72, detailCaptionRightClickPx = 72 });
                    }
                    evidence.Add(new { craft = crafts[index], circularMagnification = true, namedReopen = true, ink = detailPixels });
                    Call("Save");
                    phase = 19;
                }
                else if (phase == 19 && Field("saveTask") == null)
                {
                    string status = Field("status")?.ToString() ?? "";
                    if (!status.StartsWith("Saved: "))
                        throw new Exception("Desktop save: " + status);
                    var bytes = File.ReadAllBytes(status[7..]);
                    var width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
                    var height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
                    if (width != (index == 0 ? 3840 : 1920) || height != (index == 0 ? 2160 : 1080))
                        throw new Exception("Desktop output pixels");
                    evidence.Add(new
                    {
                        craft = crafts[index],
                        desktopRepage = true,
                        desktopPixels = $"{width}x{height}",
                        path = status[7..]
                    });
                    frames = 0;
                    phase = 24;
                }
                else if (phase == 24)
                {
                    // A freshly loaded native editor can still be committing its initial
                    // history snapshot. Begin the gesture on the accepted craft revision.
                    if (frames < 180 || !Equals(Field("acceptedCraft"), Field("observedCraft")))
                        return;
                    Count(4);
                    Call("DeleteDrawingView", 100);
                    if (!Equals(Field("pendingPrimaryDelete"), 100))
                        throw new Exception("Deleting the primary did not offer a choice for its projections");
                    Set("pendingPrimaryDelete", -1);
                    Call("CommitViewDeletion", 100, false);
                    phase = 20;
                }
                else if (phase == 20)
                {
                    Count(3);
                    if (Views.Any(v => v.GetType().GetProperty("Parent")!.GetValue(v) != null))
                        throw new Exception("Kept projections did not become independent primaries");
                    Call("UndoAnnotations", false);
                    phase = 21;
                }
                else if (phase == 21)
                {
                    Count(4);
                    Call("UndoAnnotations", true);
                    phase = 22;
                }
                else if (phase == 22)
                {
                    Count(3);
                    Call("UndoAnnotations", false);
                    phase = 23;
                }
                else if (phase == 23)
                {
                    Count(4);
                    Call("DeleteDrawingView", 100);
                    if (!Equals(Field("pendingPrimaryDelete"), 100))
                        throw new Exception("Restored primary lost its projections");
                    Set("pendingPrimaryDelete", -1);
                    Call("CommitViewDeletion", 100, true);
                    phase = 25;
                }
                else if (phase == 25)
                {
                    Count(1);
                    if ((int)Get(Views[0], "Id") != 103)
                        throw new Exception("Cascade deletion removed the independent view");
                    Call("UndoAnnotations", false);
                    phase = 26;
                }
                else if (phase == 26)
                {
                    Count(4);
                    evidence.Add(new
                    {
                        craft = crafts[index],
                        deleteViewUndoRedo = true,
                        keepAndCascadeProjectedViews = true
                    });
                    index++;
                    phase = 0;
                    frames = 0;
                    if (index == crafts.Length)
                    {
                        CheckReport(instance);
                        WriteEvidence(instance);
                        if (largeFixture != null) phase = 30;
                        else Finish();
                    }
                }
            }
        }
        catch (Exception e) { finished = true; File.WriteAllText(Path.Combine(instance, "drawing-acceptance-error-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"), "Phase " + phase + "\n" + e); Console.WriteLine("[Drawing QA] " + e); KSA.Program.Instance.RequestExit(); }
    }
}
