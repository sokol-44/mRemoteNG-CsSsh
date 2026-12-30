using System.Runtime.Versioning;
using mRemoteNG.Connection.Protocol;
using XtermSharp.Net;
using XtermSharp.Net.Bridge;
using XtermSharp.Net.WinForms.Controls;

namespace mRemoteNG.Plugins.CsSsh;

/// <summary>
/// Phase 0 prototype protocol: hosts a native WinForms TerminalControl (XtermSharp.Net.WinForms)
/// inside an mRemoteNG connection tab. Uses SSH.NET when connection info is available;
/// falls back to local echo transport.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CsSshTerminalProtocol : ProtocolBase
{
    private TerminalBridge? _bridge;
    private ITerminalTransport? _transport;
    private SshNetTransport? _sshTransport;
    private EchoTransport? _echoTransport;
    private TerminalControl? _terminal;
    private bool _cleanedUp;

    public override bool Initialize()
    {
        PluginDependencyResolver.Log($"[host] Initialize thread={Environment.CurrentManagedThreadId} syncCtx={System.Threading.SynchronizationContext.Current?.GetType().FullName ?? "<null>"}");

        _bridge = new TerminalBridge();
        _terminal = new TerminalControl(_bridge)
        {
            Dock = DockStyle.Fill
        };

        Control = _terminal;
        base.Initialize();
        return true;
    }

    public override bool Connect()
    {
        if (_bridge is null)
            return false;

        try
        {
            var info = InterfaceControl?.Info;
            string host = (info?.Hostname ?? string.Empty).Trim();
            int port = info?.Port > 0 ? info.Port : 22;
            string user = (info?.Username ?? string.Empty).Trim();
            string pass = info?.Password ?? string.Empty;

            // Convenience: allow user@host in Hostname field.
            if (string.IsNullOrWhiteSpace(user))
            {
                int at = host.IndexOf('@');
                if (at > 0 && at < host.Length - 1)
                {
                    user = host[..at];
                    host = host[(at + 1)..];
                }
            }

            if (!string.IsNullOrWhiteSpace(host))
            {
                var ssh = new SshNetTransport(host, port, user, pass);
                _sshTransport = ssh;
                _transport = ssh;
                _bridge.Attach(ssh);

                // Connect SSH in background to avoid blocking UI; report errors to terminal.
                _ = Task.Run(() =>
                {
                    try
                    {
                        int cols;
                        int rows;
                        lock (_bridge.AcquireLock())
                        {
                            cols = _bridge.Terminal.Cols;
                            rows = _bridge.Terminal.Rows;
                        }

                        ssh.Connect(cols, rows);
                    }
                    catch (Exception ex)
                    {
                        try
                        {
                            // Surface error in terminal as plain text via a fake feed by disposing and showing message.
                            System.Windows.Forms.MessageBox.Show(
                                _terminal,
                                $"SSH connect failed: {ex.Message}",
                                "CsSsh Phase 0",
                                System.Windows.Forms.MessageBoxButtons.OK,
                                System.Windows.Forms.MessageBoxIcon.Error);
                        }
                        catch { }
                    }
                });
            }
            else
            {
                var echo = new EchoTransport();
                _echoTransport = echo;
                _transport = echo;
                _bridge.Attach(echo);
                echo.Start();
            }
        }
        catch (Exception ex)
        {
            try
            {
                System.Windows.Forms.MessageBox.Show(
                    _terminal,
                    $"CsSsh prototype connect error: {ex.Message}",
                    "CsSsh Phase 0",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Error);
            }
            catch { }
            return false;
        }

        // Initial focus: tab may not be fully active at Connect() time.
        RequestTerminalFocus("Connect");
        try { _terminal?.BeginInvoke((Action)(() => RequestTerminalFocus("Connect.BeginInvoke"))); } catch { }
        PluginDependencyResolver.Log($"[host] Connect thread={Environment.CurrentManagedThreadId} syncCtx={System.Threading.SynchronizationContext.Current?.GetType().FullName ?? "<null>"}");
        PluginDependencyResolver.DumpSummary("after Connect");
        return true;
    }

    public override void Focus()
    {
        base.Focus();
        RequestTerminalFocus("Protocol.Focus");
    }

    private void RequestTerminalFocus(string reason)
    {
        try
        {
            if (_terminal is null || _terminal.IsDisposed)
                return;
            PluginDependencyResolver.Log($"[focus] request reason={reason} canFocus={_terminal.CanFocus} focused={_terminal.Focused}");
            if (_terminal.CanFocus)
                _terminal.Focus();
        }
        catch
        {
            // best effort
        }
    }

    public override void Close()
    {
        PluginDependencyResolver.Log($"[host] Close thread={Environment.CurrentManagedThreadId} syncCtx={System.Threading.SynchronizationContext.Current?.GetType().FullName ?? "<null>"}");
        Cleanup();
        base.Close();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
            return;
        _cleanedUp = true;
        PluginDependencyResolver.Log("[host] Cleanup begin");

        try { _sshTransport?.Close(); } catch { }
        try { _echoTransport?.Close(); } catch { }
        try { _bridge?.Dispose(); } catch { }
        try { _terminal?.Dispose(); } catch { }

        _terminal = null;
        _transport = null;
        _sshTransport = null;
        _echoTransport = null;
        _bridge = null;
    }
}
