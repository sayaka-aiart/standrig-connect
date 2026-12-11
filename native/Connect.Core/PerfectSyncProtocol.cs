using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace StandRig.Connect;

internal static class IFacialMocapProtocol
{
    internal const int Port = 49983;
    internal static ReadOnlySpan<byte> StartRequest => "iFacialMocap_sahuasouryya9218sauhuiayeta91555dy3719"u8;

    internal static PerfectSyncFrame? Parse(ReadOnlySpan<byte> packet)
    {
        var coefficients = new Dictionary<string,double>();
        (double Pitch,double Yaw,double Roll)? head = null, leftEye = null, rightEye = null;
        foreach (string field in Encoding.UTF8.GetString(packet).Replace("=", "|").Split('|', StringSplitOptions.TrimEntries))
        {
            int separator = field.IndexOf('#');
            if (separator > 0)
            {
                if (!TryRotation(field[(separator + 1)..], out var rotation)) continue;
                switch (field[..separator])
                {
                    case "head": head = rotation; break;
                    case "leftEye": leftEye = rotation; break;
                    case "rightEye": rightEye = rotation; break;
                }
                continue;
            }
            separator = field.IndexOfAny(['&', '-']);
            if (separator <= 0 || !TryNumber(field.AsSpan(separator + 1), out double value)) continue;
            string name = field[..separator];
            if (name.Equals("trackingStatus", StringComparison.OrdinalIgnoreCase) && value == 0) return null;
            if (PerfectSyncFrame.CanonicalName(name) is string canonical)
                coefficients[canonical] = Math.Clamp(value / 100, 0, 1);
        }
        return coefficients.Count > 0 || head.HasValue || (leftEye.HasValue && rightEye.HasValue)
            ? PerfectSyncFrame.Create(coefficients, head, leftEye, rightEye)
            : null;
    }

    private static bool TryRotation(string field, out (double,double,double) rotation)
    {
        rotation = default;
        string[] values = field.Split(',');
        if (values.Length < 3 || !TryNumber(values[0], out double pitch) ||
            !TryNumber(values[1], out double yaw) || !TryNumber(values[2], out double roll)) return false;
        rotation = (pitch, yaw, roll);
        return true;
    }

    private static bool TryNumber(ReadOnlySpan<char> text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}

internal sealed class VmcFaceProtocol
{
    private const int MaxOutputsPerFrame = 256;
    private static readonly Encoding OscNameEncoding = new UTF8Encoding(false, true);
    private Dictionary<string,double> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,double> pendingCoefficients = new();
    private double lastValueAt;
    private readonly record struct Message(string? OutputName, double Value);

    internal PerfectSyncFrame? Parse(ReadOnlySpan<byte> packet, double now)
    {
        var messages = new List<Message>();
        if (!ReadPacket(packet, messages, depth: 0)) return null;

        if (now - lastValueAt >= .5)
        {
            pending.Clear();
            pendingCoefficients.Clear();
        }
        PerfectSyncFrame? frame = null;
        foreach (var message in messages)
        {
            if (message.OutputName is string name)
            {
                if (pending.Count < MaxOutputsPerFrame || pending.ContainsKey(name))
                {
                    pending[name] = message.Value;
                    if (PerfectSyncFrame.CanonicalName(name) is string canonical)
                        pendingCoefficients[canonical] = Math.Clamp(message.Value, 0, 1);
                }
                lastValueAt = now;
            }
            else if (pending.Count > 0)
            {
                frame = PerfectSyncFrame.Create(pendingCoefficients) with { VmcOutputs = pending };
                pending = new(StringComparer.OrdinalIgnoreCase);
                pendingCoefficients.Clear();
            }
        }
        return frame;
    }

    private static bool ReadPacket(ReadOnlySpan<byte> packet, List<Message> messages, int depth)
    {
        if (depth > 8 || !ReadString(ref packet, out var address)) return false;
        if (address.SequenceEqual("#bundle"u8))
        {
            if (packet.Length < 8) return false;
            packet = packet[8..]; // OSC time tag. Live frames are applied on receipt.
            while (!packet.IsEmpty)
            {
                if (packet.Length < 4) return false;
                int length = BinaryPrimitives.ReadInt32BigEndian(packet);
                packet = packet[4..];
                if (length <= 0 || length % 4 != 0 || length > packet.Length ||
                    !ReadPacket(packet[..length], messages, depth + 1)) return false;
                packet = packet[length..];
            }
            return true;
        }

        if (address.SequenceEqual("/VMC/Ext/Blend/Apply"u8))
        {
            if (!packet.SequenceEqual(",\0\0\0"u8)) return false;
            messages.Add(new(null, 0));
        }
        else if (address.SequenceEqual("/VMC/Ext/Blend/Val"u8))
        {
            if (!ReadString(ref packet, out var tags) || !tags.SequenceEqual(",sf"u8) ||
                !ReadString(ref packet, out var name) || packet.Length != 4) return false;
            float value = BinaryPrimitives.ReadSingleBigEndian(packet);
            if (name.Length is > 0 and <= VmcMappingStore.MaxOutputNameBytes && float.IsFinite(value))
            {
                try
                {
                    string outputName = OscNameEncoding.GetString(name);
                    if (VmcMappingStore.ValidOutputName(outputName)) messages.Add(new(outputName, value));
                }
                catch (DecoderFallbackException) { }
            }
        }
        return true;
    }

    private static bool ReadString(ref ReadOnlySpan<byte> packet, out ReadOnlySpan<byte> value)
    {
        value = default;
        int end = packet.IndexOf((byte)0);
        if (end < 0) return false;
        int padded = (end + 4) & ~3;
        if (padded > packet.Length) return false;
        value = packet[..end];
        packet = packet[padded..];
        return true;
    }
}
