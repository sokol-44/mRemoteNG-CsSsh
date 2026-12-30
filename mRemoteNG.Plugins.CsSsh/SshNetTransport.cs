using Renci.SshNet;
using Renci.SshNet.Common;
using XtermSharp.Net;

namespace mRemoteNG.Plugins.CsSsh;

/// <summary>
/// Minimal SSH.NET transport for Phase 0 real-SSH validation.
/// Password auth only; no agent/key/vault forwarding yet.
/// </summary>
internal sealed class SshNetTransport : ITerminalTransport, IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string _password;
    private readonly object _sendLock = new();
    private SshClient? _client;
    private ShellStream? _shell;
    private CancellationTokenSource? _cts;
    private volatile bool _disposed;

    public SshNetTransport(string host, int port, string username, string password)
    {
        _host = host;
        _port = port;
        _username = username;
        _password = password;
    }

    public event Action<ReadOnlyMemory<byte>>? DataReceived;
    public event Action? Disconnected;

    public void Connect(int cols, int rows)
    {
        _cts = new CancellationTokenSource();
        _client = new SshClient(_host, _port, _username, _password);
        _client.KeepAliveInterval = TimeSpan.FromSeconds(30);
        _client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(15);
        _client.Connect();

        var modes = new Dictionary<TerminalModes, uint>();
        _shell = _client.CreateShellStream("xterm-256color", (uint)Math.Max(2, cols), (uint)Math.Max(2, rows), 0, 0, 1024, modes);
        _shell.DataReceived += OnDataReceived;
        _shell.ErrorOccurred += OnError;
        _shell.Closed += OnClosed;
    }

    public void Send(ReadOnlySpan<byte> userInput)
    {
        if (_disposed || _shell is null || !_shell.CanWrite)
            return;

        byte[] data = userInput.ToArray();
        lock (_sendLock)
        {
            _shell.Write(data, 0, data.Length);
            _shell.Flush();
        }
    }

    public void Resize(int columns, int rows, int widthPixels, int heightPixels)
    {
        if (_disposed || _shell is null)
            return;

        try
        {
            _shell.ChangeWindowSize(
                (uint)Math.Max(2, columns),
                (uint)Math.Max(2, rows),
                (uint)Math.Max(0, widthPixels),
                (uint)Math.Max(0, heightPixels));
        }
        catch
        {
            // best effort
        }
    }

    private void OnDataReceived(object? sender, ShellDataEventArgs e)
    {
        if (_disposed || e.Data is null || e.Data.Length == 0)
            return;
        DataReceived?.Invoke(e.Data);
    }

    private void OnError(object? sender, ExceptionEventArgs e)
    {
        // read loop / disconnect will surface closure
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        Disconnected?.Invoke();
    }

    public void Close()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { _cts?.Cancel(); } catch { }
        try { if (_shell is not null) { _shell.DataReceived -= OnDataReceived; _shell.ErrorOccurred -= OnError; _shell.Closed -= OnClosed; } } catch { }
        try { _shell?.Dispose(); } catch { }
        try { _client?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
    }
}
