using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using StandRig.Connect;

internal static class PerfectSyncChecks
{
    private static byte[] OscString(string value)
    {
        byte[] text = Encoding.UTF8.GetBytes(value);
        byte[] padded = new byte[(text.Length + 4) & ~3];
        text.CopyTo(padded, 0);
        return padded;
    }

    private static byte[] Value(string name, float weight)
    {
        var number = new byte[4];
        BinaryPrimitives.WriteSingleBigEndian(number, weight);
        return [..OscString("/VMC/Ext/Blend/Val"), ..OscString(",sf"), ..OscString(name), ..number];
    }

    private static byte[] Bundle(params byte[][] messages)
    {
        using var output = new MemoryStream();
        output.Write("#bundle\0"u8);
        output.Write(new byte[8]);
        Span<byte> length = stackalloc byte[4];
        foreach (byte[] message in messages)
        {
            BinaryPrimitives.WriteInt32BigEndian(length, message.Length);
            output.Write(length);
            output.Write(message);
        }
        return output.ToArray();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static async Task Run()
    {
        var fields = PerfectSyncFrame.Names.Select((name, index) =>
        {
            string wireName = name.EndsWith("Left") ? name[..^4] + "_L"
                : name.EndsWith("Right") ? name[..^5] + "_R" : name;
            return wireName + (index % 2 == 0 ? "-" : "&") + (index + 1);
        });
        string packet = string.Join('|', fields) + "|trackingStatus-1=head#-10,12,-4,0,0,0|rightEye#-9,2,0|leftEye#-9,4,0|";
        var iphone = IFacialMocapProtocol.Parse(Encoding.UTF8.GetBytes(packet))!;
        Check(iphone.Parameters.Count == 52, "iFacialMocap lost one or more ARKit coefficients");
        Check(iphone.Parameters["ParamARKitEyeBlinkLeft"] == .01 &&
            iphone.Parameters["ParamARKitEyeBlinkRight"] == .08 &&
            iphone.Parameters["ParamARKitTongueOut"] == .52, "iFacialMocap renamed or rescaled a coefficient");
        Check(iphone.Pose["facePitch"] > 0 && iphone.Pose["faceRoll"] < 0 &&
            iphone.Pose["eyeBallX"] == .1 && iphone.Pose["eyeBallY"] == .3, "iFacialMocap pose was not decoded");
        Check(IFacialMocapProtocol.Parse("eyeBlink_L-75|trackingStatus-0=head#0,0,0"u8) == null &&
            IFacialMocapProtocol.Parse("eyeBlink_L&NaN"u8) == null, "iFacialMocap accepted inactive or invalid input");

        byte[] apply = [..OscString("/VMC/Ext/Blend/Apply"), ..OscString(",")];
        var parser = new VmcFaceProtocol();
        Check(parser.Parse(Value("jawOpen", 1), 1) == null && parser.Parse(apply, 1.6) == null,
            "VMC published a partial or stale batch");
        var malformed = Bundle(Value("eyeBlinkLeft", 1), apply)[..^1];
        Check(parser.Parse(malformed, 2) == null && parser.Parse(apply, 2) == null, "Truncated OSC batch changed the receiver state");
        var custom = parser.Parse(Bundle(Value("MouthX", -.25f), Value("jawOpen", float.NaN), apply), 2)!;
        Check(custom.Parameters.Count == 0 && custom.VmcOutputs is {} raw && raw.Count == 1 && raw["mouthx"] == -.25,
            "Custom OSC lost signed values or accepted non-finite input");

        var frames = Channel.CreateUnbounded<PerfectSyncFrame>();
        int port;
        {
            using var receiver = PerfectSyncReceiver.StartVmc(0, frame => frames.Writer.TryWrite(frame));
            port = receiver.LocalPort;
            using var sender = new UdpClient();
            var target = new IPEndPoint(IPAddress.Loopback, port);
            var values = PerfectSyncFrame.Names.Select((name, index) => Value(name.ToUpperInvariant(), (index + 1) / 64f)).ToArray();
            await sender.SendAsync(Bundle(Bundle(values[..26]), Bundle(values[26..]), apply), target);
            var vmc = await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            Check(vmc.Parameters.Count == 52 && vmc.Parameters["ParamARKitTongueOut"] == 52 / 64d && vmc.Pose.Count == 0,
                "VBridger VMC UDP did not preserve all 52 shape weights");
            await sender.SendAsync(Value("mouthSmileLeft", .25f), target);
            await sender.SendAsync(Value("MouthX", -.375f), target);
            await sender.SendAsync(Value("頬の出力", .5f), target);
            await sender.SendAsync(apply, target);
            var partial = await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            Check(partial.Parameters.Count == 1 && partial.Parameters["ParamARKitMouthSmileLeft"] == .25 &&
                partial.VmcOutputs is { Count: 3 } customOutputs && customOutputs["MOUTHX"] == -.375 && customOutputs["頬の出力"] == .5,
                "VMC split frame failed or retained missing values");
        }
        using var restarted = PerfectSyncReceiver.StartVmc(port, _ => { });
        Console.WriteLine("PASS Perfect Sync 52 coefficients, iFacialMocap pose, VMC loopback, split batches and restart");
    }
}
