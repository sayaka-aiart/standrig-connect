using System.Text;
using System.Text.Json;

namespace StandRig.Connect;

public sealed record VmcOutputMapping(string OutputName, string ParameterId, double Scale = 1, double Offset = 0);
public sealed record VmcMappingSnapshot(string Revision, IReadOnlyList<VmcOutputMapping> Mappings);

public sealed class VmcMappingStore
{
    public const int MaxMappings = 100;
    public const int MaxOutputNameBytes = 128;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly object gate = new();
    private readonly string? path;
    private VmcMappingSnapshot snapshot = new(NewRevision(), Array.AsReadOnly(Array.Empty<VmcOutputMapping>()));
    public string? LoadError { get; private set; }

    public VmcMappingStore(string? path = null)
    {
        this.path = path;
        if (path == null) return;
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 256 * 1024) throw new ArgumentException("VMC settings are too large.");
            var entries = JsonSerializer.Deserialize<VmcOutputMapping[]>(file, Json) ??
                throw new ArgumentException("Invalid VMC mapping list.");
            snapshot = new(NewRevision(), Validate(entries));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            LoadError = ex.Message;
        }
    }

    public VmcMappingSnapshot Snapshot => Volatile.Read(ref snapshot);

    public VmcMappingSnapshot Replace(string expectedRevision, IReadOnlyList<VmcOutputMapping> mappings)
    {
        var next = Validate(mappings);
        lock (gate)
        {
            if (expectedRevision != snapshot.Revision)
                throw new ParameterSessionException("VMC mappings changed; reload the current revision.");
            if (LoadError == null && next.SequenceEqual(snapshot.Mappings)) return snapshot;

            if (path != null)
            {
                string file = Path.GetFullPath(path);
                string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                try
                {
                    File.WriteAllText(temporary, JsonSerializer.Serialize(next, Json));
                    File.Move(temporary, file, overwrite: true);
                }
                finally
                {
                    try { File.Delete(temporary); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }

            LoadError = null;
            var updated = new VmcMappingSnapshot(NewRevision(), next);
            Volatile.Write(ref snapshot, updated);
            return updated;
        }
    }

    public IReadOnlyDictionary<string,double>? Resolve(IReadOnlyDictionary<string,double> outputs)
    {
        Dictionary<string,double>? result = null;
        foreach (var row in Snapshot.Mappings)
        {
            if (!outputs.TryGetValue(row.OutputName, out double value)) continue;
            double mapped = value * row.Scale + row.Offset;
            if (double.IsFinite(mapped)) (result ??= new())[row.ParameterId] = mapped;
        }
        return result;
    }

    internal static bool ValidOutputName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.Any(char.IsControl) &&
        Encoding.UTF8.GetByteCount(name) <= MaxOutputNameBytes;

    private static IReadOnlyList<VmcOutputMapping> Validate(IReadOnlyList<VmcOutputMapping> mappings)
    {
        if (mappings.Count > MaxMappings) throw new ArgumentException($"At most {MaxMappings} VMC mappings are allowed.");
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in mappings)
        {
            if (row == null || !ValidOutputName(row.OutputName))
                throw new ArgumentException("Enter a VMC output name of up to 128 UTF-8 bytes.");
            if (string.IsNullOrWhiteSpace(row.ParameterId) || row.ParameterId != row.ParameterId.Trim() ||
                row.ParameterId.Length > 256 || row.ParameterId.Any(char.IsControl))
                throw new ArgumentException("Invalid target parameter ID.");
            if (!targets.Add(row.ParameterId)) throw new ArgumentException("Duplicate target parameter: " + row.ParameterId);
            if (!double.IsFinite(row.Scale) || !double.IsFinite(row.Offset))
                throw new ArgumentException("Scale and offset must be finite numbers.");
        }
        return Array.AsReadOnly(mappings.ToArray());
    }

    private static string NewRevision() => Guid.NewGuid().ToString("N");
}
