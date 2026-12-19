// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;
using StandRig.Connect.Evaluation;

// Compare the same render packets in two independent embedded engines.
// Only load the repository's own generated bundles, never scripts from a model.
internal static class VertexBenchmark
{
    private const int Frames = 301, Warmup = 30;

    public static void Run(string path)
    {
        var model = ModelDocument.EvaluationJson(ModelDocument.Read(Path.GetFullPath(path)));
        using var js = new V8ScriptEngine();
        using var rust = new V8ScriptEngine();
        var commit = LoadBundle(js, "native/Connect.Evaluation/Resources", false);
        if (commit != LoadBundle(rust, "reports/vertex-rust", true))
            throw new InvalidDataException("Rebuild both evaluators from the same source revision.");
        var metadata = (string)js.Script.StandRigEvaluation.load(model);
        if (metadata != (string)rust.Script.StandRigEvaluation.load(model))
            throw new InvalidDataException("Model metadata differs.");
        using var doc = JsonDocument.Parse(metadata);
        var defs = doc.RootElement.GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("id").GetString()!);
        var jsTimes = new List<double>();
        var rustTimes = new List<double>();
        long vertices = 0, indices = 0;
        for (int i = 0; i < Frames; i++)
        {
            double time = i / 60d;
            var values = new Dictionary<string, double>();
            void Set(string id, double value)
            {
                if (defs.TryGetValue(id, out var def))
                    values[id] = Math.Clamp(value, def.GetProperty("min").GetDouble(), def.GetProperty("max").GetDouble());
            }
            Set("ParamAngleX", 28 * Math.Sin(time * 3.11));
            Set("ParamAngleY", 25 * Math.Sin(time * 5.18));
            Set("ParamAngleZ", 23 * Math.Sin(time * 4.33));
            Set("ParamBodyAngleX", 9.8 * Math.Sin(time * 2.67));
            Set("ParamBodyAngleY", 7.7 * Math.Cos(time * 2.39));
            Set("ParamBodyAngleZ", 9.3 * Math.Cos(time * 3.76));
            Set(defs.ContainsKey("ParamMouthOpenY") ? "ParamMouthOpenY" : "ParamMouthOpen", (1 - Math.Cos(9 * time)) * .5);
            Set("X", Math.Sin(time * 3.11));
            Set("Y", Math.Sin(time * 5.18));
            if (values.Count == 0) throw new InvalidDataException("No supported benchmark parameters.");
            var request = JsonSerializer.Serialize(new { time, values, physics = true });
            RenderFrame Measure(V8ScriptEngine engine, List<double> samples)
            {
                long start = Stopwatch.GetTimestamp();
                dynamic api = engine.Script.StandRigEvaluation;
                string packet = api.renderPacket(request);
                var xyuv = ((ITypedArray<float>)api.renderVertices()).ToArray();
                var triangles = ((ITypedArray<uint>)api.renderIndices()).ToArray();
                if (i >= Warmup) samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                return new RenderFrame(packet, xyuv, triangles);
            }
            RenderFrame a, b;
            if (i % 2 == 0) { a = Measure(js, jsTimes); b = Measure(rust, rustTimes); }
            else { b = Measure(rust, rustTimes); a = Measure(js, jsTimes); }
            if (a.Metadata != b.Metadata || !a.Indices.AsSpan().SequenceEqual(b.Indices) ||
                !MemoryMarshal.AsBytes(a.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Vertices.AsSpan())))
                throw new InvalidDataException($"Render packet differs at frame {i}.");
            vertices += a.Vertices.Length / 4;
            indices += a.Indices.Length;
        }
        if (vertices == 0 || indices == 0) throw new InvalidDataException("No rendered geometry.");
        Console.WriteLine(JsonSerializer.Serialize(new {
            frames = Frames, warmup = Warmup, vertices, indices,
            javascript = Stats(jsTimes), rustWasm = Stats(rustTimes)
        }));
    }

    private static object Stats(List<double> times)
    {
        times.Sort();
        return new { meanMs = times.Average(), medianMs = times[times.Count / 2], p95Ms = times[(int)(times.Count * .95)] };
    }

    private static string LoadBundle(V8ScriptEngine engine, string directory, bool rust)
    {
        var code = File.ReadAllBytes(Path.Combine(directory, "evaluator.js"));
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "provenance.json")));
        var info = doc.RootElement;
        var isRust = info.TryGetProperty("vertexBackend", out var backend) && backend.GetString() == "rust-wasm";
        if (isRust != rust || !Convert.ToHexString(SHA256.HashData(code)).Equals(
                info.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Rebuild evaluator in {directory}.");
        engine.Execute(Encoding.UTF8.GetString(code));
        return info.GetProperty("commit").GetString()!;
    }
}
