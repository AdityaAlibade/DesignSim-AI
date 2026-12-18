using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DesignSim.Core.Features;
using DesignSim.Core.Models;
using DesignSim.Plugin.Services;
using DesignSim.Plugin.ViewModels;
using DesignSim.Plugin.Views;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

int passed = 0;
int failed = 0;

void Assert(string name, bool condition)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}");
    }
}

async Task<int> RunAsync()
{
    // 1. Day 2 Regression: JSON Compatibility & nullable handling
    const string mountingPlateJson = """
    {
      "schema_version": "1.0",
      "status": "ready",
      "model_type": "mounting_plate",
      "units": "mm",
      "parameters": {
        "length": 100,
        "width": 60,
        "thickness": 5,
        "height": null,
        "radius": null,
        "diameter": null,
        "hole_diameter": 8,
        "hole_count": 4,
        "edge_offset": 10,
        "hole_positions": null
      },
      "material": "aluminium",
      "missing_parameters": [],
      "clarification_questions": []
    }
    """;

    var parsedMp = JsonSerializer.Deserialize<DesignSpecification>(mountingPlateJson);
    Assert("Regression 1: Deserialize mounting_plate JSON with nullables preserved",
        parsedMp is not null &&
        parsedMp.Status == "ready" &&
        parsedMp.ModelType == "mounting_plate" &&
        parsedMp.Parameters.Length == 100 &&
        parsedMp.Parameters.Width == 60 &&
        parsedMp.Parameters.Thickness == 5 &&
        parsedMp.Parameters.Height is null &&
        parsedMp.Parameters.Radius is null &&
        parsedMp.Parameters.Diameter is null &&
        parsedMp.Parameters.HoleDiameter == 8 &&
        parsedMp.Parameters.HoleCount == 4 &&
        parsedMp.Parameters.EdgeOffset == 10 &&
        parsedMp.Material == "aluminium");

    const string clarificationJson = """
    {
      "schema_version": "1.0",
      "status": "needs_clarification",
      "model_type": "rectangular_plate",
      "units": "mm",
      "parameters": {
        "length": 100,
        "width": 60,
        "thickness": null
      },
      "material": "unspecified",
      "missing_parameters": ["thickness"],
      "clarification_questions": ["What should be the thickness of the rectangular plate?"]
    }
    """;

    var parsedClarify = JsonSerializer.Deserialize<DesignSpecification>(clarificationJson);
    Assert("Regression 2: Deserialize needs_clarification without turning null into 0",
        parsedClarify is not null &&
        parsedClarify.Status == "needs_clarification" &&
        parsedClarify.Parameters.Thickness is null &&
        parsedClarify.MissingParameters.Contains("thickness") &&
        parsedClarify.ClarificationQuestions.Count == 1);

    // 2. Regression: Empty prompt rejection
    {
        var handler = new StubHttpHandler(_ => throw new InvalidOperationException("Should not call HTTP"));
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "   ";
        await vm.GenerateCadAsync();
        Assert("Regression 3: Empty prompt rejected without HTTP or CAD call",
            vm.CurrentState == SidebarState.ValidationFailed &&
            cad.CallCount == 0 &&
            handler.RequestCount == 0);
    }

    // 3. Regression: Dynamic rectangular plate generation
    {
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0","ai_provider":"mock"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":135,"width":75,"thickness":7},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}""");
            if (path == "/validate")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":135,"width":75,"thickness":7},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}}""");
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":10125,"area_meaning":"Footprint","gross_volume_mm3":70875,"removed_volume_mm3":0,"net_volume_mm3":70875,"material":"unspecified","material_density_kg_m3":null,"estimated_mass_grams":null,"warnings":[],"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm.";
        await vm.GenerateCadAsync();

        Assert("Regression 4: Dynamic rectangular plate extracted, edited fields populated, unspecified mass shown safely",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.WorkflowStage == DesignWorkflowStage.Generated &&
            vm.DesignRevision == 1 &&
            vm.DisplayModelType == "Rectangular Plate" &&
            vm.EditLength == "135" &&
            vm.EditWidth == "75" &&
            vm.EditThickness == "7" &&
            vm.ShowLengthWidthFields &&
            vm.ShowThicknessField &&
            !vm.ShowMountingHoleFields &&
            vm.AnalysisMassDisplay == "Unavailable (density unknown)" &&
            cad.CallCount == 1);
    }

    // 4. Regression: CadParameterMapper shapes & explicit hole_positions precedence
    {
        var mapMp = CadParameterMapper.TryMap(parsedMp);
        Assert("Regression 5: CadParameterMapper maps 4-hole mounting_plate cleanly",
            mapMp.IsSupported &&
            mapMp.Plan?.Operation == CadOperationKind.MountingPlate &&
            mapMp.Plan.MountingPlate?.HoleCount == 4);

        var explicitMp = new DesignSpecification
        {
            Status = "ready",
            ModelType = "mounting_plate",
            Units = "mm",
            Parameters = new DesignParameters
            {
                Length = 100,
                Width = 60,
                Thickness = 5,
                HoleCount = 4,
                HoleDiameter = 6,
                HolePositions = new List<HolePosition>
                {
                    new() { X = 15, Y = 15 },
                    new() { X = 85, Y = 15 },
                    new() { X = 85, Y = 45 },
                    new() { X = 15, Y = 45 }
                }
            }
        };
        var mapExplicit = CadParameterMapper.TryMap(explicitMp);
        Assert("CadParameterMapper supports 4 explicit hole_positions without requiring edge_offset",
            mapExplicit.IsSupported &&
            mapExplicit.Plan?.Operation == CadOperationKind.MountingPlate &&
            mapExplicit.Plan.MountingPlate?.ExplicitHoles?.Count == 4);

        var mapFlange = CadParameterMapper.TryMap(new DesignSpecification
        {
            Status = "ready",
            ModelType = "circular_flange",
            Units = "mm",
            Parameters = new DesignParameters
            {
                OuterDiameter = 120,
                InnerDiameter = 40,
                Thickness = 12,
                BoltHoleCount = 6,
                BoltHoleDiameter = 10,
                BoltCircleDiameter = 85
            }
        });
        Assert("CadParameterMapper maps complete circular_flange cleanly",
            mapFlange.IsSupported &&
            mapFlange.Plan?.Operation == CadOperationKind.CircularFlange &&
            mapFlange.Plan.Flange?.BoltHoleCount == 6);

        var mapBoxHeightOnly = CadParameterMapper.TryMap(new DesignSpecification
        {
            Status = "ready",
            ModelType = "box",
            Units = "mm",
            Parameters = new DesignParameters { Length = 100, Width = 60, Height = 40 }
        });
        Assert("Master Audit: CadParameterMapper maps height-only box and inferred explicit hole count cleanly",
            mapBoxHeightOnly.IsSupported &&
            mapBoxHeightOnly.Plan?.Box?.Height == 40.0 &&
            CadParameterMapper.TryMap(new DesignSpecification
            {
                Status = "ready",
                ModelType = "mounting_plate",
                Units = "mm",
                Parameters = new DesignParameters
                {
                    Length = 100,
                    Width = 60,
                    Thickness = 5,
                    HoleDiameter = 8,
                    HolePositions = new List<HolePosition> { new() { X = 20, Y = 30 }, new() { X = 80, Y = 30 } }
                }
            }).IsSupported);

        var mapLBracketIncomplete = CadParameterMapper.TryMap(new DesignSpecification
        {
            Status = "ready",
            ModelType = "l_bracket",
            Units = "mm",
            Parameters = new DesignParameters { Length = 80, Width = 50, Thickness = 6 }
        });
        Assert("Regression 6: CadParameterMapper rejects L-bracket missing height",
            !mapLBracketIncomplete.IsSupported && (mapLBracketIncomplete.ErrorMessage?.Contains("height") ?? false));
    }

    // 5. Clarification Interface: Multi-round + POST /clarify + fallback + preserve recognized dims
    {
        string? capturedClarifyBody = null;
        int clarifyCalls = 0;
        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0","ai_provider":"mock"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, clarificationJson);
            if (path == "/clarify")
            {
                clarifyCalls++;
                capturedClarifyBody = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}""");
            }
            if (path == "/validate")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}}""");
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":0,"net_volume_mm3":30000,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":81,"warnings":[],"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "Create a rectangular plate of length 100 mm and width 60 mm.";
        await vm.GenerateCadAsync();
        if (vm.CurrentState != SidebarState.ClarificationRequired)
        {
            Console.WriteLine($"  [DIAG Clarify1] state={vm.CurrentState} status={vm.StatusMessage}");
        }

        Assert("Clarification Test 1: Incomplete design enters ClarificationRequired and blocks CAD/regeneration",
            vm.CurrentState == SidebarState.ClarificationRequired &&
            vm.IsClarificationRequired &&
            !vm.CanEditOrRegenerate &&
            !vm.CanApplyModification &&
            vm.EditLength == "100" &&
            vm.EditWidth == "60" &&
            vm.EditThickness == "" &&
            cad.CallCount == 0);

        vm.ClarificationAnswerText = "Thickness should be 5 mm.";
        await vm.SubmitClarificationAsync();

        Assert("Clarification Test 2: POST /clarify sends original_prompt and completes validated CAD generation",
            clarifyCalls == 1 &&
            (capturedClarifyBody?.Contains("original_prompt") ?? false) &&
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            !vm.IsClarificationRequired &&
            vm.EditLength == "100" &&
            vm.EditWidth == "60" &&
            vm.EditThickness == "5" &&
            cad.CallCount == 1);
    }

    // 6. Dynamic Parameter Editing & Immediate UI Validation (empty != 0, negative, NaN, non-int holes, flange validation)
    {
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, mountingPlateJson);
            if (path == "/validate")
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{mountingPlateJson}}}");
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":1005.309649,"net_volume_mm3":28994.690351,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":78.285664,"warnings":[],"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "100x60x5 aluminium mounting plate";
        await vm.GenerateCadAsync();

        int reqCountBeforeValidation = handler.RequestCount;
        int cadCountBeforeValidation = cad.CallCount;

        // 6a Empty mandatory dimension rejected (not converted to 0)
        vm.EditThickness = "";
        await vm.ValidateAndRegenerateAsync();
        bool rejectedEmpty = vm.CurrentState == SidebarState.ValidationFailed &&
            vm.HasDraftValidationError &&
            vm.DraftValidationError.Contains("thickness") &&
            handler.RequestCount == reqCountBeforeValidation &&
            cad.CallCount == cadCountBeforeValidation;

        // 6b Negative dimension rejected before backend/CAD
        vm.EditThickness = "-5";
        await vm.ValidateAndRegenerateAsync();
        bool rejectedNeg = vm.CurrentState == SidebarState.ValidationFailed &&
            handler.RequestCount == reqCountBeforeValidation;

        // 6c Non-finite string ("NaN" / "Infinity") rejected
        vm.EditThickness = "NaN";
        await vm.ValidateAndRegenerateAsync();
        bool rejectedNan = vm.CurrentState == SidebarState.ValidationFailed &&
            handler.RequestCount == reqCountBeforeValidation;

        // 6d Non-integer hole count rejected
        vm.EditThickness = "5";
        vm.EditHoleCount = "4.5";
        await vm.ValidateAndRegenerateAsync();
        bool rejectedFloatHoleCount = vm.CurrentState == SidebarState.ValidationFailed &&
            vm.DraftValidationError.Contains("integer") &&
            handler.RequestCount == reqCountBeforeValidation;

        Assert("Parameter Validation: Empty, negative, NaN, and fractional hole_count rejected in UI before HTTP/CAD",
            rejectedEmpty && rejectedNeg && rejectedNan && rejectedFloatHoleCount &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 5);
    }

    // 7. Validate & Regenerate Workflow + Safe Entity Replacement + Backend Reject Preserves Original
    {
        bool failValidate = false;
        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, mountingPlateJson);
            if (path == "/validate")
            {
                if (failValidate)
                    return JsonResp(HttpStatusCode.OK, """{"valid":false,"errors":["Edge offset leaves insufficient ligament width."],"warnings":[],"specification":""" + mountingPlateJson + "}");
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                string body = await req.Content!.ReadAsStringAsync();
                bool is8mm = body.Contains("\"thickness\":8") || body.Contains("\"thickness\": 8");
                if (is8mm)
                    return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":48000,"removed_volume_mm3":1608.495439,"net_volume_mm3":46391.5045614,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":125.2570623,"warnings":[],"assumptions":[]}""");
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":1005.309649,"net_volume_mm3":28994.6903509,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":78.2856639,"warnings":[],"assumptions":[]}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "100x60x5 aluminium mounting plate";
        await vm.GenerateCadAsync();

        string originalEntityId = vm.TrackedEntityIdDisplay;
        Assert("Regeneration Baseline: Revision=1 and original volume=28,994.6904 mm^3",
            vm.DesignRevision == 1 &&
            vm.AnalysisNetVolumeDisplay.Contains("28,994.6904"));

        // Invalid backend validation rejects CAD regeneration and preserves original spec & analysis
        failValidate = true;
        vm.EditThickness = "8";
        await vm.ValidateAndRegenerateAsync();
        Assert("Regeneration Rejected by Backend: Preserves original thickness=5, analysis, and entity ID",
            vm.CurrentState == SidebarState.ValidationFailed &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 5 &&
            vm.EditThickness == "5" &&
            vm.DesignRevision == 1 &&
            vm.TrackedEntityIdDisplay == originalEntityId &&
            cad.CallCount == 1);

        // Valid regeneration updates spec, replaces previous entity ID, increments revision, refreshes analysis
        failValidate = false;
        vm.EditThickness = "8";
        Assert("Pending draft edit marks WorkflowStage as ModifiedAwaitingValidation",
            vm.WorkflowStage == DesignWorkflowStage.ModifiedAwaitingValidation && vm.HasPendingDraftEdits);

        await vm.ValidateAndRegenerateAsync();
        Assert("Regeneration Success: Passes previousEntityId, increments revision=2, updates volume=46,391.5046 and mass=125.2571",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.DesignRevision == 2 &&
            cad.CallCount == 2 &&
            cad.LastPreviousEntityId == originalEntityId &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 8 &&
            vm.AnalysisNetVolumeDisplay.Contains("46,391.5046") &&
            vm.AnalysisMassDisplay.Contains("125.2571"));
    }

    // 8. Natural Language Modification Reference Case (100x60x5 -> 8 mm) & Failure Preservation
    {
        bool failModify = false;
        const string modifiedMpJson = """
        {
          "schema_version": "1.0",
          "status": "ready",
          "model_type": "mounting_plate",
          "units": "mm",
          "parameters": {
            "length": 100,
            "width": 60,
            "thickness": 8,
            "hole_diameter": 8,
            "hole_count": 4,
            "edge_offset": 10
          },
          "material": "aluminium",
          "missing_parameters": [],
          "clarification_questions": []
        }
        """;

        string? capturedModifyJson = null;
        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, mountingPlateJson);
            if (path == "/modify")
            {
                capturedModifyJson = await req.Content!.ReadAsStringAsync();
                if (failModify)
                    return JsonResp(HttpStatusCode.UnprocessableEntity, """{"status":"error","error_code":"ENGINEERING_VALIDATION_FAILED","message":"Thickness must be > 0","details":["Invalid thickness"]}""");
                return JsonResp(HttpStatusCode.OK, modifiedMpJson);
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                string body = await req.Content!.ReadAsStringAsync();
                if (body.Contains("\"thickness\":8") || body.Contains("\"thickness\": 8"))
                    return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":48000,"removed_volume_mm3":1608.495439,"net_volume_mm3":46391.5045614,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":125.2570623,"warnings":[],"assumptions":[]}""");
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":1005.309649,"net_volume_mm3":28994.6903509,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":78.2856639,"warnings":[],"assumptions":[]}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "Create mounting plate";
        await vm.GenerateCadAsync();

        failModify = true;
        vm.ModificationInstructionText = "Change thickness to -5 mm";
        await vm.ApplyModificationAsync();
        Assert("Modification Failure (422): Preserves original spec (5 mm), analysis (28,994.6904), and skips CAD",
            vm.CurrentState == SidebarState.ValidationFailed &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 5 &&
            vm.AnalysisNetVolumeDisplay.Contains("28,994.6904") &&
            cad.CallCount == 1);

        failModify = false;
        vm.ModificationInstructionText = "Increase the thickness to 8 mm.";
        await vm.ApplyModificationAsync();
        Assert("Modification Reference Case: POST /modify preserves unchanged params and regenerates 46,391.5046 mm^3 / 125.2571 g",
            (capturedModifyJson?.Contains("Increase the thickness to 8 mm.") ?? false) &&
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 8 &&
            vm.LastSuccessfulSpecification?.Parameters.Length == 100 &&
            vm.LastSuccessfulSpecification?.Parameters.HoleCount == 4 &&
            vm.AnalysisNetVolumeDisplay.Contains("46,391.5046") &&
            vm.AnalysisMassDisplay.Contains("125.2571") &&
            string.IsNullOrEmpty(vm.ModificationInstructionText) &&
            cad.CallCount == 2);
    }

    // 9. Document Context Isolation, Deleted Entity Recovery & Mid-Request Document Switch Guard
    {
        var tcs = new TaskCompletionSource<HttpResponseMessage>();
        var docProvider = new FakeDocumentContextProvider("doc-A", "Bracket_A.dwg");

        var handler = new StubHttpHandler(async (req, ct) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
            {
                string body = await req.Content!.ReadAsStringAsync(ct);
                if (body.Contains("WAIT_SWITCH"))
                    return await tcs.Task;
                if (body.Contains("cylinder"))
                    return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"cylinder","units":"mm","parameters":{"radius":20,"height":50},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}""");
                return JsonResp(HttpStatusCode.OK, mountingPlateJson);
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync(ct);
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                string body = await req.Content!.ReadAsStringAsync(ct);
                if (body.Contains("cylinder"))
                    return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"cylinder","units":"mm","area_mm2":8796.4594,"area_meaning":"Total surface area","gross_volume_mm3":62831.8530718,"removed_volume_mm3":0,"net_volume_mm3":62831.8530718,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":169.6460033,"warnings":[],"assumptions":[]}""");
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":1005.309649,"net_volume_mm3":28994.6903509,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":78.2856639,"warnings":[],"assumptions":[]}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad, docProvider);

        // Generate in Drawing A
        vm.PromptText = "Mounting plate in A";
        await vm.GenerateCadAsync();
        string entityInA = vm.TrackedEntityIdDisplay;

        // Switch to Drawing B -> clean isolated state
        docProvider.SwitchTo("doc-B", "Shaft_B.dwg");
        Assert("Document Isolation 1: Switching to Drawing B clears Drawing A design context without deleting A",
            vm.ActiveDocumentName == "Shaft_B.dwg" &&
            !vm.HasDesignParameters &&
            vm.DesignRevision == 0 &&
            vm.TrackedEntityIdDisplay == "None");

        // Generate cylinder in Drawing B -> verify Section 16 Cylinder Reference Values
        vm.PromptText = "cylinder radius 20 height 50";
        await vm.GenerateCadAsync();
        Assert("Document Isolation 2 & Cylinder Reference: Drawing B shows 62,831.8531 mm^3 and 169.6460 g",
            vm.LastSuccessfulSpecification?.ModelType == "cylinder" &&
            vm.ShowCylinderFields &&
            vm.EditRadius == "20" &&
            vm.EditHeight == "50" &&
            vm.AnalysisNetVolumeDisplay.Contains("62,831.8531") &&
            vm.AnalysisMassDisplay.Contains("169.6460"));

        // Switch back to Drawing A -> restores Drawing A context & entity ID!
        docProvider.SwitchTo("doc-A", "Bracket_A.dwg");
        Assert("Document Isolation 3: Switching back to Drawing A restores original spec and entity ID",
            vm.ActiveDocumentName == "Bracket_A.dwg" &&
            vm.LastSuccessfulSpecification?.ModelType == "mounting_plate" &&
            vm.TrackedEntityIdDisplay == entityInA &&
            vm.AnalysisNetVolumeDisplay.Contains("28,994.6904"));

        // Test deleted entity safe recovery in Drawing A
        cad.SimulatePreviousEntityDeletedNextCall = true;
        await vm.ValidateAndRegenerateAsync();
        Assert("Deleted Entity Safe Recovery: Regenerates fresh replacement solid and informs user",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.StatusMessage.Contains("no longer present"));

        // Test stale response guard when drawing switches mid-request
        int cadCallsBeforeSwitch = cad.CallCount;
        vm.PromptText = "WAIT_SWITCH test";
        var inFlight = vm.GenerateCadAsync();
        await Task.Delay(30);
        docProvider.SwitchTo("doc-B", "Shaft_B.dwg");
        tcs.SetResult(JsonResp(HttpStatusCode.OK, mountingPlateJson));
        await inFlight;

        Assert("Document Switch Guard: Stale response from Drawing A never calls CAD or overwrites Drawing B",
            cad.CallCount == cadCallsBeforeSwitch &&
            vm.ActiveDocumentName == "Shaft_B.dwg" &&
            vm.LastSuccessfulSpecification?.ModelType == "cylinder");
    }

    // 10. Separate Geometry vs Analysis Failure, Reset Design & Export JSON
    {
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"l_bracket","units":"mm","parameters":{"length":80,"width":50,"height":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}""");
            if (path == "/validate")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"l_bracket","units":"mm","parameters":{"length":80,"width":50,"height":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}}""");
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.InternalServerError, """{"status":"error","error_code":"ANALYSIS_ERROR","message":"Analysis service failure"}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "L-bracket 80x50x60x5";
        await vm.GenerateCadAsync();

        Assert("Separate Geometry vs Analysis Failure: CAD succeeds cleanly while reporting analysis unavailable",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.AnalysisStatusText.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
            vm.StatusMessage.Contains("Engineering analysis unavailable"));

        // Export validated JSON without secrets
        string exportPath = Path.Combine(Path.GetTempPath(), $"designsim_export_{Guid.NewGuid():N}.json");
        try
        {
            bool exported = vm.ExportSpecificationJson(exportPath, out _);
            string exportedContent = exported && File.Exists(exportPath) ? File.ReadAllText(exportPath) : string.Empty;
            var roundTrip = !string.IsNullOrEmpty(exportedContent) ? JsonSerializer.Deserialize<DesignSpecification>(exportedContent) : null;
            Assert("Export Specification: Writes clean validated JSON contract without secrets",
                exported && roundTrip is not null && roundTrip.ModelType == "l_bracket" && roundTrip.Parameters.Height == 60);
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }

        // Reset design clears UI & context without deleting CAD geometry
        int cadCallsBeforeReset = cad.CallCount;
        vm.ResetDesign();
        Assert("Reset Design: Clears UI, draft, analysis, and revision without deleting CAD geometry",
            vm.PromptText == "" &&
            !vm.HasDesignParameters &&
            vm.DesignRevision == 0 &&
            vm.TrackedEntityIdDisplay == "None" &&
            !vm.CanExportSpecification &&
            cad.CallCount == cadCallsBeforeReset);
    }

    // 11. Sketch Upload Compatibility (Valid, Clarify, Sanitized 502 without Pydantic traceback)
    {
        string tempPng = Path.Combine(Path.GetTempPath(), $"designsim_sketch_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tempPng, [137, 80, 78, 71, 13, 10, 26, 10]); // PNG signature bytes

        try
        {
            // Minimal valid 1x1 PNG for WPF BitmapImage
            byte[] onePxPng = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
            File.WriteAllBytes(tempPng, onePxPng);

            int mode = 0;
            var handler = new StubHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/generate/image")
                {
                    if (mode == 0)
                        return JsonResp(HttpStatusCode.OK, clarificationJson);
                    return JsonResp(HttpStatusCode.BadGateway, """{"status":"error","error_code":"AI_INTERPRETATION_ERROR","message":"Sketch interpretation output could not be mapped to a valid CAD specification.","details":["2 validation errors for DesignSpecification\nstatus: Input should be ready"]}""");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var api = new ApiClient("http://127.0.0.1:8000", handler);
            using var vm = new MainViewModel(api, new FakeCadService());
            vm.SelectSketch(tempPng);
            await vm.UploadSketchToBackendAsync();
            Assert("Sketch Upload: Incomplete sketch triggers ClarificationRequired and blocks CAD",
                vm.CurrentState == SidebarState.ClarificationRequired &&
                vm.IsClarificationRequired &&
                vm.MissingParametersText == "thickness");

            mode = 1;
            vm.RemoveSketch();
            vm.SelectSketch(tempPng);
            await vm.UploadSketchToBackendAsync();
            Assert("Sketch Upload 502: Sanitizes raw Pydantic validation tracebacks out of StatusMessage",
                vm.CurrentState == SidebarState.ErrorOccurred &&
                !vm.StatusMessage.Contains("validation errors for DesignSpecification"));
        }
        finally
        {
            if (File.Exists(tempPng)) File.Delete(tempPng);
        }
    }

    // 12. Regression: Reject invalid sketch extension & HttpClient timeout/malformed JSON/503
    {
        var handler = new StubHttpHandler(_ => JsonResp(HttpStatusCode.NotImplemented, """{"detail":"Not implemented"}"""));
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, new FakeCadService());

        string badFile = Path.Combine(Path.GetTempPath(), $"designsim_bad_{Guid.NewGuid():N}.txt");
        File.WriteAllText(badFile, "not an image");
        try
        {
            vm.SelectSketch(badFile);
            Assert("Regression 7: Reject invalid sketch file extension",
                vm.CurrentState == SidebarState.ValidationFailed && !vm.HasSketch);
        }
        finally
        {
            File.Delete(badFile);
        }

        // Malformed JSON handling
        var badJsonHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{not valid json", Encoding.UTF8, "application/json")
        });
        using var badJsonApi = new ApiClient("http://127.0.0.1:8000", badJsonHandler);
        var malformedRes = await badJsonApi.GenerateFromTextAsync("test");
        Assert("HttpClient: Handles malformed backend JSON cleanly",
            !malformedRes.IsSuccess && (malformedRes.ErrorMessage?.Contains("Invalid JSON") ?? false));

        // HTTP 503 structured error
        var offlineProviderHandler = new StubHttpHandler(_ =>
            JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"AI_PROVIDER_UNAVAILABLE","message":"Ollama service offline","details":["Port 11434 refused"]}"""));
        using var errApi = new ApiClient("http://127.0.0.1:8000", offlineProviderHandler);
        var res503 = await errApi.GenerateFromTextAsync("test");
        Assert("Regression 8: ApiClient parses structured ErrorResponse on HTTP 503",
            !res503.IsSuccess && res503.StatusCode == HttpStatusCode.ServiceUnavailable &&
            (res503.ErrorMessage?.Contains("Ollama service offline") ?? false));
    }

    // 12b. Dynamic UI Visibility & Editable Flange/Box/LBracket Validation
    {
        const string flangeJson = """
        {
          "schema_version": "1.0",
          "status": "ready",
          "model_type": "circular_flange",
          "units": "mm",
          "parameters": {
            "outer_diameter": 120,
            "inner_diameter": 40,
            "thickness": 12,
            "bolt_hole_count": 6,
            "bolt_hole_diameter": 10,
            "bolt_circle_diameter": 85
          },
          "material": "mild_steel",
          "missing_parameters": [],
          "clarification_questions": []
        }
        """;

        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, flangeJson);
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"circular_flange","units":"mm","area_mm2":10053.0,"area_meaning":"Annular footprint","gross_volume_mm3":120637.15,"removed_volume_mm3":5654.86,"net_volume_mm3":114982.29,"material":"mild_steel","material_density_kg_m3":7850,"estimated_mass_grams":902.61,"warnings":[],"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "Circular flange OD 120 ID 40 thickness 12";
        await vm.GenerateCadAsync();

        bool flangeFieldsVisible = vm.ShowFlangeFields &&
            vm.ShowThicknessField &&
            !vm.ShowLengthWidthFields &&
            vm.EditOuterDiameter == "120" &&
            vm.EditInnerDiameter == "40" &&
            vm.EditBoltHoleCount == "6" &&
            vm.EditMaterial == "mild_steel";

        // Clearing bolt_circle_diameter when bolt_hole_count > 0 must be rejected cleanly
        int reqsBeforeInvalidFlange = handler.RequestCount;
        vm.EditBoltCircleDiameter = "";
        await vm.ValidateAndRegenerateAsync();
        bool rejectedMissingPcd = vm.CurrentState == SidebarState.ValidationFailed &&
            vm.DraftValidationError.Contains("bolt_circle_diameter") &&
            handler.RequestCount == reqsBeforeInvalidFlange;

        // Restoring valid PCD + updating thickness passes cleanly
        vm.EditBoltCircleDiameter = "85";
        vm.EditThickness = "15";
        await vm.ValidateAndRegenerateAsync();
        bool flangeRegenerated = vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.LastSuccessfulSpecification?.Parameters.Thickness == 15 &&
            vm.DesignRevision == 2;

        Assert("Dynamic Flange Editing: Shows flange fields cleanly, rejects missing PCD, and regenerates on valid edit",
            flangeFieldsVisible && rejectedMissingPcd && flangeRegenerated);
    }

    // 12c. Box Parameter Editing (Height synced cleanly) & HttpClient Timeout Handling
    {
        const string boxJson = """
        {
          "schema_version": "1.0",
          "status": "ready",
          "model_type": "box",
          "units": "mm",
          "parameters": { "length": 100, "width": 60, "thickness": 5 },
          "material": "aluminium",
          "missing_parameters": [],
          "clarification_questions": []
        }
        """;

        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, boxJson);
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"box","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":0,"net_volume_mm3":30000,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":81,"warnings":[],"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "Box 100x60x5 aluminium";
        await vm.GenerateCadAsync();

        bool boxInit = vm.ShowLengthWidthFields && vm.ShowHeightField && !vm.ShowThicknessField &&
            vm.EditHeight == "5" && vm.AnalysisNetVolumeDisplay.Contains("30,000.0000") &&
            vm.AnalysisMassDisplay.Contains("81.0000");

        vm.EditHeight = "12";
        await vm.ValidateAndRegenerateAsync();
        bool boxUpdated = vm.LastSuccessfulSpecification?.Parameters.Thickness == 12 &&
            vm.LastSuccessfulSpecification?.Parameters.Height == 12 &&
            vm.DesignRevision == 2;

        Assert("Dynamic Box Editing & Reference Values: Shows Height field, displays 30,000 mm^3 / 81 g, and regenerates cleanly",
            boxInit && boxUpdated);

        // HttpClient request timeout
        var slowHandler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(500, ct);
            return JsonResp(HttpStatusCode.OK, boxJson);
        });
        using var timeoutApi = new ApiClient("http://127.0.0.1:8000", slowHandler, timeout: TimeSpan.FromMilliseconds(40));
        var timeoutResult = await timeoutApi.GenerateFromTextAsync("slow prompt");
        Assert("HttpClient Timeout: Reports IsTimeout and cleans up cleanly without crashing",
            !timeoutResult.IsSuccess && timeoutResult.IsTimeout);
    }

    // 13. Offline -> Recovery & Duplicate/Cancel guard
    {
        bool offline = true;
        var tcs = new TaskCompletionSource<HttpResponseMessage>();
        var handler = new StubHttpHandler(async (req, ct) =>
        {
            if (offline) throw new HttpRequestException("Connection refused");
            if (req.RequestUri!.AbsolutePath == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            using var _ = ct.Register(() => tcs.TrySetCanceled(ct));
            return await tcs.Task;
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, new FakeCadService());
        vm.PromptText = "Create box";
        await vm.GenerateCadAsync();
        bool offlineHandled = vm.CurrentState == SidebarState.BackendDisconnected && !vm.IsBusy && vm.CanGenerate;

        offline = false;
        await vm.CheckBackendHealthAsync();
        bool recovered = vm.IsBackendConnected && vm.CurrentState == SidebarState.Ready;

        var first = vm.GenerateCadAsync();
        await Task.Delay(30);
        await vm.GenerateCadAsync(); // Ignored due to IsBusy
        vm.CancelCurrentRequest();
        await first;

        Assert("Regression 9: Backend offline, recovery, duplicate request blocking, and cancellation",
            offlineHandled && recovered && vm.CurrentState == SidebarState.RequestCancelled && !vm.IsBusy && vm.CanGenerate);
    }

    // 14. Member 2 Integration Surface, Copy-Local=False & Command Registration Verification (host-independent)
    {
        var regenMethod = typeof(ICadIntegrationService).GetMethod(nameof(ICadIntegrationService.RegenerateGeometry));
        var genMethod = typeof(ICadIntegrationService).GetMethod(nameof(ICadIntegrationService.GenerateGeometry));
        var implType = typeof(CadIntegrationService);

        string outDir = AppContext.BaseDirectory;
        bool noAcCopied = Directory.GetFiles(outDir, "Ac*Mgd*.dll").Length == 0;
        bool cadDllPresent = File.Exists(Path.Combine(outDir, "DesignSim.CadEngine.dll"));

        // Verify all 12 Day 1-3 [CommandMethod("...")] attributes in CadTestCommands.cs without duplicates
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "plugin", "DesignSim.sln")))
        {
            dir = Directory.GetParent(dir)?.FullName;
        }
        bool commandsValid = false;
        if (dir is not null)
        {
            string cmdSrc = File.ReadAllText(Path.Combine(dir, "plugin", "DesignSim.CadEngine", "Commands", "CadTestCommands.cs"));
            var matches = System.Text.RegularExpressions.Regex.Matches(cmdSrc, @"\[CommandMethod\(""([A-Z0-9_]+)""\)\]");
            var names = matches.Select(m => m.Groups[1].Value).ToList();
            string[] requiredCommands =
            {
                "DSLINE", "DSRECTANGLE", "DSCIRCLE", "CREATEBOX", "DSCYLINDER",
                "DSEXTRUDE", "DSBOOLEAN", "DSPLATE", "DSMOUNTINGPLATE",
                "DSLBRACKET", "DSFLANGE", "DSREGENERATE"
            };
            commandsValid = names.Count == names.Distinct(StringComparer.OrdinalIgnoreCase).Count() &&
                            requiredCommands.All(c => names.Contains(c));
        }

        Assert("Member 2 Integration: ICadIntegrationService adapter + CopyLocal=False + 12 unique CommandMethods verified",
            regenMethod is not null &&
            genMethod is not null &&
            typeof(ICadIntegrationService).IsAssignableFrom(implType) &&
            noAcCopied &&
            cadDllPresent &&
            commandsValid);
    }

    // 14. Day 4 UI & Session Features: Health AI availability, Sketch Review (unlocked file), Hole Coordinates, Diff, History/Undo/Restore, 409 Conflict, and 501 Report
    {
        byte[] samplePng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        string sketchTemp = Path.Combine(Path.GetTempPath(), $"designsim_d4_sketch_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(sketchTemp, samplePng);

        bool return409NextModify = false;
        var handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0","ai_provider":"ollama","configured_model":"gemma4:latest","ollama_configured":true,"provider_ready":false,"provider_available":false,"provider_status":"unreachable"}""");
            }
            if (path == "/generate/image")
            {
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5,"hole_count":4,"hole_diameter":8,"edge_offset":10},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}""");
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/modify")
            {
                if (return409NextModify)
                {
                    return409NextModify = false;
                    return JsonResp(HttpStatusCode.Conflict, """{"status":"error","error_code":"STALE_DESIGN_REVISION","message":"Design revision is stale.","details":[]}""");
                }
                string rawBody = await req.Content!.ReadAsStringAsync();
                var modReq = JsonSerializer.Deserialize<ModificationRequest>(rawBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
                DesignSpecification next = modReq.Specification.DeepClone();
                next.Parameters.Thickness = 8.0;
                var resp = JsonResp(HttpStatusCode.OK, JsonSerializer.Serialize(next));
                resp.Headers.Add("X-Design-Revision", "2");
                return resp;
            }
            if (path == "/analyze")
            {
                string body = await req.Content!.ReadAsStringAsync();
                double netVol = body.Contains("\"thickness\":8", StringComparison.OrdinalIgnoreCase) ? 46391.5046 : 28994.6904;
                double mass = netVol * 2700.0 / 1_000_000.0;
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"model_type\":\"mounting_plate\",\"units\":\"mm\",\"area_mm2\":6000,\"area_meaning\":\"Footprint\",\"gross_volume_mm3\":30000,\"removed_volume_mm3\":1005.31,\"net_volume_mm3\":{netVol.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"material\":\"aluminium\",\"material_density_kg_m3\":2700,\"estimated_mass_grams\":{mass.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"warnings\":[],\"assumptions\":[]}}");
            }
            if (path == "/report")
            {
                return JsonResp(HttpStatusCode.NotImplemented, """{"detail":"Engineering report endpoint scheduled for Day 5."}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        // Health distinguishes backend alive vs AI unreachable
        await vm.CheckBackendHealthAsync();
        Assert("Day 4 Health: Distinguishes connected backend from unavailable AI provider",
            vm.IsBackendConnected && !vm.IsAiProviderAvailable && vm.BackendStatusText.Contains("unavailable"));

        // Select sketch into memory & verify zero file lock by deleting source before interpreting
        vm.SelectSketch(sketchTemp);
        Assert("Day 4 Sketch Preview: Loads preview thumbnail into memory",
            vm.HasSketch && vm.SketchPreviewImage is not null);
        // Copy temp sketch back right before upload while confirming prior read didn't lock file
        File.Delete(sketchTemp);
        await File.WriteAllBytesAsync(sketchTemp, samplePng);

        try
        {
            // Interpret sketch for review -> Review stage pauses CAD & populates editable params
            await vm.InterpretSketchForReviewAsync();
            bool reviewedBeforeCad = vm.WorkflowStage == DesignWorkflowStage.ParametersExtractedReview &&
                vm.IsReviewPending &&
                vm.CanEditOrRegenerate &&
                vm.EditThickness == "5" &&
                cad.CallCount == 0;
            Assert("Day 4 Sketch Review: Extracts validated parameters into draft before CAD generation", reviewedBeforeCad);

            // Switch to editable explicit hole coordinates, edit, reject invalid coord, discard edits
            vm.SwitchToExplicitHoleCoordinates();
            vm.EditableHoleCoordinates[0].XText = "15";
            bool explicitEdited = vm.HasExplicitHolePositions &&
                vm.EditableHoleCoordinates.Count == 4 &&
                vm.HasPendingDraftEdits;

            vm.EditableHoleCoordinates[0].XText = "-5";
            await vm.ValidateAndRegenerateAsync();
            bool negativeHoleRejected = vm.HasDraftValidationError && cad.CallCount == 0;

            vm.DiscardDraftEdits();
            bool editsDiscarded = !vm.HasPendingDraftEdits && vm.EditThickness == "5" && vm.EditableHoleCoordinates.Count == 0;
            Assert("Day 4 Parameter Editing: Explicit hole coords, invalid rejection, diff & DiscardDraftEdits work cleanly",
                explicitEdited && negativeHoleRejected && editsDiscarded);

            // Commit reviewed sketch -> Rev 1
            await vm.ValidateAndRegenerateAsync();
            bool rev1Committed = vm.DesignRevision == 1 && vm.RevisionHistory.Count == 1 && vm.LastSuccessfulSpecification?.Parameters.Thickness == 5;

            // Modify -> Rev 2 (Thickness 5 -> 8) & verify Parameter Comparison Diff
            vm.ModificationInstructionText = "Increase thickness to 8 mm.";
            await vm.ApplyModificationAsync();
            bool rev2Modified = vm.DesignRevision == 2 &&
                vm.RevisionHistory.Count == 2 &&
                vm.LastSuccessfulSpecification?.Parameters.Thickness == 8 &&
                vm.ParameterDiffText.Contains("5 mm -> 8 mm", StringComparison.OrdinalIgnoreCase);
            Assert("Day 4 Modification & Diff: Tracks Rev 2 and formats Parameter Comparison accurately", rev1Committed && rev2Modified);

            // Stale 409 Conflict rollback preserves Rev 2
            return409NextModify = true;
            vm.ModificationInstructionText = "Increase length by 10 mm.";
            await vm.ApplyModificationAsync();
            Assert("Day 4 Concurrency: 409 Conflict preserves Rev 2 and previous committed spec",
                vm.DesignRevision == 2 && vm.LastSuccessfulSpecification?.Parameters.Thickness == 8 && vm.RevisionHistory.Count == 2);

            // Undo Last Modification -> restores thickness 5 as Rev 3
            await vm.UndoLastModificationAsync();
            Assert("Day 4 Undo Modification: Restores thickness 5 mm cleanly via Validate + Regenerate",
                vm.DesignRevision == 3 && vm.LastSuccessfulSpecification?.Parameters.Thickness == 5 && vm.RevisionHistory.Count == 3);

            // Restore Selected Revision (Rev 2) -> succeeds, then simulated CAD failure keeps current design intact
            vm.SelectedRevisionEntry = vm.RevisionHistory[1];
            await vm.RestoreSelectedRevisionAsync();
            bool restoredRev2 = vm.DesignRevision == 4 && vm.LastSuccessfulSpecification?.Parameters.Thickness == 8;

            cad.SimulateFailureNextCall = true;
            vm.SelectedRevisionEntry = vm.RevisionHistory[0];
            await vm.RestoreSelectedRevisionAsync();
            bool failurePreservedRev4 = vm.CurrentState == SidebarState.ErrorOccurred &&
                vm.DesignRevision == 4 &&
                vm.LastSuccessfulSpecification?.Parameters.Thickness == 8;
            Assert("Day 4 Revision Restore: Validates & restores selected revision and rolls back cleanly on CAD failure",
                restoredRev2 && failurePreservedRev4);

            // Honest HTTP 501 handling for POST /report + ClearInputs preserves committed geometry
            var (reportOk, reportMsg) = await vm.ExportEngineeringReportAsync(Path.Combine(Path.GetTempPath(), "unused_report.json"));
            vm.PromptText = "extra input to clear";
            vm.ClearInputs();
            Assert("Day 4 Report & ClearInputs: Handles 501 /report honestly and clears inputs without erasing tracked design",
                !reportOk && reportMsg.Contains("501") && string.IsNullOrEmpty(vm.PromptText) && vm.DesignRevision == 4);
        }
        finally
        {
            if (File.Exists(sketchTemp)) File.Delete(sketchTemp);
        }
    }

    // 14. Day 5 Stabilization: Sync recovery retry, persisted history hydration, zero-AI restore, multi-doc hole isolation, CAD export & DB health
    {
        bool failConfirmOnce = true;
        int confirmCalls = 0;
        int restoreCalls = 0;
        string plateRev1Json = """
            {"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","material":"aluminium","parameters":{"length":100,"width":60,"thickness":5,"hole_diameter":8,"hole_count":4,"edge_offset":10}}
            """;
        string explicitPlateJson = """
            {"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","material":"aluminium","parameters":{"length":100,"width":60,"thickness":5,"hole_diameter":8,"hole_count":4,"hole_positions":[{"x":15,"y":15},{"x":75,"y":10},{"x":40,"y":45},{"x":85,"y":45}]}}
            """;

        var d5Handler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","version":"0.1.0","ai_provider":"ollama","configured_model":"gemma4:latest","ollama_configured":true,"provider_ready":true,"provider_available":true,"provider_status":"available","database_connected":false,"database_status":"unavailable","database_schema_version":0}""");
            }
            if (path == "/generate/text")
            {
                var r = JsonResp(HttpStatusCode.OK, plateRev1Json);
                r.Headers.Add("X-Design-Id", "des-d5-1");
                r.Headers.Add("X-Revision-Id", "rev-d5-1");
                r.Headers.Add("X-Design-Revision", "1");
                r.Headers.Add("X-Revision-Status", "validated");
                return r;
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":1005.3096,"net_volume_mm3":28994.6904,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":78.2857,"warnings":[],"assumptions":[]}""");
            }
            if (path.EndsWith("/confirm", StringComparison.Ordinal))
            {
                confirmCalls++;
                if (failConfirmOnce)
                {
                    failConfirmOnce = false;
                    return JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"DATABASE_UNAVAILABLE","message":"Temporary DB lock","details":[]}""");
                }
                return JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"des-d5-1","name":"D5 Plate","model_type":"mounting_plate","current_revision_id":"rev-d5-1","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-d5-1","design_id":"des-d5-1","revision_number":1,"revision_status":"committed","source_type":"text"}}""");
            }
            if (path == "/history" && req.Method == HttpMethod.Get)
            {
                return JsonResp(HttpStatusCode.OK, """{"items":[{"design_id":"des-hist-99","name":"Hist Bracket","description":"","model_type":"mounting_plate","source_type":"text","original_prompt":"loaded prompt","current_revision_id":"rev-h2","current_revision_number":2,"revision_count":2,"status":"committed","material":"aluminium","updated_at":"2026-12-08T10:00:00Z","created_at":"2026-12-08T09:00:00Z","analysis_summary":"Volume: 28994.69 mm^3"}],"total":1,"limit":25,"offset":0}""");
            }
            if (path == "/designs/des-hist-99")
            {
                string detailJson = """{"design":{"design_id":"des-hist-99","name":"Hist Bracket","model_type":"mounting_plate","source_type":"text","original_prompt":"loaded prompt","current_revision_id":"rev-h2","current_revision_number":2,"revision_count":2,"status":"committed","material":"aluminium"},"current_revision":{"revision_id":"rev-h2","design_id":"des-hist-99","revision_number":2,"source_type":"modification","revision_status":"committed","specification":__P__},"current_specification":__P__,"revisions":[{"revision_id":"rev-h1","design_id":"des-hist-99","revision_number":1,"source_type":"text","revision_status":"committed","specification":__E__},{"revision_id":"rev-h2","design_id":"des-hist-99","revision_number":2,"source_type":"modification","revision_status":"committed","specification":__P__}]}"""
                    .Replace("__P__", plateRev1Json)
                    .Replace("__E__", explicitPlateJson);
                return JsonResp(HttpStatusCode.OK, detailJson);
            }
            if (path == "/designs/des-hist-99/revisions/rev-h1/restore")
            {
                restoreCalls++;
                string resJson = """{"idempotent_replay":false,"design":{"design_id":"des-hist-99","name":"Hist Bracket","model_type":"mounting_plate","current_revision_id":"rev-h2","current_revision_number":2,"status":"committed"},"revision":{"revision_id":"rev-h3","design_id":"des-hist-99","revision_number":3,"restored_from_revision_id":"rev-h1","revision_status":"validated","source_type":"restoration","specification":__E__}}"""
                    .Replace("__E__", explicitPlateJson);
                return JsonResp(HttpStatusCode.OK, resJson);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var d5Api = new ApiClient("http://127.0.0.1:8000", d5Handler);
        var d5Cad = new FakeCadService();
        using var d5Docs = new FakeDocumentContextProvider("doc-d5-A", "D5_DrawingA.dwg");
        using var d5Vm = new MainViewModel(d5Api, d5Cad, d5Docs);

        // Day 5 Health: distinguishes DB unavailable when backend + AI are reachable
        await d5Vm.CheckBackendHealthAsync();
        Assert("Day 5 Health: Distinguishes backend/AI available vs SQLite unavailable cleanly",
            d5Vm.IsBackendConnected && d5Vm.IsAiProviderAvailable && !d5Vm.IsDatabaseAvailable);

        // Day 5 Sync Recovery: Generate succeeds locally in CAD -> /confirm 503 sets pending sync -> RetryBackendSyncAsync commits without re-running CAD
        d5Vm.PromptText = "Aluminium mounting plate 100x60x5 with 4 holes dia 8 offset 10";
        await d5Vm.GenerateCadAsync();
        bool pendingSyncSet = d5Vm.HasPendingBackendSync &&
            d5Vm.CanRetryBackendSync &&
            d5Cad.CallCount == 1 &&
            d5Cad.LastRevision == 1 &&
            d5Vm.BackendSyncStatusText.Contains("pending", StringComparison.OrdinalIgnoreCase);

        var (retryOk, _) = await d5Vm.RetryBackendSyncAsync();
        bool syncRecoveredCleanly = retryOk &&
            !d5Vm.HasPendingBackendSync &&
            d5Vm.CanRetryBackendSync == false &&
            d5Cad.CallCount == 1 &&
            confirmCalls == 2 &&
            d5Vm.BackendSyncStatusText.Contains("Synced (SQLite Rev 1)");
        Assert("Day 5 Sync Recovery: RetryBackendSyncAsync commits failed /confirm without regenerating CAD",
            pendingSyncSet && syncRecoveredCleanly);

        // Day 5 Export CAD Delegation
        var (expOk, _) = d5Vm.ExportCadGeometry("part_out.dwg", overwrite: true);
        Assert("Day 5 Export CAD: Delegates isolated DWG export cleanly via ICadIntegrationService",
            expOk && d5Cad.ExportCallCount == 1);

        // Day 5 Persisted History Load & Zero-AI Restore + Multi-Doc Explicit Hole Isolation
        await d5Vm.LoadBackendHistoryAsync();
        bool historyLoaded = d5Vm.HasBackendHistory && d5Vm.BackendHistoryItems.Count == 1;
        await d5Vm.LoadSelectedBackendDesignAsync();
        bool designHydrated = d5Vm.RevisionHistory.Count == 2 && !d5Vm.HasExplicitHolePositions && d5Vm.EditableHoleCoordinates.Count == 0;

        d5Vm.SelectedRevisionEntry = d5Vm.RevisionHistory[0]; // Rev 1 has 4 explicit holes
        await d5Vm.RestoreSelectedRevisionAsync();
        bool restoredWithExplicitHoles = restoreCalls == 1 &&
            d5Cad.LastIsRestoration &&
            d5Vm.HasExplicitHolePositions &&
            d5Vm.EditableHoleCoordinates.Count == 4;

        // Switch to empty Drawing B and verify EditableHoleCoordinates & HasExplicitHolePositions clear cleanly without leakage
        d5Docs.SwitchTo("doc-d5-B", "D5_DrawingB.dwg");
        bool noExplicitLeakToB = !d5Vm.HasExplicitHolePositions && d5Vm.EditableHoleCoordinates.Count == 0;
        d5Docs.SwitchTo("doc-d5-A", "D5_DrawingA.dwg");
        bool explicitRestoredOnA = d5Vm.HasExplicitHolePositions && d5Vm.EditableHoleCoordinates.Count == 4;
        Assert("Day 5 History Hydration, Zero-AI Restore & Explicit Hole Doc Isolation",
            historyLoaded && designHydrated && restoredWithExplicitHoles && noExplicitLeakToB && explicitRestoredOnA);

        // Strict Validation UI & Safe 409 Revision Conflict Recovery (current_revision=0, expected_revision=2 -> auto-sync & retry!)
        int strictClarCalls = 0;
        var strictHandler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI Backend","ai_provider":"ollama","configured_model":"gemma4:latest","provider_available":true,"provider_status":"connected","database_connected":true,"database_status":"connected","database_schema_version":2}""");
            }
            if (path == "/generate/text")
            {
                var r = JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"invalid","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":5,"thickness":null,"hole_diameter":10,"hole_count":1,"hole_position":"center","hole_positions":[{"x":50,"y":2.5}]},"material":"unspecified","missing_parameters":["thickness"],"validation_errors":["Plate thickness is missing.","Hole diameter of 10 mm exceeds or equals the plate width of 5 mm."],"error_title":"Incorrect Dimensions","clarification_questions":["Plate thickness is missing.","Hole diameter of 10 mm exceeds or equals the plate width of 5 mm."]}""");
                r.Headers.Add("X-Design-Id", "doc-strict-sync");
                r.Headers.Add("X-Design-Revision", "0");
                return r;
            }
            if (path == "/designs/doc-strict-sync")
            {
                return JsonResp(HttpStatusCode.OK, """{"design":{"design_id":"doc-strict-sync","name":"Strict Plate","model_type":"rectangular_plate","current_revision_id":null,"current_revision_number":0,"status":"invalid"},"current_revision":null,"revisions":[]}""");
            }
            if (path == "/clarify")
            {
                strictClarCalls++;
                string body = await req.Content!.ReadAsStringAsync();
                // Simulate initial stale client revision 2 vs committed DB 0 -> first call 409, recovered retry sends expected_revision:0 -> 200 OK
                if (strictClarCalls == 1 && body.Contains("\"expected_revision\":2", StringComparison.Ordinal))
                {
                    return JsonResp(HttpStatusCode.Conflict, """{"status":"error","error_code":"STALE_DESIGN_REVISION","message":"Design 'doc-strict-sync' is currently at revision 0; expected revision 2 is stale.","details":[]}""");
                }
                var r = JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5,"hole_diameter":10,"hole_count":1,"hole_position":"center","hole_positions":[{"x":50,"y":30}]},"material":"unspecified","missing_parameters":[],"validation_errors":[],"clarification_questions":[]}""");
                r.Headers.Add("X-Design-Id", "doc-strict-sync");
                r.Headers.Add("X-Revision-Id", "rev-strict-2");
                r.Headers.Add("X-Design-Revision", "0");
                return r;
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":392.7,"net_volume_mm3":29607.3009,"material":"unspecified","material_density_kg_m3":null,"estimated_mass_grams":null,"warnings":[],"assumptions":[]}""");
            }
            if (path == "/history")
            {
                return JsonResp(HttpStatusCode.Created, """{"idempotent_replay":false,"design":{"design_id":"doc-strict-sync","name":"Strict Plate","model_type":"rectangular_plate","current_revision_id":"rev-strict-2","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-strict-2","design_id":"doc-strict-sync","revision_number":1,"source_type":"manual_edit","revision_status":"committed"}}""");
            }
            if (path.EndsWith("/confirm", StringComparison.Ordinal))
            {
                return JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"doc-strict-sync","name":"Strict Plate","model_type":"rectangular_plate","current_revision_id":"rev-strict-2","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-strict-2","design_id":"doc-strict-sync","revision_number":1,"source_type":"clarification","revision_status":"committed"}}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var strictApi = new ApiClient("http://127.0.0.1:8000", strictHandler);
        var strictCad = new FakeCadService();
        using var strictVm = new MainViewModel(strictApi, strictCad);
        strictVm.PromptText = "Create a plate 100mm x 5mm with one 10mm diameter hole through the center.";
        await strictVm.GenerateCadAsync();
        bool invalidUiShown = strictVm.CurrentState == SidebarState.ValidationFailed &&
            strictVm.HasValidationErrorBanner &&
            strictVm.ErrorBannerTitle == "Incorrect Dimensions" &&
            strictVm.DisplayWidth == "5 mm" &&
            strictVm.DisplayThickness == "Not specified" &&
            strictVm.ValidationErrorsText.Contains("thickness is missing", StringComparison.OrdinalIgnoreCase) &&
            strictVm.ValidationErrorsText.Contains("exceeds", StringComparison.OrdinalIgnoreCase) &&
            strictCad.CallCount == 0;

        // Force simulated stale client revision=2 while DB is at revision=0 -> Safe Revision Conflict Recovery must sync to 0 & retry once cleanly!
        var backendRevProp = typeof(DesignSessionState).GetProperty("BackendRevision");
        var activeSessionField = typeof(MainViewModel).GetField("_activeSession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        object activeSessObj = activeSessionField!.GetValue(strictVm)!;
        backendRevProp!.SetValue(activeSessObj, 2);

        strictVm.ClarificationAnswerText = "Change width to 60 mm and set thickness to 5 mm.";
        await strictVm.SubmitClarificationAsync();
        bool recoveredAndGenerated = strictClarCalls == 2 &&
            strictVm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            !strictVm.HasValidationErrorBanner &&
            strictCad.CallCount == 1;
        Assert("Strict Validation UI (Incorrect Dimensions) & Safe 409 Conflict Recovery (Rev 2->0 retry)",
            invalidUiShown && recoveredAndGenerated);
    }

    if (args.Contains("--live-backend", StringComparer.OrdinalIgnoreCase))
    {
        string targetLiveUrl = Environment.GetEnvironmentVariable("DESIGNSIM_BACKEND_URL") ?? "http://127.0.0.1:8000";
        Console.WriteLine($"\n--- Running Live FastAPI Backend HTTP Integration Checks ({targetLiveUrl}) ---");
        using var liveApi = new ApiClient(targetLiveUrl);

        var health = await liveApi.CheckHealthAsync();
        Assert("Live HTTP: GET /health connected", health.IsConnected);

        // Verify OpenAPI paths include Day 3 endpoints
        using var httpRaw = new HttpClient { BaseAddress = new Uri(liveApi.BaseUrl + "/") };
        string openApi = await httpRaw.GetStringAsync("openapi.json");
        Assert("Live HTTP: OpenAPI exposes /generate/text, /generate/image, /validate, /analyze, /clarify, /modify",
            openApi.Contains("\"/generate/text\"") &&
            openApi.Contains("\"/generate/image\"") &&
            openApi.Contains("\"/validate\"") &&
            openApi.Contains("\"/analyze\"") &&
            openApi.Contains("\"/clarify\"") &&
            openApi.Contains("\"/modify\""));

        // Verify Section 16 Engineering Analysis Reference Values directly from live backend /analyze
        var refCases = new (string Name, DesignSpecification Spec, double ExpectedVol, double ExpectedMass)[]
        {
            ("Ref Plate 100x60x5", new DesignSpecification { ModelType = "rectangular_plate", Material = "aluminium", Parameters = new DesignParameters { Length = 100, Width = 60, Thickness = 5 } }, 30000.0, 81.0),
            ("Ref Mounting Plate 100x60x5 4x8@10", parsedMp!, 28994.6903509, 78.2856639),
            ("Ref Cylinder r20 h50", new DesignSpecification { ModelType = "cylinder", Material = "aluminium", Parameters = new DesignParameters { Radius = 20, Height = 50 } }, 62831.8530718, 169.6460033),
            ("Ref L-Bracket 80x50x60x5", new DesignSpecification { ModelType = "l_bracket", Material = "aluminium", Parameters = new DesignParameters { Length = 80, Width = 50, Height = 60, Thickness = 5 } }, 33750.0, 91.125),
            ("Ref Modified Plate t=8", new DesignSpecification { ModelType = "mounting_plate", Material = "aluminium", Parameters = new DesignParameters { Length = 100, Width = 60, Thickness = 8, HoleDiameter = 8, HoleCount = 4, EdgeOffset = 10 } }, 46391.5045614, 125.2570623)
        };

        foreach (var (name, spec, expVol, expMass) in refCases)
        {
            var val = await liveApi.ValidateAsync(spec);
            var ana = await liveApi.AnalyzeAsync(spec);
            Assert($"Live HTTP /validate & /analyze {name}",
                val.IsSuccess && val.Data is { Valid: true } &&
                ana.IsSuccess && ana.Data is { Valid: true } &&
                Math.Abs(ana.Data.NetVolumeMm3 - expVol) < 1e-2 &&
                ana.Data.EstimatedMassGrams.HasValue &&
                Math.Abs(ana.Data.EstimatedMassGrams.Value - expMass) < 1e-2);
        }

        // Full MainViewModel flow against live backend (text generation -> edit -> validate & regenerate -> clarify)
        var liveCad = new FakeCadService();
        using var liveVm = new MainViewModel(liveApi, liveCad);
        liveVm.PromptText = "Create an aluminium mounting plate of length 100 mm, width 60 mm, thickness 5 mm with four 8 mm holes 10 mm from edges.";
        await liveVm.GenerateCadAsync();
        bool liveGenOk = liveVm.CurrentState == SidebarState.CadGeneratedSuccessfully && liveCad.CallCount == 1;
        if (!liveGenOk)
        {
            Console.WriteLine($"  [DIAG] After GenerateCadAsync: state={liveVm.CurrentState} stage={liveVm.WorkflowStage} calls={liveCad.CallCount} msg={liveVm.StatusMessage}");
        }

        liveVm.EditThickness = "8";
        await liveVm.ValidateAndRegenerateAsync();
        bool liveRegenOk = liveGenOk &&
            liveVm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            liveVm.LastSuccessfulSpecification?.Parameters.Thickness == 8 &&
            liveVm.AnalysisNetVolumeDisplay.Contains("46,391.5046") &&
            liveCad.CallCount == 2;
        if (!liveRegenOk)
        {
            Console.WriteLine($"  [DIAG] After ValidateAndRegenerateAsync: state={liveVm.CurrentState} vol={liveVm.AnalysisNetVolumeDisplay} calls={liveCad.CallCount} err={liveVm.DraftValidationError} msg={liveVm.StatusMessage}");
        }
        Assert("Live HTTP MainViewModel: Generate + Validate & Regenerate thickness 5->8 passes end-to-end", liveRegenOk);

        // Live modification via POST /modify & Undo + Report 501 check
        liveVm.ModificationInstructionText = "Increase the thickness to 10 mm.";
        await liveVm.ApplyModificationAsync();
        bool liveModOk = liveVm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            liveVm.LastSuccessfulSpecification?.Parameters.Thickness == 10 &&
            liveVm.RevisionHistory.Count >= 3;
        if (!liveModOk)
        {
            Console.WriteLine($"  [DIAG] After ApplyModificationAsync: state={liveVm.CurrentState} t={liveVm.LastSuccessfulSpecification?.Parameters.Thickness} revCount={liveVm.RevisionHistory.Count} msg={liveVm.StatusMessage}");
        }
        await liveVm.UndoLastModificationAsync();
        await liveVm.LoadBackendHistoryAsync();
        var (liveRepOk, liveRepMsg) = await liveVm.ExportEngineeringReportAsync();
        bool liveSyncOk = liveVm.BackendSyncStatusText.Contains("Synced (SQLite", StringComparison.OrdinalIgnoreCase);
        var matchedDesign = liveVm.BackendHistoryItems.FirstOrDefault(h => h.DesignId.StartsWith("default-doc", StringComparison.OrdinalIgnoreCase));
        bool liveHistOk = matchedDesign is not null;
        bool liveVolPersistedOk = false;
        if (matchedDesign is not null)
        {
            var detailRes = await liveApi.GetDesignAsync(matchedDesign.DesignId);
            liveVolPersistedOk = detailRes.IsSuccess && detailRes.Data?.CurrentRevision?.MeasuredVolumeMm3 is >= 70874.9 and <= 70875.1;
        }
        bool liveUndoRepOk = liveModOk && liveSyncOk && liveHistOk && liveVolPersistedOk && liveVm.LastSuccessfulSpecification?.Parameters.Thickness == 8 && liveRepOk && liveRepMsg.Contains("Received engineering report payload");
        if (!liveUndoRepOk)
        {
            Console.WriteLine($"  [DIAG] After Undo/Report: t={liveVm.LastSuccessfulSpecification?.Parameters.Thickness} sync={liveVm.BackendSyncStatusText} histCount={liveVm.BackendHistoryItems.Count} volOk={liveVolPersistedOk} repOk={liveRepOk} repMsg={liveRepMsg} msg={liveVm.StatusMessage}");
        }
        Assert("Live HTTP MainViewModel: POST /modify, Restore, SQLite /confirm (measured_volume_mm3), GET /history, and /report (HTTP 200) behave cleanly", liveUndoRepOk);
    }

    // 25. WPF Dark Theme, Disabled Button Visual States, Persistence Colors & Responsive Layout Verification (STA)
    var uiApi = new ApiClient("http://127.0.0.1:8000", new StubHttpHandler(req =>
    {
        string path = req.RequestUri!.AbsolutePath;
        if (path == "/health")
            return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI Backend","ai_provider":"ollama","configured_model":"gemma4:latest","provider_available":true,"provider_status":"connected","database_connected":true,"database_status":"connected","database_schema_version":2}""");
        if (path == "/generate/text")
            return JsonResp(HttpStatusCode.Created, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[],"design_id":"des-ui-1","revision_id":"rev-ui-1","current_revision":0,"revision_status":"pending_cad"}""");
        if (path == "/validate")
            return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}}""");
        if (path == "/analyze")
            return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":0,"net_volume_mm3":30000,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":81,"warnings":[],"assumptions":[]}""");
        if (path == "/designs/des-ui-1/revisions/rev-ui-1/confirm")
            return JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"des-ui-1","name":"UI Check","model_type":"rectangular_plate","current_revision_id":"rev-ui-1","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-ui-1","design_id":"des-ui-1","revision_number":1,"revision_status":"committed","source_type":"text"}}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }));
    using var uiVmInit = new MainViewModel(uiApi, new FakeCadService(), new FakeDocumentContextProvider("ui-doc", "UI_Check.dwg"));
    using var uiVmErr = new MainViewModel(new ApiClient("http://127.0.0.1:8000", new StubHttpHandler(req =>
    {
        if (req.RequestUri!.AbsolutePath == "/health")
            return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI Backend","ai_provider":"ollama","configured_model":"gemma4:latest","provider_available":true,"provider_status":"connected","database_connected":true,"database_status":"connected","database_schema_version":2}""");
        if (req.RequestUri!.AbsolutePath == "/generate/text")
            return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"invalid","error_title":"Incorrect Dimensions","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":5,"thickness":null,"hole_diameter":10,"hole_count":1},"material":"unspecified","missing_parameters":["thickness"],"validation_errors":["Thickness is missing.","A 10 mm hole cannot fit in a 5 mm wide plate."],"clarification_questions":["Thickness is missing. A 10 mm hole cannot fit in a 5 mm wide plate."]}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    })), new FakeCadService(), new FakeDocumentContextProvider("ui-err-doc", "Err_Check.dwg"));

    await uiVmInit.CheckBackendHealthAsync();
    uiVmErr.PromptText = "Create a plate 100mm x 5mm with 10mm hole";
    await uiVmErr.GenerateCadAsync();

    bool uiStaPassed = false;
    string uiDiag = string.Empty;
    Exception? uiException = null;
    Func<System.Runtime.Loader.AssemblyLoadContext, System.Reflection.AssemblyName, System.Reflection.Assembly?> acadResolver = (_, name) =>
    {
        string autocadDir = @"C:\Program Files\Autodesk\AutoCAD 2026";
        if (string.IsNullOrWhiteSpace(name.Name) || !Directory.Exists(autocadDir))
        {
            return null;
        }
        string candidate = Path.Combine(autocadDir, name.Name + ".dll");
        return File.Exists(candidate) ? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
    };
    System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += acadResolver;
    var staThread = new Thread(() =>
    {
        try
        {
            var control = new MainPalette(uiVmInit);

            // Force template creation & layout at desktop dockable widths 300..600px
            bool widthsFit = true;
            foreach (double testWidth in new[] { 300.0, 400.0, 500.0, 600.0 })
            {
                control.Width = testWidth;
                control.Measure(new Size(testWidth, 900));
                control.Arrange(new Rect(0, 0, testWidth, 900));
                control.UpdateLayout();
                if (control.DesiredSize.Width > testWidth + 1.5)
                {
                    widthsFit = false;
                    uiDiag = $"Width {testWidth} overflowed DesiredSize.Width={control.DesiredSize.Width:F1}";
                    break;
                }
            }

            // Expand sections cleanly for visual tree chrome inspection
            uiVmInit.IsConnectionSectionExpanded = true;
            uiVmInit.IsSketchSectionExpanded = true;
            uiVmInit.IsOverviewSectionExpanded = true;
            uiVmInit.IsParametersSectionExpanded = true;
            uiVmInit.IsModifySectionExpanded = true;
            uiVmInit.IsValidationSectionExpanded = true;
            uiVmInit.IsEngineeringSectionExpanded = true;
            uiVmInit.IsHistorySectionExpanded = true;
            uiVmInit.IsExportSectionExpanded = true;
            control.UpdateLayout();

            // Verify disabled buttons NEVER render white (#FFFFFF / #FFF4F4F4) outer border background
            var interpretBtn = (Button)control.FindName("InterpretSketchButton")!;
            var exportBtn = (Button)control.FindName("ExportCadButton")!;
            interpretBtn.ApplyTemplate();
            exportBtn.ApplyTemplate();
            var interpretBorder = (Border?)interpretBtn.Template.FindName("OuterBorder", interpretBtn);
            var exportBorder = (Border?)exportBtn.Template.FindName("OuterBorder", exportBtn);
            Color interpretDisabledBg = ((SolidColorBrush)interpretBorder!.Background).Color;
            Color exportDisabledBg = ((SolidColorBrush)exportBorder!.Background).Color;
            Color interpretDisabledFg = ((SolidColorBrush)interpretBtn.Foreground).Color;
            Color expectedDisabledBg = (Color)ColorConverter.ConvertFromString("#273344");
            Color expectedDisabledFg = (Color)ColorConverter.ConvertFromString("#8491A3");
            bool disabledDarkOk = !interpretBtn.IsEnabled && !exportBtn.IsEnabled
                && interpretDisabledBg == expectedDisabledBg
                && exportDisabledBg == expectedDisabledBg
                && interpretDisabledFg == expectedDisabledFg;

            // Verify MaterialComboBox has dark background & light text
            var materialBox = (ComboBox)control.FindName("MaterialComboBox")!;
            Color comboFg = ((SolidColorBrush)materialBox.Foreground).Color;
            Color comboBg = ((SolidColorBrush)materialBox.Background).Color;
            bool comboDarkOk = comboBg == (Color)ColorConverter.ConvertFromString("#111827")
                && comboFg == (Color)ColorConverter.ConvertFromString("#F1F5F9");

            // Verify PersistenceSyncTextBlock is Amber (#F59E0B) when Not synced (never Green!)
            var syncTb = (TextBlock)control.FindName("PersistenceSyncTextBlock")!;
            Color notSyncedFg = ((SolidColorBrush)syncTb.Foreground).Color;
            bool persistenceAmberOk = uiVmInit.PersistenceSyncTone == "NotSynchronized"
                && notSyncedFg == (Color)ColorConverter.ConvertFromString("#F59E0B");

            // Verify error view auto-expands Validation section, exposes CopyErrorDetails, and turns invalid parameter field Red (#EF4444)
            var errControl = new MainPalette(uiVmErr);
            errControl.Width = 380;
            errControl.Measure(new Size(380, 900));
            errControl.Arrange(new Rect(0, 0, 380, 900));
            errControl.UpdateLayout();
            uiVmErr.EditLength = "-5";
            errControl.UpdateLayout();
            var errLenTb = (TextBox)errControl.FindName("EditLengthTextBox")!;
            errLenTb.ApplyTemplate();
            var errBoxBorder = (Border?)errLenTb.Template.FindName("BoxBorder", errLenTb);
            Color errBorderColor = ((SolidColorBrush)errBoxBorder!.BorderBrush).Color;
            bool errStateOk = uiVmErr.IsValidationSectionExpanded
                && uiVmErr.StatusTone == "Error"
                && uiVmErr.HasErrorStatus
                && uiVmErr.CorrectionPanelTitle == "Incorrect Dimensions — Correction Required"
                && errBorderColor == (Color)ColorConverter.ConvertFromString("#EF4444");

            // Verify manual CAD Engine selector was removed from WPF Text Design Generation
            bool engineDropdownRemoved = control.FindName("GenerationModeComboBox") is null;

            bool statusThemeOk = control.Background is SolidColorBrush bg
                && bg.Color == (Color)ColorConverter.ConvertFromString("#0F172A")
                && uiVmInit.IsRevisionHistoryEmpty
                && uiVmInit.AiProviderSummaryText.Contains("ollama")
                && engineDropdownRemoved;

            uiStaPassed = widthsFit && disabledDarkOk && comboDarkOk && persistenceAmberOk && errStateOk && statusThemeOk;
            if (!uiStaPassed)
            {
                uiDiag = $"widths={widthsFit} disabledOk={disabledDarkOk}({interpretDisabledBg}/{interpretDisabledFg}) combo={comboDarkOk}({comboBg}/{comboFg}) syncAmber={persistenceAmberOk}({notSyncedFg}/{uiVmInit.PersistenceSyncTone}) errOk={errStateOk}({uiVmErr.IsValidationSectionExpanded}/{errBorderColor}) statusOk={statusThemeOk}(dropdownRemoved={engineDropdownRemoved}) {uiDiag}";
            }
        }
        catch (Exception ex)
        {
            uiException = ex;
        }
    });
    staThread.SetApartmentState(ApartmentState.STA);
    staThread.Start();
    staThread.Join();
    System.Runtime.Loader.AssemblyLoadContext.Default.Resolving -= acadResolver;
    if (uiException is not null)
    {
        Console.WriteLine($"  [DIAG] UI STA Exception: {uiException}");
    }
    else if (!uiStaPassed)
    {
        Console.WriteLine($"  [DIAG] UI STA Failed: {uiDiag}");
    }
    Assert("WPF MainPalette UI/UX: dark theme ResourceDictionary, non-white disabled button Chrome, dark ComboBox, Amber Not-synced color, and 300-600px responsive widths", uiStaPassed);

    // 26. Day 6 Deployment Configuration Loading & Error Handling (outside repository)
    {
        string tempCfgDir = Path.Combine(Path.GetTempPath(), $"DesignSim_Cfg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCfgDir);
        try
        {
            string missingPath = Path.Combine(tempCfgDir, "missing.config.json");
            var missingCfg = PluginConfiguration.Load(missingPath, tempCfgDir, environmentUrlOverride: "");
            bool missingOk = missingCfg.BackendUrl == PluginConfiguration.DefaultBackendUrl
                && missingCfg.RequestTimeoutSeconds == 60
                && missingCfg.GenerationTimeoutSeconds == 240
                && missingCfg.Warnings.Count == 0;

            string validPath = Path.Combine(tempCfgDir, "valid.config.json");
            File.WriteAllText(validPath, """{"backend_url":"http://127.0.0.1:8055/","request_timeout_seconds":45,"health_check_timeout_seconds":3,"readonly_retry_count":2,"log_level":"Debug"}""");
            var validCfg = PluginConfiguration.Load(validPath, tempCfgDir, environmentUrlOverride: "");
            bool validOk = validCfg.BackendUrl == "http://127.0.0.1:8055"
                && validCfg.RequestTimeoutSeconds == 45
                && validCfg.HealthCheckTimeoutSeconds == 3
                && validCfg.ReadOnlyRetryCount == 2
                && validCfg.LogLevel == PluginLogLevel.Debug;

            string badJsonPath = Path.Combine(tempCfgDir, "bad.config.json");
            File.WriteAllText(badJsonPath, "{ broken json !!!");
            var badJsonCfg = PluginConfiguration.Load(badJsonPath, tempCfgDir, environmentUrlOverride: "");
            bool badJsonOk = badJsonCfg.BackendUrl == PluginConfiguration.DefaultBackendUrl && badJsonCfg.Warnings.Count >= 1;

            string invalidValuesPath = Path.Combine(tempCfgDir, "invalid_vals.config.json");
            File.WriteAllText(invalidValuesPath, """{"backend_url":"ftp://invalid.host","request_timeout_seconds":-10,"health_check_timeout_seconds":99,"readonly_retry_count":9,"log_level":"InvalidLvl"}""");
            var invalidCfg = PluginConfiguration.Load(invalidValuesPath, tempCfgDir, environmentUrlOverride: "");
            bool invalidValsOk = invalidCfg.BackendUrl == PluginConfiguration.DefaultBackendUrl
                && invalidCfg.RequestTimeoutSeconds == 60
                && invalidCfg.HealthCheckTimeoutSeconds == 5
                && invalidCfg.ReadOnlyRetryCount == 1
                && invalidCfg.LogLevel == PluginLogLevel.Info
                && invalidCfg.Warnings.Count >= 5;

            var envOverrideCfg = PluginConfiguration.Load(validPath, tempCfgDir, environmentUrlOverride: "http://127.0.0.1:9001/");
            bool envOk = envOverrideCfg.BackendUrl == "http://127.0.0.1:9001";

            Assert("Day 6 Config: Portable loading, malformed JSON, invalid URL/timeout/level fallbacks, and env override",
                missingOk && validOk && badJsonOk && invalidValsOk && envOk);
        }
        finally
        {
            Directory.Delete(tempCfgDir, recursive: true);
        }
    }

    // 27. Day 6 Bounded Rolling PluginLogger (Correlation, Sanitization, Size Rotation)
    {
        string tempLogDir = Path.Combine(Path.GetTempPath(), $"DesignSim_Log_{Guid.NewGuid():N}");
        try
        {
            PluginLogger.ConfigureForTesting(tempLogDir, PluginLogLevel.Info);
            PluginLogger.Info("Startup", "Plugin initialized cleanly", correlationId: "corr-01", operationId: "op-init");
            string logPath = PluginLogger.CurrentLogFilePath;
            string initialLine = File.Exists(logPath) ? File.ReadAllText(logPath) : string.Empty;
            bool lineOk = initialLine.Contains("[INFO]") && initialLine.Contains("[corr=corr-01]") && initialLine.Contains("[op=op-init]");

            // Force > 1 MB to verify bounded log rotation creates .log.1 and keeps active file bounded
            File.WriteAllText(logPath, new string('x', (int)PluginLogger.MaxLogFileBytes + 128));
            PluginLogger.Warning("Rotation", "Post-rotation telemetry");
            bool rotatedOk = File.Exists(logPath + ".1") && new FileInfo(logPath).Length < 4096;

            Assert("Day 6 Logger: Structured correlation/op logs and bounded 1 MB rotation work safely", lineOk && rotatedOk);
        }
        finally
        {
            PluginLogger.ConfigureForTesting(null, null);
            if (Directory.Exists(tempLogDir))
            {
                Directory.Delete(tempLogDir, recursive: true);
            }
        }
    }

    // 28. Day 6 Bounded Read-Only GET Retry vs Non-Retried POST Mutation + Lost Confirmation Response Recovery
    {
        var retryCfg = PluginConfiguration.Load(environmentUrlOverride: "");
        int getAttempts = 0;
        var getRetryHandler = new StubHttpHandler(req =>
        {
            getAttempts++;
            if (getAttempts == 1)
            {
                return JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"TRANSIENT","message":"Temporary busy"}""");
            }
            return JsonResp(HttpStatusCode.OK, """{"items":[],"total":0,"limit":25,"offset":0}""");
        });
        using var getRetryApi = new ApiClient("http://127.0.0.1:8000", getRetryHandler, configuration: retryCfg);
        var histRes = await getRetryApi.GetHistoryAsync();
        bool getRetryOk = getAttempts == 2 && histRes.IsSuccess;

        int postAttempts = 0;
        var noPostRetryHandler = new StubHttpHandler(_ =>
        {
            postAttempts++;
            return JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"BUSY","message":"Busy"}""");
        });
        using var noPostRetryApi = new ApiClient("http://127.0.0.1:8000", noPostRetryHandler, configuration: retryCfg);
        var postRes = await noPostRetryApi.GenerateFromTextAsync("plate 100x60x5");
        bool postNoRetryOk = postAttempts == 1 && !postRes.IsSuccess;

        // Lost HTTP response after backend committed revision -> RetryBackendSyncAsync recovers with same operation_id & 0 extra CAD calls
        int confirmCalls = 0;
        var lostRespHandler = new StubHttpHandler((req, _) =>
        {
            string p = req.RequestUri!.AbsolutePath;
            if (p == "/health") return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"status":"healthy","ai_provider":"ollama","provider_available":true,"database_connected":true,"database_schema_version":2}"""));
            if (p == "/generate/text")
            {
                var r = JsonResp(HttpStatusCode.Created, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}""");
                r.Headers.TryAddWithoutValidation("X-Design-Id", "des-lost-1");
                r.Headers.TryAddWithoutValidation("X-Revision-Id", "rev-lost-1");
                r.Headers.TryAddWithoutValidation("X-Design-Revision", "0");
                r.Headers.TryAddWithoutValidation("X-Revision-Status", "pending_cad");
                return Task.FromResult(r);
            }
            if (p == "/validate") return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}}"""));
            if (p == "/analyze") return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":0,"net_volume_mm3":30000,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":81,"warnings":[],"assumptions":[]}"""));
            if (p.EndsWith("/confirm"))
            {
                confirmCalls++;
                if (confirmCalls == 1)
                {
                    throw new HttpRequestException("Simulated dropped HTTP response after backend commit.");
                }
                return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"idempotent_replay":true,"design":{"design_id":"des-lost-1","name":"Lost Test","model_type":"rectangular_plate","current_revision_id":"rev-lost-1","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-lost-1","design_id":"des-lost-1","revision_number":1,"revision_status":"committed","source_type":"text"}}"""));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.NotFound, "{}"));
        });
        using var lostApi = new ApiClient("http://127.0.0.1:8000", lostRespHandler);
        var lostCad = new FakeCadService();
        using var lostVm = new MainViewModel(lostApi, lostCad, new FakeDocumentContextProvider("doc-lost", "LostResp.dwg"));
        lostVm.PromptText = "Create an aluminium rectangular plate 100 x 60 x 5 mm";
        await lostVm.GenerateCadAsync();
        bool pendingStateOk = lostCad.CallCount == 1 && lostVm.HasPendingBackendSync && lostVm.PersistenceSyncTone == "Failed";
        var (recoveredOk, _) = await lostVm.RetryBackendSyncAsync();
        bool lostConfirmOk = pendingStateOk && recoveredOk && lostCad.CallCount == 1 && !lostVm.HasPendingBackendSync
            && lostVm.PersistenceSyncTone == "Synchronized" && lostVm.RevisionHistory.Count == 1;
        if (!lostConfirmOk)
        {
            Console.WriteLine($"  [DIAG 28] pending={pendingStateOk} hasSync={lostVm.HasPendingBackendSync} syncTone={lostVm.PersistenceSyncTone} cad={lostCad.CallCount} rec={recoveredOk} rev={lostVm.RevisionHistory.Count} msg={lostVm.StatusMessage}");
        }

        Assert("Day 6 API & Recovery: Read-only GET retry, POST non-retry, and lost confirmation response recovery without CAD regeneration",
            getRetryOk && postNoRetryOk && lostConfirmOk);
    }

    // 29. Day 6 Document Closure Protection with Pending Sync Background Drawing
    {
        var closeApi = new ApiClient("http://127.0.0.1:8000", new StubHttpHandler(req =>
        {
            string p = req.RequestUri!.AbsolutePath;
            if (p == "/health") return JsonResp(HttpStatusCode.OK, """{"status":"healthy","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
            if (p == "/generate/text")
            {
                var r = JsonResp(HttpStatusCode.Created, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}""");
                r.Headers.TryAddWithoutValidation("X-Design-Id", "des-doc-close");
                r.Headers.TryAddWithoutValidation("X-Revision-Id", "rev-dc-1");
                r.Headers.TryAddWithoutValidation("X-Design-Revision", "0");
                r.Headers.TryAddWithoutValidation("X-Revision-Status", "pending_cad");
                return r;
            }
            if (p == "/validate") return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}}""");
            if (p == "/analyze") return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":6000,"area_meaning":"Footprint","gross_volume_mm3":30000,"removed_volume_mm3":0,"net_volume_mm3":30000,"material":"aluminium","material_density_kg_m3":2700,"estimated_mass_grams":81,"warnings":[],"assumptions":[]}""");
            if (p.EndsWith("/confirm")) return JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"DB_LOCK","message":"Lock"}""");
            return JsonResp(HttpStatusCode.NotFound, "{}");
        }));
        var docCtrl = new FakeDocumentContextProvider("doc-close-a", "CloseA.dwg");
        using var closeVm = new MainViewModel(closeApi, new FakeCadService(), docCtrl);
        closeVm.PromptText = "Plate 100x60x5";
        await closeVm.GenerateCadAsync();
        bool aPending = closeVm.HasPendingBackendSync;
        docCtrl.SwitchTo("doc-close-b", "CloseB.dwg");
        docCtrl.Close("doc-close-a");
        bool bIntact = closeVm.ActiveDocumentKey == "doc-close-b" && !closeVm.HasPendingBackendSync && !closeVm.HasDesignParameters;
        Assert("Day 6 Document Closure: Closing background drawing with pending sync never corrupts active drawing B", aPending && bIntact);
    }

    // 30. Day 6 Host-Independent Performance Benchmark (Sampled Real Timings, Hardware Independent)
    {
        static (double MinMs, double MedianMs, double P95Ms, double MaxMs) MeasureMs(int samples, Action body)
        {
            body(); // JIT warmup
            var times = new double[samples];
            var sw = new System.Diagnostics.Stopwatch();
            for (int i = 0; i < samples; i++)
            {
                sw.Restart();
                body();
                sw.Stop();
                times[i] = sw.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            return (
                times[0],
                times[samples / 2],
                times[Math.Min(samples - 1, (int)Math.Ceiling(samples * 0.95) - 1)],
                times[samples - 1]);
        }

        const int n = 200;
        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        string sampleSpecJson = mountingPlateJson;

        var cfgPerf = MeasureMs(n, () => _ = PluginConfiguration.Load(environmentUrlOverride: ""));
        var jsonPerf = MeasureMs(n, () =>
        {
            var parsed = JsonSerializer.Deserialize<DesignSpecification>(sampleSpecJson, jsonOpts);
            _ = JsonSerializer.Serialize(parsed, jsonOpts);
        });

        using var benchVm = new MainViewModel(
            new ApiClient("http://127.0.0.1:8000", new StubHttpHandler(_ => JsonResp(HttpStatusCode.OK, "{}"))),
            new FakeCadService(),
            new FakeDocumentContextProvider("bench-doc", "Bench.dwg"));
        var statePerf = MeasureMs(n, () =>
        {
            _ = CadParameterMapper.TryMap(parsedMp);
            benchVm.EditLength = "120";
            benchVm.EditWidth = "60";
            benchVm.EditThickness = "8";
        });

        var histItems = Enumerable.Range(1, 25).Select(i => new HistoryItemDto
        {
            DesignId = $"des-{i}",
            Name = $"Plate {i}",
            ModelType = "rectangular_plate",
            CurrentRevisionNumber = i,
            RevisionCount = i,
            Status = "committed",
            Material = "aluminium",
            UpdatedAt = "2026-12-09T09:00:00Z"
        }).ToList();
        var histPerf = MeasureMs(100, () =>
        {
            benchVm.BackendHistoryItems.Clear();
            foreach (var it in histItems)
            {
                _ = it.DisplayTitle;
                _ = it.DisplayDetail;
                benchVm.BackendHistoryItems.Add(it);
            }
        });

        Console.WriteLine($"  [BENCH N={n}] ConfigLoad    : min={cfgPerf.MinMs:F3}ms median={cfgPerf.MedianMs:F3}ms p95={cfgPerf.P95Ms:F3}ms max={cfgPerf.MaxMs:F3}ms");
        Console.WriteLine($"  [BENCH N={n}] JsonRoundtrip : min={jsonPerf.MinMs:F3}ms median={jsonPerf.MedianMs:F3}ms p95={jsonPerf.P95Ms:F3}ms max={jsonPerf.MaxMs:F3}ms");
        Console.WriteLine($"  [BENCH N={n}] State+Map     : min={statePerf.MinMs:F3}ms median={statePerf.MedianMs:F3}ms p95={statePerf.P95Ms:F3}ms max={statePerf.MaxMs:F3}ms");
        Console.WriteLine($"  [BENCH N=100] HistoryHydrate: min={histPerf.MinMs:F3}ms median={histPerf.MedianMs:F3}ms p95={histPerf.P95Ms:F3}ms max={histPerf.MaxMs:F3}ms");

        Assert("Day 6 Perf Baselines: JSON P95 <= 50 ms, State P95 <= 50 ms, History (25 rows) P95 <= 100 ms",
            jsonPerf.P95Ms <= 50.0 && statePerf.P95Ms <= 50.0 && histPerf.P95Ms <= 100.0);
    }

    // 31. Optional Package Staging Verification (--verify-package=<dir>)
    string? pkgArg = args.FirstOrDefault(a => a.StartsWith("--verify-package=", StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(pkgArg))
    {
        string pkgDir = pkgArg["--verify-package=".Length..].Trim('"');
        string pluginDir = Path.Combine(pkgDir, "plugin");
        string manifestPath = Path.Combine(pkgDir, "RELEASE_MANIFEST.json");
        string cadManifestPath = Path.Combine(pkgDir, "CAD_ENGINE_MANIFEST.json");
        bool manifestExists = File.Exists(manifestPath) && File.Exists(cadManifestPath);
        bool dllsPresent = File.Exists(Path.Combine(pluginDir, "DesignSim.Plugin.dll"))
            && File.Exists(Path.Combine(pluginDir, "DesignSim.CadEngine.dll"))
            && File.Exists(Path.Combine(pluginDir, "DesignSim.Core.dll"))
            && File.Exists(Path.Combine(pluginDir, "DesignSim.Plugin.config.json"));
        string[] allFiles = Directory.Exists(pkgDir) ? Directory.GetFiles(pkgDir, "*", SearchOption.AllDirectories) : Array.Empty<string>();
        bool noTestBins = !allFiles.Any(f => Path.GetFileName(f).Contains(".Tests", StringComparison.OrdinalIgnoreCase));
        bool noAutocadSdk = !allFiles.Any(f => Path.GetFileName(f) is "AcCoreMgd.dll" or "AcDbMgd.dll" or "AcMgd.dll" or "AdWindows.dll");
        bool noDevPathsInConfig = File.Exists(Path.Combine(pluginDir, "DesignSim.Plugin.config.json"))
            && !File.ReadAllText(Path.Combine(pluginDir, "DesignSim.Plugin.config.json")).Contains("aliba", StringComparison.OrdinalIgnoreCase);

        bool hashesMatch = false;
        if (manifestExists)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (doc.RootElement.TryGetProperty("file_hashes", out JsonElement hashesEl))
            {
                hashesMatch = true;
                foreach (JsonProperty prop in hashesEl.EnumerateObject())
                {
                    string targetFile = Path.Combine(pkgDir, prop.Name.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(targetFile))
                    {
                        hashesMatch = false;
                        break;
                    }
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    string actualHash = Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(targetFile)));
                    if (!string.Equals(actualHash, prop.Value.GetString(), StringComparison.OrdinalIgnoreCase))
                    {
                        hashesMatch = false;
                        break;
                    }
                }
            }
        }

        Assert("Day 6 Package Verification: RELEASE_MANIFEST hashes match, required DLLs/config present, zero test binaries or AutoCAD SDK DLLs",
            manifestExists && dllsPresent && noTestBins && noAutocadSdk && noDevPathsInConfig && hashesMatch);
    }

    // -----------------------------------------------------------------------
    // PHASE 2 FEATURE ENGINE & UI TESTS
    // -----------------------------------------------------------------------
    {
        var featureCad = new FakeCadService();
        var docCtx = new FakeDocumentContextProvider("doc-p2-A", "FeaturePartA.dwg");

        string planHexJson = """
        {
          "representation": "feature_graph",
          "schema_version": "2.0",
          "status": "ready",
          "design_id": "doc-p2-A-hex",
          "revision": 0,
          "revision_id": "rev-p2-1",
          "execution_order": ["hex_profile", "hex_body", "center_bore"],
          "feature_specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "name": "M10 Hex Nut Blank",
            "units": "mm",
            "material": "steel",
            "parameters": { "across_flats": 17.0, "thickness": 8.0, "hole_diameter": 10.0 },
            "features": [
              { "id": "hex_profile", "name": "Hex Profile", "type": "polygon_profile", "parameters": { "sides": 6, "across_flats": 17.0 } },
              { "id": "hex_body", "name": "Hex Body", "type": "extrude", "inputs": { "profile": "hex_profile" }, "parameters": { "distance": 8.0 } },
              { "id": "center_bore", "name": "Core Bore", "type": "hole", "inputs": { "body": "hex_body" }, "parameters": { "center": [0,0,0], "diameter": 10.0, "through_all": true } }
            ],
            "output_bodies": ["center_bore"]
          },
          "clarification_questions": [],
          "warnings": [],
          "errors": []
        }
        """;

        string validateOkJson = """
        {
          "valid": true,
          "errors": [],
          "warnings": [],
          "execution_order": ["hex_profile", "hex_body", "center_bore"],
          "specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "name": "M10 Hex Nut Blank",
            "units": "mm",
            "material": "steel",
            "parameters": { "across_flats": 17.0, "thickness": 10.0, "hole_diameter": 10.0 },
            "features": [
              { "id": "hex_profile", "name": "Hex Profile", "type": "polygon_profile", "parameters": { "sides": 6, "across_flats": 17.0 } },
              { "id": "hex_body", "name": "Hex Body", "type": "extrude", "inputs": { "profile": "hex_profile" }, "parameters": { "distance": 10.0 } },
              { "id": "center_bore", "name": "Core Bore", "type": "hole", "inputs": { "body": "hex_body" }, "parameters": { "center": [0,0,0], "diameter": 10.0, "through_all": true } }
            ],
            "output_bodies": ["center_bore"]
          }
        }
        """;

        string analyzeOkJson = """
        {
          "valid": true,
          "representation": "feature_graph",
          "units": "mm",
          "material": "steel",
          "material_density_kg_m3": 7850.0,
          "net_volume_mm3": 1373.9328,
          "volume_source": "native_cad",
          "volume_cm3": 1.3739,
          "estimated_mass_grams": 10.7854,
          "estimated_mass_kg": 0.01079,
          "feature_count": 3,
          "output_bodies": ["center_bore"],
          "warnings": [],
          "assumptions": []
        }
        """;

        string confirmJson = """
        {
          "idempotent_replay": false,
          "design": { "design_id": "doc-p2-A-hex", "current_revision_number": 1, "status": "cad_confirmed" },
          "revision": { "revision_id": "rev-p2-1", "revision_number": 1, "revision_status": "cad_confirmed" }
        }
        """;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path.EndsWith("/health")) return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI","version":"2.0.0","ai_provider":"ollama","provider_available":true,"database_connected":true,"database_schema_version":2}""");
            if (path.EndsWith("/features/plan")) return JsonResp(HttpStatusCode.OK, planHexJson);
            if (path.EndsWith("/features/validate")) return JsonResp(HttpStatusCode.OK, validateOkJson);
            if (path.EndsWith("/features/analyze")) return JsonResp(HttpStatusCode.OK, analyzeOkJson);
            if (path.Contains("/confirm")) return JsonResp(HttpStatusCode.OK, confirmJson);
            return JsonResp(HttpStatusCode.NotFound, """{"detail":"not found"}""");
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, featureCad, docCtx);
        vm.PromptText = "Create an unthreaded M10 hex nut blank across flats 17 mm, thickness 8 mm, bore 10 mm in steel.";
        await vm.GenerateCadAsync();

        Assert("Phase 2 Auto-Route -> Feature Graph Tree + Native Execution + Provenance Summary",
            vm.HasFeatureGraph &&
            vm.FeatureEditor.FeatureNodes.Count == 3 &&
            featureCad.FeatureCallCount == 1 &&
            vm.DesignRevision == 1 &&
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.FeatureAnalysisSummary.Contains("1373.93 mm^3 (native_cad)") &&
            vm.IsFeatureGraphSectionExpanded);

        // Edit a feature parameter in FeatureEditor, then Discard preserves original value cleanly
        var extrudeNode = vm.FeatureEditor.FeatureNodes[1];
        extrudeNode.Parameters[0].ValueText = "10";
        Assert("Phase 2 FeatureEditor tracks pending edits", vm.FeatureEditor.HasPendingEdits);
        vm.DiscardFeatureEdits();
        Assert("Phase 2 DiscardFeatureEdits restores committed parameter cleanly",
            !vm.FeatureEditor.HasPendingEdits && vm.FeatureEditor.FeatureNodes[1].Parameters[0].ValueText == "8");

        // Switch to Drawing B -> Drawing B starts isolated without A's feature tree; switch back to A -> restores A's feature tree
        docCtx.SwitchTo("doc-p2-B", "FeaturePartB.dwg");
        Assert("Phase 2 Document Switch B isolates empty FeatureEditor", !vm.HasFeatureGraph);
        docCtx.SwitchTo("doc-p2-A", "FeaturePartA.dwg");
        Assert("Phase 2 Document Switch A restores 3-node FeatureEditor",
            vm.HasFeatureGraph && vm.FeatureEditor.FeatureNodes.Count == 3);

        // Native CAD failure triggers rollback preservation & keeps ErrorOccurred cleanly
        vm.FeatureEditor.FeatureNodes[1].Parameters[0].ValueText = "10";
        featureCad.SimulateFeatureFailureNextCall = true;
        await vm.ValidateAndExecuteFeaturesAsync();
        Assert("Phase 2 Native Failure Rollback updates ErrorBanner without advancing Revision",
            vm.CurrentState == SidebarState.ErrorOccurred &&
            vm.DesignRevision == 1 &&
            vm.ErrorBannerTitle.Contains("Rolled Back"));
    }

    // 37. Automatic CAD Routing (Mode="auto" always sent without manual selector) + Coordinated GenerationTimeout (240s vs 60s)
    {
        var docCtx = new FakeDocumentContextProvider("doc-auto-1", "AutoPanel.dwg");
        var cad = new FakeCadService();
        string? capturedPlanMode = null;

        var cfgDir = Path.Combine(Path.GetTempPath(), $"DesignSim_AutoCfg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(cfgDir);
        try
        {
            string cfgPath = Path.Combine(cfgDir, "DesignSim.Plugin.config.json");
            File.WriteAllText(cfgPath, """{"backend_url":"http://127.0.0.1:8000","request_timeout_seconds":60,"generation_timeout_seconds":240,"health_check_timeout_seconds":5}""");
            var cfg = PluginConfiguration.Load(cfgPath, cfgDir, environmentUrlOverride: "");

            var handler = new StubHttpHandler(async (req, ct) =>
            {
                string path = req.RequestUri?.AbsolutePath ?? "";
                if (path.EndsWith("/health"))
                    return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI","version":"2.0.0","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
                if (path.EndsWith("/features/plan"))
                {
                    string body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : "";
                    using var jdoc = System.Text.Json.JsonDocument.Parse(body);
                    capturedPlanMode = jdoc.RootElement.TryGetProperty("mode", out var mp) ? mp.GetString() : null;
                    return JsonResp(HttpStatusCode.OK, """{"representation":"legacy","schema_version":"1.0","design_id":"doc-auto-1","revision":1,"revision_id":"rev-auto-1","legacy_specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","material":"aluminium","parameters":{"length":120,"width":80,"thickness":5},"missing_parameters":[],"clarification_questions":[],"validation_errors":[],"warnings":[]},"execution_order":[],"validation_errors":[],"warnings":[],"metadata":{"response_source":"deterministic"}}""");
                }
                if (path.EndsWith("/validate"))
                    return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"normalized_spec":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","material":"aluminium","parameters":{"length":120,"width":80,"thickness":5},"missing_parameters":[],"clarification_questions":[],"validation_errors":[],"warnings":[]}}""");
                if (path.Contains("/confirm"))
                    return JsonResp(HttpStatusCode.OK, """{"status":"ok","design":{"design_id":"doc-auto-1","current_revision_number":1,"status":"cad_confirmed"},"revision":{"revision_id":"rev-auto-1","revision_number":1,"revision_status":"cad_confirmed"}}""");
                if (path.EndsWith("/analyze"))
                    return JsonResp(HttpStatusCode.OK, """{"valid":true,"analysis":{"volume_mm3":48000,"mass_grams":129.6,"material_density_kg_m3":2700}}""");
                return JsonResp(HttpStatusCode.NotFound, """{}""");
            });

            using var api = new ApiClient("http://127.0.0.1:8000", handler, configuration: cfg);
            using var vm = new MainViewModel(api, cad, docCtx);
            vm.PromptText = "Create an aluminium plate 120 x 80 x 5 mm.";
            await vm.GenerateCadAsync();

            Assert("Automatic Routing sends mode=auto & Coordinated Timeouts (240s gen / 60s req / 5s health)",
                capturedPlanMode == "auto" &&
                api.GenerationTimeout == TimeSpan.FromSeconds(240) &&
                api.RequestTimeout == TimeSpan.FromSeconds(60) &&
                cfg.HealthCheckTimeout == TimeSpan.FromSeconds(5) &&
                vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
                cad.LastSpecification?.ModelType == "rectangular_plate" &&
                typeof(MainViewModel).GetProperty("SelectedGenerationMode") is null);
        }
        finally
        {
            Directory.Delete(cfgDir, recursive: true);
        }
    }

    // 38. Section 15/16: Native Feature Execution Failure Hides Empty Clarification Box & Shows Structured Feature Diagnostics
    {
        var docCtx = new FakeDocumentContextProvider("doc-err-ui", "ErrPanel.dwg");
        var featureCad = new FakeCadService();
        const string planPanelJson = """
        {
          "representation": "feature_graph",
          "schema_version": "2.0",
          "status": "ready",
          "design_id": "doc-err-ui",
          "revision": 1,
          "revision_id": "rev-err-1",
          "execution_order": ["p", "b", "vent_pattern_1"],
          "feature_specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "units": "mm",
            "material": "steel",
            "features": [
              { "id": "p", "type": "rectangle_profile", "parameters": { "origin": [0, 0], "length": 340, "width": 460 } },
              { "id": "b", "type": "extrude", "inputs": { "profile": "p" }, "parameters": { "distance": 4 } },
              { "id": "vent_pattern_1", "type": "linear_pattern", "inputs": { "body": "b" }, "parameters": { "count": 7, "spacing": 15, "direction": [0, 1] } }
            ],
            "output_bodies": ["vent_pattern_1"]
          }
        }
        """;

        var handler = new StubHttpHandler(req =>
        {
            string p = req.RequestUri?.AbsolutePath ?? "";
            if (p.EndsWith("/health")) return JsonResp(HttpStatusCode.OK, """{"status":"ok","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
            if (p.EndsWith("/features/plan")) return JsonResp(HttpStatusCode.OK, planPanelJson);
            if (p.Contains("/confirm")) return JsonResp(HttpStatusCode.OK, """{"status":"ok"}""");
            return JsonResp(HttpStatusCode.NotFound, """{}""");
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, featureCad, docCtx);
        featureCad.SimulateFeatureFailureNextCall = true;
        vm.PromptText = "Create steel panel";
        await vm.GenerateCadAsync();

        bool internalErrStateOk = vm.IsInternalExecutionError &&
            !vm.ShowClarificationInputControls &&
            vm.ShowInternalRetryButton &&
            !vm.CorrectionPanelTitle.Contains("Correction Required", StringComparison.OrdinalIgnoreCase) &&
            vm.FeatureEditor.NativeDiagnosticsSummary.Contains("vent_pattern_1") &&
            !vm.FeatureEditor.NativeDiagnosticsSummary.Contains("'?'");

        // Verify dismissing clears the error banner cleanly without requesting user clarification
        vm.CancelClarification();
        bool dismissOk = !vm.HasValidationErrorBanner && !vm.IsInternalExecutionError;

        Assert("Section 15/16: Internal CAD failure hides clarification input, avoids '?' and shows Retry/Dismiss",
            internalErrStateOk && dismissOk);
    }

    // -------------------------------------------------------------------------
    // Phase 3 WPF Mechanical Parameter Editor, Thread Detail Toggle & Assembly UI
    // -------------------------------------------------------------------------
    {
        var featureCad = new FakeCadService();
        var docCtx = new FakeDocumentContextProvider("doc-p3-ui", "BoltAndAsm.dwg");

        const string boltPlanJson = """
        {
          "representation": "feature_graph",
          "schema_version": "2.0",
          "status": "ready",
          "plan_metadata": { "detail_level": "detailed", "component_type": "hex_bolt" },
          "feature_specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "name": "Threaded Bolt",
            "units": "mm",
            "material": "steel",
            "parameters": { "nominal_diameter": 10, "pitch": 1.5, "threaded_length": 25 },
            "features": [
              { "id": "shaft", "type": "cylinder_solid", "parameters": { "diameter": { "parameter_ref": "nominal_diameter" }, "height": 40 } },
              { "id": "external_thread_1", "name": "External Thread (detailed)", "type": "external_thread", "inputs": { "body": "shaft" }, "parameters": { "nominal_diameter": { "parameter_ref": "nominal_diameter" }, "pitch": 1.5, "threaded_length": { "parameter_ref": "threaded_length" }, "detail_level": "detailed" } }
            ],
            "output_bodies": ["external_thread_1"]
          }
        }
        """;

        const string asmPlanJson = """
        {
          "representation": "feature_graph",
          "schema_version": "2.0",
          "status": "ready",
          "feature_specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "name": "Fastener Assembly",
            "units": "mm",
            "material": "steel",
            "parameters": {},
            "features": [
              { "id": "asm_bolt", "name": "Assembly Bolt", "type": "cylinder_solid", "parameters": { "diameter": 10, "height": 40 } },
              { "id": "asm_nut", "name": "Assembly Nut", "type": "transform", "inputs": { "body": "asm_bolt" }, "parameters": { "translation": [0, 0, 2] } }
            ],
            "output_bodies": ["asm_bolt", "asm_nut"]
          }
        }
        """;

        bool serveAsm = false;
        var handler = new StubHttpHandler(req =>
        {
            string p = req.RequestUri?.AbsolutePath ?? "";
            if (p.EndsWith("/health")) return JsonResp(HttpStatusCode.OK, """{"status":"ok","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
            if (p.EndsWith("/features/plan")) return JsonResp(HttpStatusCode.OK, serveAsm ? asmPlanJson : boltPlanJson);
            if (p.EndsWith("/features/analyze")) return JsonResp(HttpStatusCode.OK, """{"valid":true,"material":"steel","volume_source":"native_cad","net_volume_mm3":4820.0,"estimated_mass_grams":37.8,"feature_count":2}""");
            if (p.Contains("/confirm")) return JsonResp(HttpStatusCode.OK, """{"status":"ok"}""");
            return JsonResp(HttpStatusCode.NotFound, """{}""");
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, featureCad, docCtx);
        vm.PromptText = "Create M10 bolt";
        await vm.GenerateCadAsync();

        var thNode = vm.FeatureEditor.FeatureNodes.First(n => n.FeatureId == "external_thread_1");
        var ndParam = thNode.Parameters.First(p => p.Name == "nominal_diameter");
        bool resolvedParamNoRawJson = ndParam.IsEditable && ndParam.ValueText == "10" && ndParam.DisplayLabel == "Nominal Dia";
        bool threadControlVisible = vm.FeatureEditor.HasThreadedFeatures && vm.FeatureEditor.IsDetailedThreadMode && vm.FeatureEditor.ShowDetailedThreadPerfWarning;

        ndParam.ValueText = "12";
        vm.FeatureEditor.IsSimplifiedThreadMode = true;
        bool buildOk = vm.FeatureEditor.TryBuildEditedSpecification(out var edited, out _);
        bool updatedCleanly = buildOk && edited is not null && Math.Abs(edited.Parameters["nominal_diameter"] - 12.0) < 1e-6 &&
            edited.Features[1].Parameters["detail_level"].GetString() == "simplified";

        // Now test 2-body assembly UI
        serveAsm = true;
        vm.PromptText = "Create fastener assembly";
        await vm.GenerateCadAsync();
        bool asmUiOk = !vm.FeatureEditor.HasThreadedFeatures && vm.FeatureEditor.IsMultiBodyAssembly && vm.FeatureEditor.AssemblyComponents.Count == 2;

        Assert("Phase 3 UI: Named parameter_ref resolution, contextual thread detail toggle & assembly breakdown",
            resolvedParamNoRawJson && threadControlVisible && updatedCleanly && asmUiOk);
    }

    // -----------------------------------------------------------------------
    // FINAL PROTOTYPE: ENCLOSURE UI, MULTI-BODY TRACKING, RESTORE & ROLLBACK
    // -----------------------------------------------------------------------
    {
        var encCad = new FakeCadService();
        var encDoc = new FakeDocumentContextProvider("doc-enc-1", "EnclosureDemo.dwg");

        string MakeEncPlan(double depth, string revId) => $$"""
        {
          "representation": "feature_graph",
          "schema_version": "2.0",
          "status": "ready",
          "design_id": "doc-enc-1-box",
          "revision": 0,
          "revision_id": "{{revId}}",
          "execution_order": ["enclosure_cabinet", "enclosure_door_blank", "enclosure_door", "hinge_1", "hinge_2"],
          "feature_specification": {
            "schema_version": "2.0",
            "representation": "feature_graph",
            "status": "ready",
            "name": "Electrical Enclosure Assembly",
            "units": "mm",
            "material": "steel",
            "parameters": {
              "cabinet_width": 500.0, "cabinet_depth": {{depth}}, "cabinet_height": 600.0, "wall_thickness": 2.0,
              "door_width": 490.0, "door_height": 590.0, "door_thickness": 2.0,
              "hinge_barrel_diameter": 10.0, "hinge_barrel_length": 50.0, "lock_hole_diameter": 22.0
            },
            "features": [
              { "id": "enclosure_cabinet", "name": "Open-Front Cabinet", "type": "hollow_box", "parameters": { "origin": [0,0,0], "length": { "parameter_ref": "cabinet_width" }, "width": { "parameter_ref": "cabinet_depth" }, "height": { "parameter_ref": "cabinet_height" }, "wall_thickness": { "parameter_ref": "wall_thickness" }, "open_face": "front_y", "open_top": false } },
              { "id": "enclosure_door_blank", "name": "Inset Front Door", "type": "box_solid", "parameters": { "origin": [5,0,5], "length": { "parameter_ref": "door_width" }, "width": { "parameter_ref": "door_thickness" }, "height": { "parameter_ref": "door_height" } } },
              { "id": "enclosure_door", "name": "Door Lock Hole", "type": "hole", "inputs": { "body": "enclosure_door_blank" }, "parameters": { "center": [450, 0, 300], "diameter": { "parameter_ref": "lock_hole_diameter" }, "direction": "y", "through_all": true } },
              { "id": "hinge_1", "name": "Simplified Hinge 1", "type": "cylinder_solid", "parameters": { "center": [0, -5, 125], "diameter": { "parameter_ref": "hinge_barrel_diameter" }, "height": { "parameter_ref": "hinge_barrel_length" } } },
              { "id": "hinge_2", "name": "Simplified Hinge 2", "type": "cylinder_solid", "parameters": { "center": [0, -5, 425], "diameter": { "parameter_ref": "hinge_barrel_diameter" }, "height": { "parameter_ref": "hinge_barrel_length" } } }
            ],
            "output_bodies": ["enclosure_cabinet", "enclosure_door", "hinge_1", "hinge_2"]
          },
          "missing_parameters": [],
          "clarification_questions": [],
          "warnings": ["Simplified static hinges: decorative geometry only."],
          "errors": []
        }
        """;

        string encValJson = """
        {
          "valid": true,
          "errors": [],
          "warnings": [],
          "execution_order": ["enclosure_cabinet", "enclosure_door_blank", "enclosure_door", "hinge_1", "hinge_2"],
          "specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "ready", "name": "Electrical Enclosure Assembly",
            "units": "mm", "material": "steel",
            "parameters": { "cabinet_width": 500.0, "cabinet_depth": 250.0, "cabinet_height": 600.0, "wall_thickness": 2.0, "door_width": 490.0, "door_height": 590.0, "door_thickness": 2.0, "hinge_barrel_diameter": 10.0, "hinge_barrel_length": 50.0, "lock_hole_diameter": 22.0 },
            "features": [
              { "id": "enclosure_cabinet", "type": "hollow_box", "parameters": { "origin": [0,0,0], "length": 500, "width": 250, "height": 600, "wall_thickness": 2, "open_face": "front_y" } },
              { "id": "enclosure_door_blank", "type": "box_solid", "parameters": { "origin": [5,0,5], "length": 490, "width": 2, "height": 590 } },
              { "id": "enclosure_door", "type": "hole", "inputs": { "body": "enclosure_door_blank" }, "parameters": { "center": [450,0,300], "diameter": 22, "direction": "y" } },
              { "id": "hinge_1", "type": "cylinder_solid", "parameters": { "center": [0,-5,125], "diameter": 10, "height": 50 } },
              { "id": "hinge_2", "type": "cylinder_solid", "parameters": { "center": [0,-5,425], "diameter": 10, "height": 50 } }
            ],
            "output_bodies": ["enclosure_cabinet", "enclosure_door", "hinge_1", "hinge_2"]
          }
        }
        """;

        string encRestoreRev1Json = $$"""
        {
          "idempotent_replay": false,
          "design": { "design_id": "doc-enc-1-box", "current_revision_number": 2, "status": "validated" },
          "revision": {
            "revision_id": "rev-enc-3",
            "revision_number": 3,
            "revision_status": "validated",
            "specification": {
              "schema_version": "2.0", "representation": "feature_graph", "status": "ready", "name": "Electrical Enclosure Assembly",
              "units": "mm", "material": "steel",
              "parameters": { "cabinet_width": 500.0, "cabinet_depth": 250.0, "cabinet_height": 600.0, "wall_thickness": 2.0, "door_width": 490.0, "door_height": 590.0, "door_thickness": 2.0, "hinge_barrel_diameter": 10.0, "hinge_barrel_length": 50.0, "lock_hole_diameter": 22.0 },
              "features": [
                { "id": "enclosure_cabinet", "type": "hollow_box", "parameters": { "origin": [0,0,0], "length": 500, "width": 250, "height": 600, "wall_thickness": 2, "open_face": "front_y" } },
                { "id": "enclosure_door_blank", "type": "box_solid", "parameters": { "origin": [5,0,5], "length": 490, "width": 2, "height": 590 } },
                { "id": "enclosure_door", "type": "hole", "inputs": { "body": "enclosure_door_blank" }, "parameters": { "center": [450,0,300], "diameter": 22, "direction": "y" } },
                { "id": "hinge_1", "type": "cylinder_solid", "parameters": { "center": [0,-5,125], "diameter": 10, "height": 50 } },
                { "id": "hinge_2", "type": "cylinder_solid", "parameters": { "center": [0,-5,425], "diameter": 10, "height": 50 } }
              ],
              "output_bodies": ["enclosure_cabinet", "enclosure_door", "hinge_1", "hinge_2"]
            }
          }
        }
        """;

        int revSeq = 0;
        var handler = new StubHttpHandler(req =>
        {
            string p = req.RequestUri?.AbsolutePath ?? "";
            if (p.EndsWith("/health")) return JsonResp(HttpStatusCode.OK, """{"status":"ok","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
            if (p.EndsWith("/features/plan")) return JsonResp(HttpStatusCode.OK, MakeEncPlan(250.0, "rev-enc-1"));
            if (p.EndsWith("/features/modify")) return JsonResp(HttpStatusCode.OK, MakeEncPlan(300.0, "rev-enc-2"));
            if (p.EndsWith("/features/validate")) return JsonResp(HttpStatusCode.OK, encValJson);
            if (p.EndsWith("/features/analyze")) return JsonResp(HttpStatusCode.OK, """{"valid":true,"material":"steel","volume_source":"native_cad","net_volume_mm3":2271885.7,"estimated_mass_grams":17834.3,"feature_count":5}""");
            if (p.Contains("/restore")) return JsonResp(HttpStatusCode.OK, encRestoreRev1Json);
            if (p.Contains("/confirm"))
            {
                revSeq++;
                return JsonResp(HttpStatusCode.OK, $$"""{"idempotent_replay":false,"design":{"design_id":"doc-enc-1-box","current_revision_number":{{revSeq}},"status":"cad_confirmed"},"revision":{"revision_id":"rev-enc-{{revSeq}}","revision_number":{{revSeq}},"revision_status":"cad_confirmed"} }""");
            }
            return JsonResp(HttpStatusCode.NotFound, """{}""");
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, encCad, encDoc);
        vm.PromptText = "Create steel electrical enclosure 500x600x250 open front";
        await vm.GenerateCadAsync();

        bool uiDispOk = vm.FeatureEditor.IsEnclosureAssembly &&
            vm.FeatureEditor.IsMultiBodyAssembly &&
            vm.FeatureEditor.AssemblyComponents.Count == 4 &&
            vm.FeatureEditor.AssemblyOverviewSummary.Contains("500") &&
            vm.FeatureEditor.AssemblyOverviewSummary.Contains("Simplified Static Hinges") &&
            vm.TrackedEntityIdDisplay.Contains("+3 more");

        var initialEntityIds = encCad.LastOutputEntityIds.ToList();
        Assert("Final Prototype Enclosure UI: 4 components, simplified hinge disclosure, multi-body tracking",
            uiDispOk && initialEntityIds.Count == 4 && vm.RevisionHistory.Count == 1);

        // Multi-body modification passes ALL 4 previous entity IDs to CAD engine
        vm.ModificationInstructionText = "Change enclosure depth to 300 mm";
        await vm.ApplyModificationAsync();
        bool modMultiOk = vm.DesignRevision == 2 &&
            vm.RevisionHistory.Count == 2 &&
            encCad.LastPreviousEntityIds is not null &&
            encCad.LastPreviousEntityIds.SequenceEqual(initialEntityIds);

        var rev2EntityIds = encCad.LastOutputEntityIds.ToList();

        // Failed multi-body regeneration rolls back cleanly without advancing revision or overwriting rev2 entities
        encCad.SimulateFeatureFailureNextCall = true;
        vm.ModificationInstructionText = "Change enclosure depth to 280 mm";
        await vm.ApplyModificationAsync();
        bool rollbackMultiOk = vm.CurrentState == SidebarState.ErrorOccurred &&
            vm.DesignRevision == 2 &&
            vm.RevisionHistory.Count == 2 &&
            vm.TrackedEntityIdDisplay.Contains(rev2EntityIds[0]);

        // Multi-body revision restore (back to Rev 1) passes ALL 4 current entity IDs and creates Rev 3 cleanly
        vm.SelectedRevisionEntry = vm.RevisionHistory[0];
        await vm.RestoreSelectedRevisionAsync();
        bool restoreMultiOk = vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.DesignRevision == 3 &&
            vm.RevisionHistory.Count == 3 &&
            encCad.LastPreviousEntityIds is not null &&
            encCad.LastPreviousEntityIds.SequenceEqual(rev2EntityIds);

        Assert("Final Prototype Multi-Body Regen, Rollback & Restore prevent orphaned/duplicate solids",
            modMultiOk && rollbackMultiOk && restoreMultiOk);
    }

    // -----------------------------------------------------------------------
    // MULTI-DRAWING CLARIFICATION ISOLATION, ASYNC SAFETY & LIFECYCLE TESTS (T01 - T15)
    // -----------------------------------------------------------------------
    {
        string bearingClarJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "needs_clarification",
          "feature_specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "needs_clarification",
            "name": "Bearing Housing", "units": "mm", "material": "steel",
            "parameters": {}, "features": [], "output_bodies": [],
            "missing_parameters": ["base_length", "bore_diameter"],
            "clarification_questions": ["Please specify base length and bore diameter (mm)."]
          },
          "missing_parameters": ["base_length", "bore_diameter"],
          "clarification_questions": ["Please specify base length and bore diameter (mm)."],
          "warnings": [], "errors": []
        }
        """;

        string bearingReadyJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "design_id": "doc-A-1",
          "revision": 1,
          "revision_id": "rev-bh-1",
          "feature_specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "ready",
            "name": "Bearing Housing", "units": "mm", "material": "steel",
            "parameters": { "base_length": 140, "base_width": 60, "base_thickness": 12, "housing_outer_diameter": 70, "housing_axial_depth": 50, "bore_diameter": 40, "bore_center_height": 42 },
            "features": [
              { "id": "base_plate", "type": "box_solid", "parameters": { "origin": [0,0,0], "length": 140, "width": 60, "height": 12 } }
            ],
            "output_bodies": ["base_plate"]
          },
          "missing_parameters": [], "clarification_questions": [], "warnings": [], "errors": []
        }
        """;

        string rectPlateReadyJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "design_id": "doc-B-1",
          "revision": 1,
          "revision_id": "rev-rect-1",
          "feature_specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "ready",
            "name": "Rectangular Plate", "units": "mm", "material": "steel",
            "parameters": { "length": 100, "width": 50, "thickness": 5 },
            "features": [
              { "id": "plate_1", "type": "box_solid", "parameters": { "origin": [0,0,0], "length": 100, "width": 50, "height": 5 } }
            ],
            "output_bodies": ["plate_1"]
          },
          "missing_parameters": [], "clarification_questions": [], "warnings": [], "errors": []
        }
        """;

        string emptyClarJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "needs_clarification",
          "feature_specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "needs_clarification",
            "name": "Empty Clarification", "units": "mm", "material": "steel",
            "parameters": {}, "features": [], "output_bodies": [],
            "missing_parameters": [], "clarification_questions": []
          },
          "missing_parameters": [], "clarification_questions": [], "warnings": [], "errors": []
        }
        """;

        string invalidPlanJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "invalid",
          "feature_specification": {
            "schema_version": "2.0", "representation": "feature_graph", "status": "invalid",
            "name": "Invalid Housing", "units": "mm", "material": "steel",
            "parameters": {}, "features": [], "output_bodies": [],
            "validation_errors": ["Bore diameter (70 mm) exceeds outer diameter (50 mm)."]
          },
          "missing_parameters": [], "clarification_questions": [], "warnings": [],
          "errors": ["Bore diameter (70 mm) exceeds outer diameter (50 mm)."]
        }
        """;

        TaskCompletionSource<HttpResponseMessage>? delayedTcsA = null;
        string? lastPlanDesignId = null;
        string? lastPlanOpId = null;
        var docProv = new FakeDocumentContextProvider("doc-A", "Bearing_A.dwg");
        var cadIso = new FakeCadService();

        var handlerIso = new StubHttpHandler(async (req, ct) =>
        {
            string p = req.RequestUri?.AbsolutePath ?? "";
            if (p.EndsWith("/health")) return JsonResp(HttpStatusCode.OK, """{"status":"healthy","ai_provider":"ollama","provider_available":true,"database_connected":true}""");
            if (p.EndsWith("/features/analyze")) return JsonResp(HttpStatusCode.OK, """{"valid":true,"material":"steel","volume_source":"native_cad","net_volume_mm3":25000,"estimated_mass_grams":196.25,"feature_count":1}""");
            if (p.Contains("/confirm")) return JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"doc-x","current_revision_number":1,"status":"cad_confirmed"},"revision":{"revision_id":"rev-x","revision_number":1,"revision_status":"cad_confirmed"}}""");
            if (p.EndsWith("/features/plan"))
            {
                string body = await req.Content!.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                string promptStr = doc.RootElement.TryGetProperty("prompt", out var prEl) ? prEl.GetString() ?? "" : "";
                lastPlanDesignId = doc.RootElement.TryGetProperty("design_id", out var dEl) ? dEl.GetString() : null;
                lastPlanOpId = doc.RootElement.TryGetProperty("operation_id", out var oEl) ? oEl.GetString() : null;
                if (promptStr.Contains("DELAY_A", StringComparison.Ordinal))
                {
                    delayedTcsA = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                    return await delayedTcsA.Task.WaitAsync(ct);
                }
                if (promptStr.Contains("EMPTY_CLAR", StringComparison.Ordinal)) return JsonResp(HttpStatusCode.OK, emptyClarJson);
                if (promptStr.Contains("INVALID_HOUSING", StringComparison.Ordinal)) return JsonResp(HttpStatusCode.OK, invalidPlanJson);
                if (promptStr.Contains("RECT_PLATE", StringComparison.Ordinal)) return JsonResp(HttpStatusCode.OK, rectPlateReadyJson);
                if (promptStr.Contains("Clarification provided", StringComparison.Ordinal) || promptStr.Contains("READY_A", StringComparison.Ordinal))
                    return JsonResp(HttpStatusCode.OK, bearingReadyJson);
                return JsonResp(HttpStatusCode.OK, bearingClarJson);
            }
            return JsonResp(HttpStatusCode.NotFound, """{}""");
        });

        using var apiIso = new ApiClient("http://127.0.0.1:8000", handlerIso);
        using var vm = new MainViewModel(apiIso, cadIso, docProv);

        // T01: Drawing A enters clarification; Drawing B stays completely clean (zero leaked banners)
        vm.PromptText = "Create a bearing housing.";
        await vm.GenerateCadAsync();
        bool aInClar = vm.IsClarificationRequired && vm.ShowClarificationOrCorrectionPanel && vm.MissingParametersText.Contains("base_length");

        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        bool t01CleanB = !vm.IsClarificationRequired && !vm.ShowClarificationOrCorrectionPanel && !vm.HasValidationErrorBanner && !vm.HasMissingParametersText;
        Assert("T01: Drawing A clarification never leaks into Drawing B", aInClar && t01CleanB);

        // T02: Newly created Drawing C also starts completely clean
        docProv.SwitchTo("doc-C", "Drawing3.dwg");
        bool t02CleanC = !vm.IsClarificationRequired && !vm.ShowClarificationOrCorrectionPanel && !vm.HasFeatureGraph && vm.RevisionHistory.Count == 0 && vm.CurrentState == SidebarState.Ready;
        Assert("T02: Newly created Drawing C initializes with clean empty state", t02CleanC);

        // T03: Returning to Drawing A restores its clarification accurately
        docProv.SwitchTo("doc-A", "Bearing_A.dwg");
        bool t03RestoredA = vm.IsClarificationRequired && vm.ShowClarificationOrCorrectionPanel && vm.MissingParametersText.Contains("bore_diameter") && vm.ClarificationQuestionsText.Contains("base length");
        Assert("T03: Returning to Drawing A restores its pending clarification", t03RestoredA);

        // T04: Drawing B generates a rectangular plate while Drawing A retains pending clarification
        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        vm.PromptText = "RECT_PLATE 100x50x5";
        await vm.GenerateCadAsync();
        bool bHasPlate = vm.CurrentState == SidebarState.CadGeneratedSuccessfully && vm.HasFeatureGraph && vm.FeatureEditor.FeatureNodes.Any(n => n.FeatureId == "plate_1") && !vm.IsClarificationRequired;
        docProv.SwitchTo("doc-A", "Bearing_A.dwg");
        bool t04IsolOk = bHasPlate && vm.IsClarificationRequired && !vm.HasFeatureGraph;
        Assert("T04: Drawing B generates plate cleanly while Drawing A keeps clarification", t04IsolOk);

        // T05: Dismissing Drawing A clarification leaves Drawing B completely unaffected
        vm.CancelClarification();
        bool aDismissed = !vm.IsClarificationRequired && !vm.ShowClarificationOrCorrectionPanel;
        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        bool t05BUnchanged = vm.CurrentState == SidebarState.CadGeneratedSuccessfully && vm.FeatureEditor.FeatureNodes.Any(n => n.FeatureId == "plate_1") && vm.DesignRevision == 1;
        Assert("T05: Dismissing Drawing A clarification does not affect Drawing B", aDismissed && t05BUnchanged);

        // T06 & T15: Re-trigger clarification on A, switch B and back to A, submit once (verify rapid double submit/context)
        docProv.SwitchTo("doc-A", "Bearing_A.dwg");
        vm.PromptText = "Create a bearing housing.";
        await vm.GenerateCadAsync();
        string? designIdInA = lastPlanDesignId;
        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        docProv.SwitchTo("doc-A", "Bearing_A.dwg");
        vm.ClarificationAnswerText = "base 140x60x12, outer 70, bore 40, depth 50, height 42";
        int callsBeforeSubmit = cadIso.FeatureCallCount;
        var s1 = vm.SubmitClarificationAsync();
        var s2 = vm.SubmitClarificationAsync(); // Concurrent double submission guard (T15)
        await Task.WhenAll(s1, s2);
        bool t06AndT15Ok = !vm.IsClarificationRequired &&
            !vm.ShowClarificationOrCorrectionPanel &&
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            cadIso.FeatureCallCount == callsBeforeSubmit + 1 &&
            vm.RevisionHistory.Count == 1 &&
            !string.IsNullOrWhiteSpace(lastPlanOpId) &&
            lastPlanOpId!.StartsWith("fclar-");
        Assert("T06 & T15: Feature clarification submits once in originating Drawing A context without duplicate solids", t06AndT15Ok);

        // T07: Delayed async response from Drawing A never overwrites Drawing B or invokes CAD on B
        vm.PromptText = "DELAY_A complex bearing housing";
        Task pendingA = vm.GenerateCadAsync();
        await Task.Delay(30);
        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        int cadCallsBeforeDelayedA = cadIso.FeatureCallCount;
        delayedTcsA!.SetResult(JsonResp(HttpStatusCode.OK, bearingClarJson));
        await pendingA;
        bool t07BProtected = !vm.IsClarificationRequired &&
            !vm.ShowClarificationOrCorrectionPanel &&
            vm.FeatureEditor.FeatureNodes.Any(n => n.FeatureId == "plate_1") &&
            cadIso.FeatureCallCount == cadCallsBeforeDelayedA;
        docProv.SwitchTo("doc-A", "Bearing_A.dwg");
        bool t07AUpdated = vm.IsClarificationRequired && vm.MissingParametersText.Contains("bore_diameter");
        Assert("T07: Delayed AI response updates only Drawing A and never overwrites Drawing B", t07BProtected && t07AUpdated);

        // T08: Closing Drawing A while AI request is pending cancels cleanly and does not corrupt Drawing B
        vm.PromptText = "DELAY_A pending close test";
        Task pendingCloseA = vm.GenerateCadAsync();
        await Task.Delay(30);
        docProv.SwitchTo("doc-B", "Plate_B.dwg");
        docProv.Close("doc-A");
        delayedTcsA!.TrySetResult(JsonResp(HttpStatusCode.OK, bearingClarJson));
        await pendingCloseA;
        bool t08CloseOk = !vm.IsClarificationRequired &&
            !vm.ShowClarificationOrCorrectionPanel &&
            vm.FeatureEditor.FeatureNodes.Any(n => n.FeatureId == "plate_1") &&
            vm.DesignRevision == 1;
        Assert("T08: Closing Drawing A during pending AI request cancels cleanly without affecting Drawing B", t08CloseOk);

        // Re-open fresh doc-A2 (simulating AutoCAD creating a new drawing right after close -> must be clean!)
        docProv.SwitchTo("doc-A", "NewDrawingAfterClose.dwg");
        bool t08ReopenClean = !vm.IsClarificationRequired && !vm.HasFeatureGraph && vm.RevisionHistory.Count == 0;
        Assert("T08b: Fresh drawing created after previous close never inherits disposed clarification state", t08ReopenClean);

        // T09: Valid new prompt clears obsolete clarification in same drawing
        vm.PromptText = "Create a bearing housing.";
        await vm.GenerateCadAsync();
        bool wasClar = vm.IsClarificationRequired;
        vm.PromptText = "READY_A complete housing";
        await vm.GenerateCadAsync();
        bool t09Cleared = wasClar && !vm.IsClarificationRequired && !vm.ShowClarificationOrCorrectionPanel && vm.CurrentState == SidebarState.CadGeneratedSuccessfully;
        Assert("T09: Valid new prompt clears obsolete clarification in same drawing", t09Cleared);

        // T10: Incomplete backend clarification response (empty missing & empty questions) never opens empty clarification form
        vm.PromptText = "EMPTY_CLAR";
        await vm.GenerateCadAsync();
        bool t10Ok = !vm.IsClarificationRequired &&
            !vm.ShowClarificationInputControls &&
            !vm.HasMissingParametersText &&
            vm.HasValidationErrorBanner &&
            vm.ErrorBannerTitle == "Incomplete Clarification Response";
        Assert("T10: Incomplete backend clarification response avoids empty form and Missing parameters label", t10Ok);

        // T11: Invalid geometry preserves previously committed native model cleanly
        vm.PromptText = "READY_A complete housing";
        await vm.GenerateCadAsync();
        int cadCallsBeforeInvalid = cadIso.FeatureCallCount;
        vm.PromptText = "INVALID_HOUSING";
        await vm.GenerateCadAsync();
        bool t11Preserved = !vm.IsClarificationRequired &&
            vm.CurrentState == SidebarState.ValidationFailed &&
            vm.ValidationErrorsText.Contains("Bore diameter") &&
            vm.FeatureEditor.FeatureNodes.Any(n => n.FeatureId == "base_plate") &&
            cadIso.FeatureCallCount == cadCallsBeforeInvalid;
        Assert("T11: Invalid geometry clears stale clarification, shows error banner, and preserves committed model", t11Preserved);

        // T12: Repeated switching across 5 drawings preserves completely independent session states
        for (int idx = 1; idx <= 5; idx++)
        {
            docProv.SwitchTo($"doc-loop-{idx}", $"Loop_{idx}.dwg");
            vm.PromptText = $"Prompt_{idx}";
        }
        docProv.SwitchTo("doc-loop-2", "Loop_2.dwg");
        vm.PromptText = "Create a bearing housing.";
        await vm.GenerateCadAsync();
        bool loopIsolationOk = true;
        for (int idx = 1; idx <= 5; idx++)
        {
            docProv.SwitchTo($"doc-loop-{idx}", $"Loop_{idx}.dwg");
            if (idx == 2)
                loopIsolationOk &= vm.IsClarificationRequired;
            else
                loopIsolationOk &= !vm.IsClarificationRequired && !vm.ShowClarificationOrCorrectionPanel && vm.PromptText == $"Prompt_{idx}";
        }
        Assert("T12: Repeated switching across 5 drawings preserves independent state without leakage", loopIsolationOk);

        // T13: Save / Rename / Save As preserves exact same drawing key and session state without collision
        docProv.SwitchTo("doc-loop-2", "Loop_2_SavedAs.dwg");
        bool t13SameKey = vm.IsClarificationRequired && vm.ActiveDocumentName == "Loop_2_SavedAs.dwg" && vm.ActiveDocumentKey == "doc-loop-2";
        Assert("T13: Save As / Rename preserves drawing session and clarification state without collision", t13SameKey);
    }

    // -------------------------------------------------------------------------
    // Multi-Drawing Regression Verification (Errors A-F, MD01-MD30 WPF Session Checks)
    // -------------------------------------------------------------------------
    {
        var docProvMd = new FakeDocumentContextProvider("doc-md-1", "Drawing1.dwg");
        var cadMd = new FakeCadService();
        int mdCallIndex = 0;
        var seenDesignIds = new HashSet<string>(StringComparer.Ordinal);
        var seenOpIds = new HashSet<string>(StringComparer.Ordinal);

        var mdHandler = new StubHttpHandler((req, _) =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            string body = req.Content is null ? "" : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (path == "/health")
            {
                return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"status":"ok","ai_provider":"ollama","provider_available":true,"database_connected":true}"""));
            }
            if (path == "/features/plan")
            {
                using var jdoc = JsonDocument.Parse(body);
                if (jdoc.RootElement.TryGetProperty("design_id", out var dEl) && dEl.GetString() is string did) seenDesignIds.Add(did);
                if (jdoc.RootElement.TryGetProperty("operation_id", out var oEl) && oEl.GetString() is string oid) seenOpIds.Add(oid);
                mdCallIndex++;
                string promptLower = jdoc.RootElement.GetProperty("prompt").GetString()?.ToLowerInvariant() ?? "";

                if (promptLower.Contains("bad_dim_err"))
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, """
                    {
                      "representation": "feature_graph",
                      "schema_version": "2.0",
                      "status": "invalid",
                      "design_id": "md-err",
                      "revision": 0,
                      "errors": ["Plate hole diameter (120 mm) exceeds outer diameter (100 mm)."],
                      "feature_specification": {
                        "schema_version": "2.0",
                        "representation": "feature_graph",
                        "status": "invalid",
                        "name": "Invalid Annular Plate",
                        "units": "mm",
                        "material": "steel",
                        "validation_errors": ["Plate hole diameter (120 mm) exceeds outer diameter (100 mm)."],
                        "features": [],
                        "output_bodies": []
                      }
                    }
                    """));
                }
                if (promptLower.Contains("internal_graph_err"))
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, """
                    {
                      "representation": "feature_graph",
                      "schema_version": "2.0",
                      "status": "invalid",
                      "design_id": "md-int",
                      "revision": 0,
                      "errors": ["Feature 'hole_pattern_001' (hole_pattern) requires valid 'body' reference."],
                      "feature_specification": {
                        "schema_version": "2.0",
                        "representation": "feature_graph",
                        "status": "invalid",
                        "name": "Broken Pattern",
                        "units": "mm",
                        "material": "steel",
                        "validation_errors": ["Feature 'hole_pattern_001' (hole_pattern) requires valid 'body' reference."],
                        "features": [],
                        "output_bodies": []
                      }
                    }
                    """));
                }
                if (promptLower.Contains("provider_down"))
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.ServiceUnavailable, """{"error_code":"AI_PROVIDER_UNAVAILABLE","message":"Ollama service unreachable"}"""));
                }

                // Dynamic parametric ready response keyed off drawing prompt
                return Task.FromResult(JsonResp(HttpStatusCode.OK, $$"""
                {
                  "representation": "feature_graph",
                  "schema_version": "2.0",
                  "status": "ready",
                  "design_id": "md-design-{{mdCallIndex}}",
                  "revision": 1,
                  "revision_id": "rev-md-{{mdCallIndex}}",
                  "execution_order": ["enclosure_001"],
                  "feature_specification": {
                    "schema_version": "2.0",
                    "representation": "feature_graph",
                    "status": "ready",
                    "name": "Hollow Enclosure {{mdCallIndex}}",
                    "units": "mm",
                    "material": "steel",
                    "parameters": { "length": 100, "width": 80, "height": 60, "wall_thickness": 3 },
                    "features": [
                      { "id": "enclosure_001", "type": "hollow_box", "parameters": { "origin": [0,0,0], "length": 100, "width": 80, "height": 60, "wall_thickness": 3, "open_top": true } }
                    ],
                    "output_bodies": ["enclosure_001"]
                  }
                }
                """));
            }
            if (path == "/features/analyze")
            {
                return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"valid":true,"feature_count":1,"material":"steel","volume_mm3":83508.0,"net_volume_mm3":83508.0,"volume_source":"analytical_feature_graph","density_kg_m3":7850.0,"estimated_mass_grams":655.5378,"errors":[],"warnings":[]}"""));
            }
            if (path.EndsWith("/confirm"))
            {
                return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"md-design","current_revision_number":1,"current_revision_id":"rev-1"},"revision":{"revision_id":"rev-1","revision_number":1,"revision_status":"confirmed"}}"""));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.NotFound, "{}"));
        });

        using var apiMd = new ApiClient("http://127.0.0.1:8000", mdHandler);
        using var vmMd = new MainViewModel(apiMd, cadMd, docProvMd);

        // Error E check: Invalid dimension error MUST show ValidationErrorsText (never blank banner!)
        vmMd.PromptText = "bad_dim_err";
        await vmMd.GenerateCadAsync();
        bool errorEUserDimVisible = vmMd.CurrentState == SidebarState.ValidationFailed &&
            vmMd.ShowClarificationOrCorrectionPanel &&
            vmMd.HasValidationErrorBanner &&
            vmMd.HasValidationErrorsText &&
            !vmMd.HasClarificationQuestionsText &&
            !vmMd.IsInternalExecutionError &&
            vmMd.ValidationErrorsText.Contains("exceeds outer diameter");
        Assert("Error E: Incorrect Dimensions panel displays non-empty ValidationErrorsText on ValidationFailed", errorEUserDimVisible);

        // Verify WPF XAML visibility converter binds HasValidationErrorsText -> Visible on ValidationFailed (STA isolated VM)
        using var apiMdSta = new ApiClient("http://127.0.0.1:8000", mdHandler);
        using var vmMdSta = new MainViewModel(apiMdSta, new FakeCadService(), new FakeDocumentContextProvider("doc-md-sta", "DrawingSta.dwg"));
        vmMdSta.PromptText = "bad_dim_err";
        await vmMdSta.GenerateCadAsync();

        Func<System.Runtime.Loader.AssemblyLoadContext, System.Reflection.AssemblyName, System.Reflection.Assembly?> mdAcadResolver = (_, name) =>
        {
            string autocadDir = @"C:\Program Files\Autodesk\AutoCAD 2026";
            if (string.IsNullOrWhiteSpace(name.Name) || !Directory.Exists(autocadDir)) return null;
            string candidate = Path.Combine(autocadDir, name.Name + ".dll");
            return File.Exists(candidate) ? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
        };
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += mdAcadResolver;
        bool wpfErrorETextVisible = false;
        Exception? wpfEx = null;
        var errSta = new Thread(() =>
        {
            try
            {
                static TextBlock? FindTb(DependencyObject obj, string match)
                {
                    if (obj is TextBlock tb && tb.Text.Contains(match, StringComparison.Ordinal)) return tb;
                    int count = VisualTreeHelper.GetChildrenCount(obj);
                    for (int i = 0; i < count; i++)
                    {
                        TextBlock? child = FindTb(VisualTreeHelper.GetChild(obj, i), match);
                        if (child is not null) return child;
                    }
                    return null;
                }
                var panel = new MainPalette(vmMdSta);
                panel.Width = 400;
                panel.Measure(new Size(400, 900));
                panel.Arrange(new Rect(0, 0, 400, 900));
                panel.UpdateLayout();
                TextBlock? errTb = FindTb(panel, "exceeds outer diameter");
                wpfErrorETextVisible = vmMdSta.IsValidationSectionExpanded && errTb is not null && errTb.Visibility == Visibility.Visible && errTb.DesiredSize.Height > 0;
            }
            catch (Exception ex) { wpfEx = ex; }
        });
        errSta.SetApartmentState(ApartmentState.STA);
        errSta.Start();
        errSta.Join();
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving -= mdAcadResolver;
        Assert("Error E (WPF UI): ValidationErrorsText TextBlock is Visible inside MainPalette when ValidationFailed", wpfEx is null && wpfErrorETextVisible);

        // Section 18 Classification: Internal Feature Graph Error sets SidebarState.ErrorOccurred & Internal title
        docProvMd.SwitchTo("doc-md-2", "Drawing2.dwg");
        vmMd.PromptText = "internal_graph_err";
        await vmMd.GenerateCadAsync();
        bool internalClassOk = vmMd.CurrentState == SidebarState.ErrorOccurred &&
            vmMd.IsInternalExecutionError &&
            vmMd.ErrorBannerTitle == "Internal Feature Graph Error" &&
            vmMd.HasValidationErrorsText &&
            !vmMd.ShowClarificationInputControls;
        Assert("Section 18: Internal Feature Graph Error classifies distinctly from Incorrect Dimensions without hiding error text", internalClassOk);

        // Multi-drawing sequence across Drawings 3..6 with unique design IDs & operation IDs
        for (int i = 3; i <= 6; i++)
        {
            docProvMd.SwitchTo($"doc-md-{i}", $"Drawing{i}.dwg");
            vmMd.PromptText = $"Generate hollow box drawing {i}";
            await vmMd.GenerateCadAsync();
        }
        bool sixDrawingsDistinct = seenDesignIds.Count >= 5 && seenOpIds.Count >= 6 &&
            vmMd.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vmMd.FeatureAnalysisSummary.Contains("83508.00 mm^3");
        Assert("MD01-MD06: 6 independent drawings retain distinct design_id/operation_id and generate cleanly", sixDrawingsDistinct);

        // MD22: Backend AI provider failure surfaces explicit HTTP 503 error without mock fallback
        docProvMd.SwitchTo("doc-md-7", "Drawing7.dwg");
        vmMd.PromptText = "provider_down";
        await vmMd.GenerateCadAsync();
        Assert("MD22: AI provider 503 surfaces explicit error banner with zero silent mock fallback",
            vmMd.CurrentState == SidebarState.ErrorOccurred && vmMd.HasValidationErrorsText);

        // =========================================================================
        // Pre-Venue BUG-06 / BUG-08 / BUG-10 UI & Export Integration Checks
        // =========================================================================
        string? capturedImagePrompt = null;
        string? capturedReportBody = null;
        int imageCallCount = 0;
        int featHistoryPersistCount = 0;
        var pvHandler = new StubHttpHandler(async (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return JsonResp(HttpStatusCode.OK, """{"status":"ok","service":"DesignSim AI","version":"2.0.0","ai_provider":"ollama","ai_model":"gemma4:latest","ai_available":true,"database_available":true,"sqlite_ok":true,"status_detail":"Ready"}""");
            }
            if (path == "/generate/image")
            {
                imageCallCount++;
                capturedImagePrompt = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","parameters":{"length":120,"width":80,"thickness":6,"hole_count":4,"hole_diameter":10,"edge_offset":15},"material":"steel","missing_parameters":[],"validation_errors":[],"clarification_questions":[]}""");
            }
            if (path == "/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"specification\":{body}}}");
            }
            if (path == "/analyze")
            {
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"mounting_plate","units":"mm","area_mm2":9600,"area_meaning":"Footprint","gross_volume_mm3":57600,"removed_volume_mm3":1884.9556,"net_volume_mm3":55715.0444,"material":"steel","material_density_kg_m3":7850,"estimated_mass_grams":437.3631,"warnings":[],"assumptions":[]}""");
            }
            if (path == "/features/plan")
            {
                return JsonResp(HttpStatusCode.OK, """
                {
                  "status":"ready","representation":"feature_graph","selected_mode":"feature_graph",
                  "design_id":"doc-pv-1","revision_id":"rev-pv-1","revision_number":1,
                  "execution_order":["flange_base"],
                  "feature_specification":{
                    "schema_version":"2.0","representation":"feature_graph","status":"ready","units":"mm","material":"steel","name":"Steel Flange",
                    "named_parameters":[{"name":"outer_diameter","value":120,"unit":"mm"}],
                    "features":[{"id":"flange_base","type":"box_solid","parameters":{"length":120,"width":120,"height":10}}],
                    "output_bodies":["flange_base"]
                  }
                }
                """);
            }
            if (path == "/features/validate")
            {
                string body = await req.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                return JsonResp(HttpStatusCode.OK, $"{{\"valid\":true,\"errors\":[],\"warnings\":[],\"execution_order\":[\"flange_base\"],\"specification\":{doc.RootElement.GetProperty("specification").GetRawText()}}}");
            }
            if (path == "/features/analyze")
            {
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"representation":"feature_graph","units":"mm","material":"steel","material_density_kg_m3":7850,"net_volume_mm3":144000,"volume_source":"native_cad","volume_cm3":144.0,"estimated_mass_grams":1130.4,"estimated_mass_kg":1.1304,"feature_count":1,"output_bodies":["flange_base"],"warnings":[],"assumptions":[]}""");
            }
            if (path.EndsWith("/confirm", StringComparison.Ordinal))
            {
                return JsonResp(HttpStatusCode.OK, """{"idempotent_replay":false,"design":{"design_id":"doc-pv-1","name":"DrawingA.dwg","model_type":"feature_graph","current_revision_id":"rev-pv-1","current_revision_number":1,"status":"committed"},"revision":{"revision_id":"rev-pv-1","design_id":"doc-pv-1","revision_number":1,"source_type":"feature_text","revision_status":"committed"}}""");
            }
            if (path == "/history")
            {
                featHistoryPersistCount++;
                return JsonResp(HttpStatusCode.Created, """{"idempotent_replay":false,"design":{"design_id":"doc-pv-1","name":"Steel Flange","model_type":"feature_graph","current_revision_id":"rev-pv-2","current_revision_number":2,"status":"committed"},"revision":{"revision_id":"rev-pv-2","design_id":"doc-pv-1","revision_number":2,"source_type":"feature_edit","revision_status":"committed","representation":"feature_graph"}}""");
            }
            if (path == "/report")
            {
                capturedReportBody = await req.Content!.ReadAsStringAsync();
                return JsonResp(HttpStatusCode.OK, """{"design_id":"doc-pv-1","representation":"feature_graph","engineering_analysis":{"valid":true}}""");
            }
            if (path == "/designs/doc-pv-feature-saved")
            {
                return JsonResp(HttpStatusCode.OK, """
                {
                  "design":{"design_id":"doc-pv-feature-saved","name":"Saved Flange","model_type":"feature_graph","source_type":"feature_text","original_prompt":"flange","current_revision_id":"rev-sf-1","current_revision_number":1,"revision_count":1,"status":"committed","material":"steel","updated_at":"2026-12-19","created_at":"2026-12-19"},
                  "current_revision":{"revision_id":"rev-sf-1","design_id":"doc-pv-feature-saved","revision_number":1,"representation":"feature_graph","source_type":"feature_text","revision_status":"committed"},
                  "current_specification":{"schema_version":"2.0","representation":"feature_graph","status":"ready","units":"mm","material":"steel","name":"Saved Flange","named_parameters":[{"name":"outer_diameter","value":120,"unit":"mm"}],"features":[{"id":"flange_base","type":"box_solid","parameters":{"length":120,"width":120,"height":10}}],"output_bodies":["flange_base"]},
                  "revisions":[{"revision_id":"rev-sf-1","design_id":"doc-pv-feature-saved","revision_number":1,"representation":"feature_graph","source_type":"feature_text","revision_status":"committed","specification":{"schema_version":"2.0","representation":"feature_graph","status":"ready","units":"mm","material":"steel","name":"Saved Flange","named_parameters":[{"name":"outer_diameter","value":120,"unit":"mm"}],"features":[{"id":"flange_base","type":"box_solid","parameters":{"length":120,"width":120,"height":10}}],"output_bodies":["flange_base"]}}]
                }
                """);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var pvApi = new ApiClient("http://127.0.0.1:8000", pvHandler);
        var pvCad = new FakeCadService();
        var pvDocs = new FakeDocumentContextProvider("doc-pv-1", "DrawingPV1.dwg");
        using var pvVm = new MainViewModel(pvApi, pvCad, pvDocs);

        // BUG-06 + BUG-08: Sketch + non-empty text prompt must call /generate/image (not /features/plan),
        // and ReviewSketchBeforeGenerate=true pauses cleanly before CAD generation.
        string tmpSketchPath = Path.Combine(Path.GetTempPath(), $"pv_sketch_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tmpSketchPath, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        try
        {
            pvVm.SelectSketch(tmpSketchPath);
            pvVm.PromptText = "Generate a 3D CAD model from the uploaded sketch.";
            pvVm.ReviewSketchBeforeGenerate = true;
            await pvVm.GenerateCadAsync();
            bool bug06And08ReviewOk = imageCallCount == 1 &&
                capturedImagePrompt is not null &&
                capturedImagePrompt.Contains("uploaded sketch", StringComparison.Ordinal) &&
                pvVm.CurrentState == SidebarState.ParametersExtracted &&
                pvVm.WorkflowStage == DesignWorkflowStage.ParametersExtractedReview &&
                pvCad.CallCount == 0 &&
                !pvVm.CanExportSpecification;

            // Unchecking ReviewSketchBeforeGenerate allows immediate Generate CAD -> /generate/image -> Native CAD
            pvVm.ReviewSketchBeforeGenerate = false;
            await pvVm.GenerateCadAsync();
            bool bug08AutoGenOk = imageCallCount == 2 &&
                pvVm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
                pvVm.WorkflowStage == DesignWorkflowStage.Generated &&
                pvCad.CallCount == 1;
            Assert("BUG-06 & BUG-08: Sketch+Prompt routes to /generate/image and honors ReviewSketchBeforeGenerate",
                bug06And08ReviewOk && bug08AutoGenOk);
        }
        finally
        {
            try { File.Delete(tmpSketchPath); } catch { }
        }

        // BUG-10: Feature-graph design enables Export JSON, Export Report, Feature Edit SQLite Sync, and SQLite Hydration
        pvDocs.SwitchTo("doc-pv-2", "DrawingPV2.dwg");
        pvVm.PromptText = "Create a steel flange 120 mm";
        await pvVm.GenerateCadAsync();
        string tmpFeatJson = Path.Combine(Path.GetTempPath(), $"pv_feat_{Guid.NewGuid():N}.json");
        string tmpFeatRep = Path.Combine(Path.GetTempPath(), $"pv_rep_{Guid.NewGuid():N}.json");
        try
        {
            bool canExp = pvVm.CanExportSpecification && pvVm.CanExportCadGeometry;
            bool expJsonOk = pvVm.ExportSpecificationJson(tmpFeatJson, out _) &&
                File.Exists(tmpFeatJson) &&
                File.ReadAllText(tmpFeatJson).Contains("\"representation\": \"feature_graph\"", StringComparison.Ordinal);
            var (repOk, _) = await pvVm.ExportEngineeringReportAsync(tmpFeatRep);
            bool repFeatOk = repOk && File.Exists(tmpFeatRep) &&
                capturedReportBody is not null &&
                capturedReportBody.Contains("\"representation\":\"feature_graph\"", StringComparison.Ordinal);

            // Manual feature edit persists via PersistFeatureHistoryAsync (no longer stays "Not synced")
            int beforeManualPersist = featHistoryPersistCount;
            pvVm.FeatureEditor.FeatureNodes[0].Parameters[0].ValueText = "130";
            await pvVm.ValidateAndExecuteFeaturesAsync();
            bool manualSyncOk = featHistoryPersistCount == beforeManualPersist + 1 &&
                pvVm.BackendSyncStatusText.Contains("Synced (SQLite Rev 2)", StringComparison.Ordinal);

            // Switching away and back preserves Export & Feature state independently
            pvDocs.SwitchTo("doc-pv-3", "DrawingPV3.dwg");
            bool switchEmptyOk = !pvVm.CanExportSpecification && !pvVm.HasFeatureGraph;
            pvDocs.SwitchTo("doc-pv-2", "DrawingPV2.dwg");
            bool switchBackOk = pvVm.CanExportSpecification && pvVm.HasFeatureGraph;

            // Hydrating feature-graph design from GET /designs/{id}
            var detail = await pvApi.GetDesignAsync("doc-pv-feature-saved");
            bool hydrateOk = detail.IsSuccess && detail.Data?.CurrentFeatureSpecification is not null &&
                detail.Data.CurrentFeatureSpecification.Name == "Saved Flange" &&
                detail.Data.Revisions.Count == 1 &&
                detail.Data.Revisions[0].FeatureSpecification is not null;

            if (!(canExp && expJsonOk && repFeatOk && manualSyncOk && switchEmptyOk && switchBackOk && hydrateOk))
            {
                Console.WriteLine($"  [DIAG BUG-10] canExp={canExp} expJson={expJsonOk} repFeat={repFeatOk} manualSync={manualSyncOk}(syncText='{pvVm.BackendSyncStatusText}', cnt={featHistoryPersistCount}) switchEmpty={switchEmptyOk} switchBack={switchBackOk} hydrate={hydrateOk}");
            }
            Assert("BUG-10: Feature-graph Export JSON, Report, Manual Sync, Multi-Doc Switch & SQLite Hydration",
                canExp && expJsonOk && repFeatOk && manualSyncOk && switchEmptyOk && switchBackOk && hydrateOk);
        }
        finally
        {
            try { File.Delete(tmpFeatJson); } catch { }
            try { File.Delete(tmpFeatRep); } catch { }
        }
    }

    Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
    return failed == 0 ? 0 : 1;
}

