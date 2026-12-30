using XtermSharp.Net;

namespace mRemoteNG.Plugins.CsSsh;

/// <summary>
/// Minimal local echo transport for Phase 0 host/dependency validation (no SSH).
/// Implements the XtermSharp.Net 0.2.31 ITerminalTransport contract.
/// </summary>
internal sealed class EchoTransport : ITerminalTransport
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private volatile bool _running;

    public event Action<ReadOnlyMemory<byte>>? DataReceived;
    public event Action? Disconnected;

    public void Start()
    {
        _running = true;
        Feed("\r\n[mRemoteNG CsSsh Phase 0 prototype]\r\nType here (local echo, no SSH).\r\n\r\n");
    }

    public void Send(ReadOnlySpan<byte> userInput)
    {
        if (!_running || userInput.IsEmpty)
            return;

        byte[] bytes = userInput.ToArray();
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r')
            {
                byte[] expanded = new byte[bytes.Length + 1];
                Array.Copy(bytes, 0, expanded, 0, i + 1);
                expanded[i + 1] = (byte)'\n';
                Array.Copy(bytes, i + 1, expanded, i + 2, bytes.Length - i - 1);
                bytes = expanded;
                i++;
            }
        }

        Feed(bytes);
    }

    public void Resize(int columns, int rows, int widthPixels, int heightPixels)
    {
        // no-op (local echo)
    }

    public void Close()
    {
        if (!_running)
            return;
        _running = false;
        Disconnected?.Invoke();
    }

    public void Feed(string text) => Feed(System.Text.Encoding.UTF8.GetBytes(text));

    private void Feed(byte[] bytes)
    {
        if (_ui != null)
            _ui.Post(_ => DataReceived?.Invoke(bytes), null);
        else
            DataReceived?.Invoke(bytes);
    }
}
