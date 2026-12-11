namespace StandRig.Connect;

public sealed record PerfectSyncFrame(
    IReadOnlyDictionary<string,double> Parameters,
    IReadOnlyDictionary<string,double> Pose,
    IReadOnlyDictionary<string,double> StandardExpressions,
    IReadOnlyDictionary<string,double>? VmcOutputs = null)
{
    public const string ParameterPrefix = "ParamARKit";

    // Apple ARFaceAnchor.BlendShapeLocation. These IDs also drive StandRig authoring.
    internal static readonly string[] Names = """
        eyeBlinkLeft eyeLookDownLeft eyeLookInLeft eyeLookOutLeft eyeLookUpLeft eyeSquintLeft eyeWideLeft
        eyeBlinkRight eyeLookDownRight eyeLookInRight eyeLookOutRight eyeLookUpRight eyeSquintRight eyeWideRight
        jawForward jawLeft jawRight jawOpen
        mouthClose mouthFunnel mouthPucker mouthLeft mouthRight mouthSmileLeft mouthSmileRight
        mouthFrownLeft mouthFrownRight mouthDimpleLeft mouthDimpleRight mouthStretchLeft mouthStretchRight
        mouthRollLower mouthRollUpper mouthShrugLower mouthShrugUpper mouthPressLeft mouthPressRight
        mouthLowerDownLeft mouthLowerDownRight mouthUpperUpLeft mouthUpperUpRight
        browDownLeft browDownRight browInnerUp browOuterUpLeft browOuterUpRight
        cheekPuff cheekSquintLeft cheekSquintRight noseSneerLeft noseSneerRight tongueOut
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static readonly Dictionary<string,string> Aliases = BuildAliases();

    private static Dictionary<string,string> BuildAliases()
    {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Names)
        {
            result.Add(name, name);
            result.Add(ParameterId(name), name);
            if (name.EndsWith("Left", StringComparison.Ordinal)) result.Add(name[..^4] + "_L", name);
            if (name.EndsWith("Right", StringComparison.Ordinal)) result.Add(name[..^5] + "_R", name);
        }
        return result;
    }

    internal static string? CanonicalName(string name) => Aliases.GetValueOrDefault(name);
    private static string ParameterId(string name) => ParameterPrefix + char.ToUpperInvariant(name[0]) + name[1..];
    private static double Signed(double value) => Math.Clamp(value, -1, 1);

    internal static PerfectSyncFrame Create(Dictionary<string,double> coefficients,
        (double Pitch,double Yaw,double Roll)? head = null,
        (double Pitch,double Yaw,double Roll)? leftEye = null,
        (double Pitch,double Yaw,double Roll)? rightEye = null)
    {
        var pose = new Dictionary<string,double>();
        if (head is {} h)
        {
            const double radians = Math.PI / 180;
            pose["faceYaw"] = Signed(h.Yaw * radians / .55);
            pose["facePitch"] = Signed(-h.Pitch * radians / .45);
            pose["faceRoll"] = Signed(h.Roll * radians / .55);
            pose["bodyYaw"] = pose["faceYaw"] * .55;
            pose["bodyPitch"] = pose["facePitch"] * .45;
        }

        double Score(string name) => coefficients.GetValueOrDefault(name);
        bool Has(params string[] names) => names.Any(coefficients.ContainsKey);
        if (leftEye is {} l && rightEye is {} r)
        {
            pose["eyeBallX"] = Signed((l.Yaw + r.Yaw) / 60);
            pose["eyeBallY"] = Signed(-(l.Pitch + r.Pitch) / 60);
        }

        var standard = new Dictionary<string,double>();
        if (!pose.ContainsKey("eyeBallX") && Has("eyeLookOutLeft", "eyeLookInLeft", "eyeLookInRight", "eyeLookOutRight"))
            standard["eyeBallX"] = (Score("eyeLookOutLeft") - Score("eyeLookInLeft") + Score("eyeLookInRight") - Score("eyeLookOutRight")) * .5;
        if (!pose.ContainsKey("eyeBallY") && Has("eyeLookUpLeft", "eyeLookUpRight", "eyeLookDownLeft", "eyeLookDownRight"))
            standard["eyeBallY"] = (Score("eyeLookUpLeft") + Score("eyeLookUpRight") - Score("eyeLookDownLeft") - Score("eyeLookDownRight")) * .5;
        if (Has("eyeBlinkLeft")) standard["eyeLOpen"] = 1 - Score("eyeBlinkLeft");
        if (Has("eyeBlinkRight")) standard["eyeROpen"] = 1 - Score("eyeBlinkRight");
        if (Has("jawOpen")) standard["mouthOpen"] = Score("jawOpen");
        if (Has("mouthFunnel", "mouthPucker", "mouthStretchLeft", "mouthStretchRight"))
            standard["mouthForm"] = Math.Max(Score("mouthFunnel"), Score("mouthPucker")) - Math.Max(Score("mouthStretchLeft"), Score("mouthStretchRight"));
        if (Has("mouthSmileLeft", "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight"))
            standard["mouthSmile"] = (Score("mouthSmileLeft") + Score("mouthSmileRight") - Score("mouthFrownLeft") - Score("mouthFrownRight")) * .5;
        if (Has("browInnerUp", "browOuterUpLeft", "browDownLeft"))
            standard["browLY"] = Signed(Score("browInnerUp") * .5 + Score("browOuterUpLeft") * .7 - Score("browDownLeft"));
        if (Has("browInnerUp", "browOuterUpRight", "browDownRight"))
            standard["browRY"] = Signed(Score("browInnerUp") * .5 + Score("browOuterUpRight") * .7 - Score("browDownRight"));
        return new(coefficients.ToDictionary(pair => ParameterId(pair.Key), pair => pair.Value), pose, standard);
    }
}
