using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace StandRig.Connect;

public sealed class PerfectSyncReceiver : IDisposable
{
    public const int IFacialMocapPort = IFacialMocapProtocol.Port;
    public const int DefaultVmcPort = 39540;
    private readonly UdpClient socket;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task worker;
    private readonly IPEndPoint? phone;
    private readonly Action<PerfectSyncFrame> publish;
    private string? error;
    private long lastFrame;
    private PerfectSyncFrame? lastInput;
    private int disposed;

    public string? Error => Volatile.Read(ref error);
    public bool Receiving
    {
        get
        {
            long timestamp = Volatile.Read(ref lastFrame);
            return timestamp != 0 && Stopwatch.GetElapsedTime(timestamp).TotalSeconds < .5;
        }
    }
    public int ReceivedChannels => Volatile.Read(ref lastInput)?.Parameters.Count ?? 0;
    public int ReceivedVmcOutputs => Volatile.Read(ref lastInput)?.VmcOutputs?.Count ?? 0;
    public string[] GetVmcOutputNames() => Receiving && Volatile.Read(ref lastInput)?.VmcOutputs is {} outputs
        ? outputs.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];

    private PerfectSyncReceiver(IPAddress address, int port, IPEndPoint? phone, Action<PerfectSyncFrame> publish)
    {
        this.phone = phone;
        this.publish = publish;
        socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            socket.ExclusiveAddressUse = true;
            socket.Client.Bind(new IPEndPoint(address, port));
        }
        catch
        {
            socket.Dispose();
            lifetime.Dispose();
            throw;
        }
        worker = RunAsync(lifetime.Token);
    }

    public static PerfectSyncReceiver StartIFacialMocap(IPAddress address, Action<PerfectSyncFrame> publish)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address) ||
            address.Equals(IPAddress.Any) || address.GetAddressBytes()[0] >= 224)
            throw new ArgumentException("iPhoneのIPv4アドレスを入力してください。");
        return new PerfectSyncReceiver(IPAddress.Any, IFacialMocapPort, new(address, IFacialMocapPort), publish);
    }

    public static PerfectSyncReceiver StartVmc(int port, Action<PerfectSyncFrame> publish) =>
        new(IPAddress.Loopback, port, null, publish);

    public int LocalPort => ((IPEndPoint)socket.Client.LocalEndPoint!).Port;

    private async Task RunAsync(CancellationToken cancellation)
    {
        var retry = phone == null ? Task.CompletedTask : RequestPhoneAsync(phone, cancellation);
        var vmc = new VmcFaceProtocol();
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                UdpReceiveResult datagram;
                try { datagram = await socket.ReceiveAsync(cancellation).ConfigureAwait(false); }
                catch (SocketException ex) when (phone != null && ex.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows reports a closed phone port as an ICMP error on the receiving socket.
                    continue;
                }
                if (phone != null && !datagram.RemoteEndPoint.Address.Equals(phone.Address)) continue;
                if (datagram.Buffer.Length is 0 or > 32768) continue;
                PerfectSyncFrame? frame = phone != null
                    ? IFacialMocapProtocol.Parse(datagram.Buffer)
                    : vmc.Parse(datagram.Buffer, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
                if (frame == null) continue;
                publish(frame);
                Volatile.Write(ref lastInput, frame);
                Volatile.Write(ref lastFrame, Stopwatch.GetTimestamp());
                Volatile.Write(ref error, null);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            if (!cancellation.IsCancellationRequested) Volatile.Write(ref error, ex.Message);
        }
        finally
        {
            lifetime.Cancel();
            await retry.ConfigureAwait(false);
        }
    }

    private async Task RequestPhoneAsync(IPEndPoint destination, CancellationToken cancellation)
    {
        byte[] request = IFacialMocapProtocol.StartRequest.ToArray();
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                if (Receiving) continue;
                try { await socket.SendAsync(request, destination, cancellation).ConfigureAwait(false); }
                catch (SocketException ex) { Volatile.Write(ref error, ex.Message); }
            }
            while (await timer.WaitForNextTickAsync(cancellation).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        socket.Dispose();
        _ = worker.ContinueWith(static (_, state) => ((CancellationTokenSource)state!).Dispose(), lifetime,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
