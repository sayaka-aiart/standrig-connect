using System.Net;

namespace StandRig.Connect.Desktop;

internal sealed partial class MainWindow
{
    private readonly object faceInputGate = new();
    private PerfectSyncReceiver? perfectSyncReceiver;
    private long perfectSyncGeneration;
    private bool useStandardExpressions;
    private readonly VmcMappingStore vmcMappings;
    private static string VmcMappingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StandRigConnect", "vmc-mappings.json");
    private string[] GetVmcOutputNames() => Volatile.Read(ref perfectSyncReceiver)?.GetVmcOutputNames() ?? [];

    private Control CreatePerfectSyncControls()
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, MaximumSize = new Size(520, 0)
        };
        var source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 252 };
        source.Items.AddRange(new object[] { "iFacialMocap（iPhoneから直接）", "VBridger（VMC）" });
        source.SelectedIndex = 0;
        var phone = new TextBox { Width = 160, PlaceholderText = "192.168.1.25", AccessibleName = "iPhoneのIPv4" };
        var port = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = PerfectSyncReceiver.DefaultVmcPort, Width = 100, AccessibleName = "VMC受信ポート" };
        var endpoint = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var addressLabel = new Label { AutoSize = true };
        endpoint.Controls.AddRange(new Control[] { addressLabel, phone, port });
        var start = new Button { Text = "受信開始", AutoSize = true };
        var stop = new Button { Text = "受信停止", AutoSize = true, Enabled = false };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange(new Control[] { start, stop });
        var fallback = new CheckBox { Text = "ARKitモデルでも標準の目・眉・口を併用", AutoSize = true };
        fallback.CheckedChanged += (_, _) => Volatile.Write(ref useStandardExpressions, fallback.Checked);
        var status = new Label { AutoSize = true, Text = "停止中", MaximumSize = new Size(510, 0) };
        var help = new Label { AutoSize = true, MaximumSize = new Size(510, 0) };
        var editMappings = new Button { Text = "VMC出力の割り当て…", AutoSize = true };
        editMappings.Click += (_, _) => EditVmcMappings();
        var modelHelp = new Label {
            AutoSize = true, MaximumSize = new Size(510, 0),
            Text = "受信中はカメラのトラッキング入力に代わります。配信タブでトラッキング入力を有効にしてください。"
        };

        void UpdateSource()
        {
            bool direct = source.SelectedIndex == 0;
            phone.Visible = direct;
            port.Visible = !direct;
            editMappings.Visible = !direct;
            addressLabel.Text = direct ? "iPhoneのIPv4" : "VMC受信ポート";
            help.Text = direct
                ? "PCとiPhoneを同じネットワークに接続し、iFacialMocapを開いた状態で受信を開始します。"
                : "VBridgerでVMC出力を有効にし、送信先を 127.0.0.1 と上記ポートに設定します。独自の出力名は「VMC出力の割り当て」で設定できます。";
        }

        void SetRunning(bool running)
        {
            start.Enabled = source.Enabled = phone.Enabled = port.Enabled = !running;
            stop.Enabled = running;
        }

        source.SelectedIndexChanged += (_, _) => UpdateSource();
        start.Click += (_, _) =>
        {
            try
            {
                bool direct = source.SelectedIndex == 0;
                IPAddress? ip = null;
                if (direct && !IPAddress.TryParse(phone.Text.Trim(), out ip))
                    throw new ArgumentException("iPhoneのIPv4アドレスを入力してください。");

                lock (faceInputGate)
                {
                    long generation = ++perfectSyncGeneration;
                    void Publish(PerfectSyncFrame frame)
                    {
                        lock (faceInputGate)
                        {
                            if (perfectSyncReceiver == null || generation != perfectSyncGeneration) return;
                            Volatile.Read(ref Tracking)?.SubmitPerfectSync(frame.Pose, frame.StandardExpressions,
                                frame.Parameters, Volatile.Read(ref useStandardExpressions), frame.VmcOutputs);
                        }
                    }
                    perfectSyncReceiver = direct
                        ? PerfectSyncReceiver.StartIFacialMocap(ip!, Publish)
                        : PerfectSyncReceiver.StartVmc((int)port.Value, Publish);
                    Volatile.Read(ref Tracking)?.ClearInput();
                }
                SetRunning(true);
                status.Text = "最初のフレームを待機中";
            }
            catch (Exception ex) when (ex is ArgumentException or System.Net.Sockets.SocketException)
            {
                status.Text = "受信を開始できません。 " + ex.Message;
            }
        };
        stop.Click += (_, _) =>
        {
            StopPerfectSync();
            SetRunning(false);
            status.Text = "停止中";
        };
        refresh.Tick += (_, _) =>
        {
            var receiver = perfectSyncReceiver;
            if (receiver == null) return;
            status.Text = receiver.Error is string error ? "受信エラー " + error
                : receiver.Receiving ? $"受信中 / ARKit {receiver.ReceivedChannels} / 52項目" +
                    (source.SelectedIndex == 1 ? $" / VMC出力 {receiver.ReceivedVmcOutputs} 件" : "")
                : "データ待機中";
        };
        UpdateSource();
        panel.Controls.AddRange(new Control[] { source, endpoint, help, buttons, editMappings, fallback, status, modelHelp });
        return panel;
    }

    private void StopPerfectSync()
    {
        PerfectSyncReceiver? old;
        lock (faceInputGate)
        {
            old = perfectSyncReceiver;
            if (old == null) return;
            perfectSyncReceiver = null;
            ++perfectSyncGeneration;
            Volatile.Read(ref Tracking)?.ClearInput();
        }
        old.Dispose();
    }
}