return await RunAsync();

static HttpResponseMessage JsonResp(HttpStatusCode code, string json) =>
    new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

sealed class FakeDocumentContextProvider : IDocumentContextProvider
{
    private ActiveDrawingInfo _active;

    public FakeDocumentContextProvider(string initialKey, string initialName)
    {
        _active = new ActiveDrawingInfo(true, initialKey, initialName);
    }

    public event EventHandler<ActiveDrawingInfo>? ActiveDrawingChanged;
    public event EventHandler<string>? DrawingClosed;

    public ActiveDrawingInfo GetActiveDrawing() => _active;

    public void SwitchTo(string key, string name)
    {
        _active = new ActiveDrawingInfo(true, key, name);
        ActiveDrawingChanged?.Invoke(this, _active);
    }

    public void Close(string key) => DrawingClosed?.Invoke(this, key);

    public void Dispose() { }
}

sealed class FakeCadService : ICadIntegrationService
{
    private int _nextId = 100;
    public int CallCount { get; private set; }
    public int ExportCallCount { get; private set; }
    public DesignSpecification? LastSpecification { get; private set; }
    public string? LastPreviousEntityId { get; private set; }
    public string? LastExpectedDocumentKey { get; private set; }
    public int LastRevision { get; private set; }
    public string? LastDesignId { get; private set; }
    public bool LastIsRestoration { get; private set; }
    public bool SimulatePreviousEntityDeletedNextCall { get; set; }
    public bool SimulateFailureNextCall { get; set; }
    public bool SimulateFeatureFailureNextCall { get; set; }
    public int FeatureCallCount { get; private set; }
    public List<string>? LastPreviousEntityIds { get; private set; }
    public List<string> LastOutputEntityIds { get; private set; } = new();

