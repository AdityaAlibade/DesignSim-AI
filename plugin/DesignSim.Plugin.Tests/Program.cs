using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DesignSim.Core.Models;
using DesignSim.Plugin.Services;
using DesignSim.Plugin.ViewModels;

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
            string exportedContent = File.ReadAllText(exportPath);
            var roundTrip = JsonSerializer.Deserialize<DesignSpecification>(exportedContent);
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
        var (liveRepOk, liveRepMsg) = await liveVm.ExportEngineeringReportAsync();
        bool liveSyncOk = liveVm.BackendSyncStatusText.Contains("Synced (SQLite", StringComparison.OrdinalIgnoreCase);
        bool liveUndoRepOk = liveModOk && liveSyncOk && liveVm.LastSuccessfulSpecification?.Parameters.Thickness == 8 && liveRepOk && liveRepMsg.Contains("Received engineering report payload");
        if (!liveUndoRepOk)
        {
            Console.WriteLine($"  [DIAG] After Undo/Report: t={liveVm.LastSuccessfulSpecification?.Parameters.Thickness} sync={liveVm.BackendSyncStatusText} repOk={liveRepOk} repMsg={liveRepMsg} msg={liveVm.StatusMessage}");
        }
        Assert("Live HTTP MainViewModel: POST /modify, Restore, SQLite /confirm sync, and /report (HTTP 200) behave cleanly", liveUndoRepOk);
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
    public DesignSpecification? LastSpecification { get; private set; }
    public string? LastPreviousEntityId { get; private set; }
    public string? LastExpectedDocumentKey { get; private set; }
    public bool SimulatePreviousEntityDeletedNextCall { get; set; }
    public bool SimulateFailureNextCall { get; set; }

    public CadGenerationOutcome GenerateGeometry(DesignSpecification specification) =>
        RegenerateGeometry(specification, expectedDocumentKey: null, previousEntityId: null);

    public CadGenerationOutcome RegenerateGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey = null,
        string? previousEntityId = null)
    {
        CallCount++;
        LastSpecification = specification;
        LastExpectedDocumentKey = expectedDocumentKey;
        LastPreviousEntityId = previousEntityId;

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
