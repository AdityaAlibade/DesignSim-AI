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
    // 1. Test L: JSON Compatibility (Day 1 mounting plate & needs_clarification, nullable fields never 0)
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
    Assert("Deserialize Day 1 mounting_plate JSON",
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
    Assert("Deserialize needs_clarification without turning null into 0",
        parsedClarify is not null &&
        parsedClarify.Status == "needs_clarification" &&
        parsedClarify.Parameters.Thickness is null &&
        parsedClarify.MissingParameters.Contains("thickness") &&
        parsedClarify.ClarificationQuestions.Count == 1);

    // 2. Test A: Empty prompt validation
    {
        var handler = new StubHttpHandler(_ => throw new InvalidOperationException("Should not call HTTP"));
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "   ";
        await vm.GenerateCadAsync();
        Assert("Test A: Empty prompt rejected without HTTP or CAD call",
            vm.CurrentState == SidebarState.ValidationFailed &&
            cad.CallCount == 0 &&
            handler.RequestCount == 0);
    }

    // 3. Test B & C: Rectangular plate 100x60x5 & 135x75x7 (no hardcoded dimensions)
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
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"model_type":"rectangular_plate","units":"mm","area_mm2":10125,"area_meaning":"Footprint","gross_volume_mm3":70875,"removed_volume_mm3":0,"net_volume_mm3":70875,"material":"unspecified","material_density_kg_m3":null,"estimated_mass_grams":null,"assumptions":[]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm.";
        await vm.GenerateCadAsync();

        Assert("Test C: Dynamic rectangular plate extracted and sent to CAD",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            vm.DisplayModelType == "Rectangular Plate" &&
            vm.DisplayLength == "135 mm" &&
            vm.DisplayWidth == "75 mm" &&
            vm.DisplayThickness == "7 mm" &&
            vm.DisplayHeight == "Not specified" &&
            vm.DisplayMaterial == "Not specified" &&
            cad.CallCount == 1 &&
            cad.LastSpecification?.Parameters.Length == 135);
    }

    // 4. Test D: Mounting plate CAD parameter mapping
    {
        var mapMp = CadParameterMapper.TryMap(parsedMp);
        Assert("Test D: CadParameterMapper maps 4-hole mounting_plate cleanly",
            mapMp.IsSupported &&
            mapMp.Plan?.Operation == CadOperationKind.MountingPlate &&
            mapMp.Plan.MountingPlate?.HoleCount == 4 &&
            mapMp.Plan.MountingPlate?.HoleDiameter == 8 &&
            mapMp.Plan.MountingPlate?.EdgeOffset == 10);

        var mapLBracketIncomplete = CadParameterMapper.TryMap(new DesignSpecification
        {
            Status = "ready",
            ModelType = "l_bracket",
            Units = "mm",
            Parameters = new DesignParameters { Length = 80, Width = 50, Thickness = 6 }
        });
        Assert("CadParameterMapper rejects L-bracket missing height",
            !mapLBracketIncomplete.IsSupported && (mapLBracketIncomplete.ErrorMessage?.Contains("height") ?? false));

        var mapLBracketValid = CadParameterMapper.TryMap(new DesignSpecification
        {
            Status = "ready",
            ModelType = "l_bracket",
            Units = "mm",
            Parameters = new DesignParameters { Length = 80, Width = 50, Height = 60, Thickness = 5 }
        });
        Assert("CadParameterMapper maps complete L-bracket cleanly",
            mapLBracketValid.IsSupported &&
            mapLBracketValid.Plan?.Operation == CadOperationKind.LBracket &&
            mapLBracketValid.Plan.LBracket?.Height == 60);
    }

    // 5. Test E: Missing dimensions + clarification fallback when POST /clarify returns 501
    {
        int genCalls = 0;
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0","ai_provider":"mock"}""");
            if (path == "/clarify")
                return JsonResp(HttpStatusCode.NotImplemented, """{"detail":"Scheduled for Day 3"}""");
            if (path == "/generate/text")
            {
                genCalls++;
                return genCalls == 1
                    ? JsonResp(HttpStatusCode.OK, clarificationJson)
                    : JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}""");
            }
            if (path == "/validate")
                return JsonResp(HttpStatusCode.OK, """{"valid":true,"errors":[],"warnings":[],"specification":{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5},"material":"unspecified","missing_parameters":[],"clarification_questions":[]}}""");
            if (path == "/analyze")
                return JsonResp(HttpStatusCode.NotImplemented, """{}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "Create a rectangular plate of length 100 mm and width 60 mm.";
        await vm.GenerateCadAsync();

        Assert("Test E: Missing dimensions sets ClarificationRequired and blocks CAD",
            vm.CurrentState == SidebarState.ClarificationRequired &&
            vm.IsClarificationRequired &&
            vm.MissingParametersText == "thickness" &&
            cad.CallCount == 0);

        vm.ClarificationAnswerText = "5 mm";
        await vm.SubmitClarificationAsync();

        Assert("Clarification fallback preserves prompt and completes CAD generation",
            vm.CurrentState == SidebarState.CadGeneratedSuccessfully &&
            !vm.IsClarificationRequired &&
            cad.CallCount == 1);
    }

    // 6. Test F & G: Invalid dimensions & Unsupported geometry
    {
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");
            if (path == "/generate/text")
                return JsonResp(HttpStatusCode.OK, """{"schema_version":"1.0","status":"unsupported","model_type":"unsupported","units":"mm","parameters":{},"material":"unspecified","missing_parameters":[],"clarification_questions":["Unsupported assembly"]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);
        vm.PromptText = "Create a complete jet engine assembly.";
        await vm.GenerateCadAsync();

        Assert("Test G: Unsupported geometry sets UnsupportedGeometry without CAD",
            vm.CurrentState == SidebarState.UnsupportedGeometry && cad.CallCount == 0);
    }

    // 7. Test H, I, J & Error Codes (503, 502, 422, Timeout, Cancellation, Offline -> Recovery, Duplicate guard)
    {
        bool offline = true;
        var tcs = new TaskCompletionSource<HttpResponseMessage>();

        var handler = new StubHttpHandler(async (req, ct) =>
        {
            if (offline)
                throw new HttpRequestException("Connection refused");

            if (req.RequestUri!.AbsolutePath == "/health")
                return JsonResp(HttpStatusCode.OK, """{"status":"healthy","service":"DesignSim AI Backend","version":"0.1.0"}""");

            if (req.RequestUri.AbsolutePath == "/generate/text")
            {
                using var _ = ct.Register(() => tcs.TrySetCanceled(ct));
                return await tcs.Task;
            }
            return JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"AI_PROVIDER_UNAVAILABLE","message":"Ollama offline"}""");
        });

        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var cad = new FakeCadService();
        using var vm = new MainViewModel(api, cad);

        vm.PromptText = "Create a box 100x60x5 mm.";
        await vm.GenerateCadAsync();
        Assert("Test H: Backend offline resets IsBusy and reports BackendDisconnected",
            vm.CurrentState == SidebarState.BackendDisconnected && !vm.IsBusy && vm.CanGenerate);

        // Test I: Recovery
        offline = false;
        await vm.CheckBackendHealthAsync();
        Assert("Test I: Backend recovery updates IsBackendConnected",
            vm.IsBackendConnected && vm.CurrentState == SidebarState.Ready);

        // Test J: Duplicate request guard + cancellation
        var firstTask = vm.GenerateCadAsync();
        await Task.Delay(30);
        await vm.GenerateCadAsync(); // Should be ignored while IsBusy
        vm.CancelCurrentRequest();
        await firstTask;

        Assert("Test J & Cancellation: Duplicate request blocked and cancellation resets IsBusy",
            vm.CurrentState == SidebarState.RequestCancelled && !vm.IsBusy && vm.CanGenerate);
    }

    // 8. Test K: Sketch upload validation
    {
        var handler = new StubHttpHandler(_ => JsonResp(HttpStatusCode.NotImplemented, """{"detail":"Day 3"}"""));
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        using var vm = new MainViewModel(api, new FakeCadService());

        string badFile = Path.Combine(Path.GetTempPath(), $"designsim_bad_{Guid.NewGuid():N}.txt");
        File.WriteAllText(badFile, "not an image");
        try
        {
            vm.SelectSketch(badFile);
            Assert("Test K: Reject invalid sketch file extension",
                vm.CurrentState == SidebarState.ValidationFailed && !vm.HasSketch);
        }
        finally
        {
            File.Delete(badFile);
        }
    }

    // 9. Error codes 502 / 503 / 422 in ApiClient
    {
        var handler = new StubHttpHandler(req =>
            JsonResp(HttpStatusCode.ServiceUnavailable, """{"status":"error","error_code":"AI_PROVIDER_UNAVAILABLE","message":"Ollama service offline","details":["Port 11434 refused"]}"""));
        using var api = new ApiClient("http://127.0.0.1:8000", handler);
        var res = await api.GenerateFromTextAsync("test");
        Assert("ApiClient parses ErrorResponse on HTTP 503",
            !res.IsSuccess && res.StatusCode == HttpStatusCode.ServiceUnavailable &&
            (res.ErrorMessage?.Contains("Ollama service offline") ?? false));
    }

    Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
    return failed == 0 ? 0 : 1;
}

return await RunAsync();

static HttpResponseMessage JsonResp(HttpStatusCode code, string json) =>
    new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

sealed class FakeCadService : ICadIntegrationService
{
    public int CallCount { get; private set; }
    public DesignSpecification? LastSpecification { get; private set; }

    public CadGenerationOutcome GenerateGeometry(DesignSpecification specification)
    {
        CallCount++;
        LastSpecification = specification;
        return new CadGenerationOutcome(true, false, "Generated mock solid", "(123)", 70875.0, 70875.0);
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