    public FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId) =>
        ExecuteFeatureGraph(
            specification,
            expectedDocumentKey,
            string.IsNullOrWhiteSpace(previousEntityId) ? null : new[] { previousEntityId },
            revision,
            designId);

    public FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        IReadOnlyList<string>? previousEntityIds,
        int revision,
        string? designId)
    {
        FeatureCallCount++;
        LastPreviousEntityIds = previousEntityIds?.ToList();
        if (SimulateFeatureFailureNextCall)
        {
            SimulateFeatureFailureNextCall = false;
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                FailedFeatureId = specification.Features.LastOrDefault()?.Id,
                ErrorCode = "CAD_OPERATION_FAILED",
                Message = "Simulated native feature failure; existing geometry preserved via rollback."
            };
        }

        int bodyCount = Math.Max(1, specification.OutputBodies.Count);
        var entIds = Enumerable.Range(0, bodyCount).Select(_ => $"({++_nextId})").ToList();
        LastOutputEntityIds = entIds;
        string entId = entIds[0];
        var diags = specification.Features.Select(f => new FeatureStepDiagnostic
        {
            FeatureId = f.Id,
            FeatureType = f.Type,
            Status = "succeeded",
            OutputKind = "solid",
            DurationMs = 1.2
        }).ToList();

        return new FeatureExecutionResult
        {
            Status = "succeeded",
            Succeeded = true,
            PrimaryEntityId = entId,
            OutputEntityIds = entIds,
            MeasuredVolumeMm3 = 1373.9328,
            VolumeSource = "native_cad",
            Message = $"Mock executed {diags.Count} feature(s) across {entIds.Count} body(s).",
            StepDiagnostics = diags
        };
    }

    public CadGenerationOutcome GenerateGeometry(DesignSpecification specification) =>
        ExecuteRevisionGeometry(specification, expectedDocumentKey: null, previousEntityId: null, revision: 1, designId: null, isRestoration: false);

    public CadGenerationOutcome RegenerateGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey = null,
        string? previousEntityId = null) =>
        ExecuteRevisionGeometry(specification, expectedDocumentKey, previousEntityId, revision: 1, designId: null, isRestoration: false);

    public CadGenerationOutcome ExecuteRevisionGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId,
        bool isRestoration = false)
    {
        CallCount++;
        LastSpecification = specification;
        LastExpectedDocumentKey = expectedDocumentKey;
        LastPreviousEntityId = previousEntityId;
        LastRevision = revision;
        LastDesignId = designId;
        LastIsRestoration = isRestoration;

        bool wasMissing = SimulatePreviousEntityDeletedNextCall;
        SimulatePreviousEntityDeletedNextCall = false;

        if (SimulateFailureNextCall)
        {
            SimulateFailureNextCall = false;
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: "Simulated CAD transaction failure (original entity preserved).",
                EntityId: previousEntityId,
                DocumentKey: expectedDocumentKey);
        }

        string entityId = $"({++_nextId})";

        return new CadGenerationOutcome(
            Succeeded: true,
            IsUnsupported: false,
            Message: $"Mock CAD {specification.ModelType}",
            EntityId: entityId,
            MeasuredVolume: 70875.0,
            ExpectedVolume: 70875.0,
            DocumentKey: expectedDocumentKey,
            PreviousEntityMissing: wasMissing);
    }

    public CadExportOutcome ExportSelectedDesign(
        string? expectedDocumentKey,
        string entityId,
        string outputPath,
        bool overwrite = true)
    {
        ExportCallCount++;
        return new CadExportOutcome(true, $"Mock exported {entityId} to {outputPath}", outputPath, "SelectedDesignEntity");
    }
}

sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _fn;
    public int RequestCount { get; private set; }

    public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> syncFn)
        : this((req, _) => Task.FromResult(syncFn(req))) { }

    public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn)
    {
        _fn = fn;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestCount++;
        return _fn(request, cancellationToken);
    }
}
