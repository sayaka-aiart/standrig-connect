using System.Text.Json;
using StandRig.Connect.Evaluation;

internal static class PerfectSyncPlaybackChecks
{
    internal static void RunExport(string path)
    {
        using var evaluator = new ModelEvaluator();
        using var metadata = JsonDocument.Parse(evaluator.Load(ModelDocument.Read(path)));
        var parameters = metadata.RootElement.GetProperty("parameters");
        var values = parameters.EnumerateArray().Select(p => p.GetProperty("id").GetString()!)
            .Where(id => id.StartsWith("ParamARKit", StringComparison.Ordinal))
            .Select((id, index) => (id, weight: (index + 1) / 64d)).ToDictionary(p => p.id, p => p.weight);
        if (values.Count != 52) throw new Exception("Expected all 52 channels in the .srig export");

        var playback = new TrackingPlayback(() => 1);
        playback.ConfigurePerfectSync(parameters);
        playback.LoadProfile(DefaultTracking.CreateForModel(metadata.RootElement));
        playback.SetEnabled(true);
        playback.SubmitPerfectSync(new Dictionary<string,double>(), new Dictionary<string,double>(), values, false);
        var overlay = playback.Advance(evaluator);
        var neutral = evaluator.Render("""{"time":0,"physics":false}""");
        var rendered = evaluator.Render(JsonSerializer.Serialize(new { time = .01, physics = false, values = overlay }));
        using var packet = JsonDocument.Parse(rendered.Metadata);
        var actual = packet.RootElement.GetProperty("values");
        if (values.Any(pair => actual.GetProperty(pair.Key).GetDouble() != pair.Value) || rendered.Vertices.Length == 0)
            throw new Exception("Exported ARKit values did not reach the native render packet");
        if (neutral.Vertices.SequenceEqual(rendered.Vertices))
            throw new Exception("No rendered geometry moved. Use an .srig with at least one authored ARKit deformation.");
        Console.WriteLine("PASS all 52 StandRig export weights reach Connect render and move authored geometry");
    }

    internal static void Run()
    {
        const string fixture = """
            {"schemaVersion":"0.1.0","name":"Perfect Sync","stage":{"width":64,"height":64},
             "parameters":[{"id":"ParamARKitTongueOut","label":"Tongue","min":0,"max":1,"default":0},
              {"id":"ParamARKitEyeBlinkLeft","label":"Left blink","min":0,"max":1,"default":0}],
             "assets":[],"parts":[],"physics":{"enabled":false,"chains":[]}}
            """;
        using var evaluator = new ModelEvaluator();
        using var metadata = JsonDocument.Parse(evaluator.Load(fixture));
        double clock = 1;
        var playback = new TrackingPlayback(() => clock);
        playback.ConfigurePerfectSync(metadata.RootElement.GetProperty("parameters"));
        playback.LoadProfile(DefaultTracking.CreateForModel(metadata.RootElement));
        playback.SetEnabled(true);

        var pose = new Dictionary<string,double> { ["faceYaw"] = .4 };
        var standard = new Dictionary<string,double> { ["mouthOpen"] = .75, ["eyeLOpen"] = 0 };
        var shapes = new Dictionary<string,double>
        {
            ["ParamARKitTongueOut"] = .8, ["ParamARKitEyeBlinkLeft"] = .3,
            ["ParamARKitEyeBlinkRight"] = 1
        };
        playback.SubmitPerfectSync(pose, standard, shapes, false);
        var mapped = playback.Advance(evaluator)!;
        if (!playback.State.Active || mapped["ParamARKitTongueOut"] != .8 ||
            mapped["ParamARKitEyeBlinkLeft"] != .3 || !mapped.ContainsKey("ParamAngleX") ||
            mapped.ContainsKey("ParamARKitEyeBlinkRight") || mapped.ContainsKey("ParamMouthOpen"))
            throw new Exception("External pose or ARKit channel routing failed");

        playback.SubmitPerfectSync(pose, standard, shapes, true);
        if (!playback.Advance(evaluator)!.ContainsKey("ParamMouthOpen"))
            throw new Exception("Standard expression opt-in was ignored");
        clock += .51;
        if (playback.Advance(evaluator) != null || playback.State.Active)
            throw new Exception("Stale external weights remained applied");

        playback.SubmitPerfectSync(pose, standard, shapes, false);
        playback.Advance(evaluator);
        playback.ClearInput();
        playback.SubmitCamera(standard);
        var camera = playback.Advance(evaluator)!;
        if (!camera.ContainsKey("ParamMouthOpen") || camera.ContainsKey("ParamARKitTongueOut"))
            throw new Exception("Camera did not recover on source switch");

        using var legacy = JsonDocument.Parse(evaluator.Load(fixture.Replace("ParamARKit", "Unmapped")));
        var standardRig = new TrackingPlayback(() => 1);
        standardRig.ConfigurePerfectSync(legacy.RootElement.GetProperty("parameters"));
        standardRig.LoadProfile(DefaultTracking.CreateForModel(legacy.RootElement));
        standardRig.SetEnabled(true);
        standardRig.SubmitPerfectSync(pose, standard, shapes, false);
        if (!standardRig.Advance(evaluator)!.ContainsKey("ParamMouthOpen"))
            throw new Exception("Legacy model lost standard expressions");
        Console.WriteLine("PASS Perfect Sync model mapping, fallback, source switch and expiry");
        CheckCustomVmc(evaluator, fixture);
    }

    private static void CheckCustomVmc(ModelEvaluator evaluator, string fixture)
    {
        using var metadata = JsonDocument.Parse(evaluator.Load(fixture));
        double clock = 1;
        string? destination = "ParamMouthForm";
        var playback = new TrackingPlayback(() => clock, outputs => destination == null ? null : new Dictionary<string,double>
        {
            [destination] = outputs["MouthX"] * 4,
            ["MissingParameter"] = .7
        });
        playback.ConfigurePerfectSync(metadata.RootElement.GetProperty("parameters"));
        playback.LoadProfile(DefaultTracking.CreateForModel(metadata.RootElement));
        playback.SetEnabled(true);
        var empty = new Dictionary<string,double>();
        var shapes = new Dictionary<string,double> { ["ParamARKitTongueOut"] = .5 };
        var custom = new Dictionary<string,double> { ["MouthX"] = -.75 };
        playback.SubmitPerfectSync(empty, empty, shapes, false, custom);
        var result = playback.Advance(evaluator)!;
        if (result.Count != 2 || result["ParamMouthForm"] != -1 || result["ParamARKitTongueOut"] != .5)
            throw new Exception("VMC destination, clamping or ARKit coexistence failed");
        destination = "ParamARKitTongueOut";
        if (playback.Advance(evaluator)!["ParamARKitTongueOut"] != 0)
            throw new Exception("Explicit live routing did not replace the automatic channel");
        destination = null;
        if (playback.Advance(evaluator)!["ParamARKitTongueOut"] != .5)
            throw new Exception("Deleting a live routing did not restore the automatic channel");
        destination = "ParamMouthForm";
        playback.SubmitPerfectSync(empty, empty, empty, false, custom);
        if (playback.Advance(evaluator)!["ParamMouthForm"] != -1 || !playback.State.Active)
            throw new Exception("Custom-only VMC frame did not activate tracking");
        clock += .51;
        if (playback.Advance(evaluator) != null || playback.State.Active)
            throw new Exception("Stale custom VMC values survived expiry");
        Console.WriteLine("PASS custom VMC render input, live updates/removal, ARKit precedence and frame expiry");
    }
}
