using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KeePassXcProbe;

/// <summary>KeePassXC と、keepassxc-proxy を通さずに名前付きパイプで直接話す。</summary>
internal sealed class Client : IDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly Box _box = new();
    private readonly string _clientId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
    private readonly List<byte> _buffer = [];
    private byte[] _server = [];

    public List<string> Signals { get; } = [];

    private Client(NamedPipeClientStream pipe) => _pipe = pipe;

    public string TransportKey => Convert.ToBase64String(_box.PublicKey);

    public static async Task<Client> ConnectAsync(string pipeName)
    {
        // Identification: 相手のパイプに、こちらの権限を貸さない
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(5000);
        return new Client(pipe);
    }

    public int ServerProcessId => GetNamedPipeServerProcessId(_pipe.SafePipeHandle, out var id) ? (int)id : -1;

    public string Sddl => _pipe.GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);

    public async Task<JsonObject> HandshakeAsync()
    {
        var nonce = RandomNumberGenerator.GetBytes(24);
        await WriteAsync(new JsonObject
        {
            ["action"] = "change-public-keys", ["publicKey"] = TransportKey, ["nonce"] = Convert.ToBase64String(nonce), ["clientID"] = _clientId,
        });
        var reply = await ReadAsync("change-public-keys", TimeSpan.FromSeconds(10));
        _server = Convert.FromBase64String((string)reply["publicKey"]!);
        return reply;
    }

    public async Task<JsonObject> SendAsync(JsonObject message, bool triggerUnlock = false, int seconds = 60)
    {
        var action = (string)message["action"]!;
        var nonce = RandomNumberGenerator.GetBytes(24);
        var outer = new JsonObject
        {
            ["action"] = action,
            ["message"] = Convert.ToBase64String(_box.Seal(Encoding.UTF8.GetBytes(message.ToJsonString()), nonce, _server)),
            ["nonce"] = Convert.ToBase64String(nonce),
            ["clientID"] = _clientId,
        };
        if (triggerUnlock)
        {
            outer["triggerUnlock"] = "true";
        }

        await WriteAsync(outer);
        var reply = await ReadAsync(action, TimeSpan.FromSeconds(seconds));
        if (reply["message"] is not { } sealedMessage)
        {
            return reply;
        }

        // 返事の nonce は、こちらの nonce に 1 を足したもの
        for (var i = 0; i < nonce.Length && ++nonce[i] == 0; i++)
        {
        }

        var theirs = Convert.FromBase64String((string)reply["nonce"]!);
        if (!theirs.AsSpan().SequenceEqual(nonce))
        {
            throw new InvalidOperationException("nonce が合いません");
        }

        return JsonNode.Parse(_box.Open(Convert.FromBase64String((string)sealedMessage!), nonce, _server))!.AsObject();
    }

    public async Task<bool> WaitSignalAsync(string action, int seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!Signals.Contains(action) && DateTime.UtcNow < until)
        {
            try
            {
                var m = await ReadOneAsync(until - DateTime.UtcNow);
                Signals.Add((string)m["action"]!);
            }
            catch (TimeoutException)
            {
            }
        }

        return Signals.Remove(action);
    }

    private async Task WriteAsync(JsonObject json)
    {
        await _pipe.WriteAsync(Encoding.UTF8.GetBytes(json.ToJsonString()));
        await _pipe.FlushAsync();
    }

    private async Task<JsonObject> ReadAsync(string action, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            var message = await ReadOneAsync(until - DateTime.UtcNow);
            if ((string?)message["action"] == action)
            {
                return message;
            }

            Signals.Add((string?)message["action"] ?? "?");
        }
    }

    // 読みかけの読み取りは、時間切れでも捨てずに次で使う
    private Task<int>? _pending;
    private readonly byte[] _chunk = new byte[65536];

    private async Task<JsonObject> ReadOneAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            if (TryTake() is { } message)
            {
                return message;
            }

            _pending ??= _pipe.ReadAsync(_chunk).AsTask();
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || await Task.WhenAny(_pending, Task.Delay(left)) != _pending)
            {
                throw new TimeoutException("返事がありません");
            }

            var count = await _pending;
            _pending = null;
            if (count == 0)
            {
                throw new EndOfStreamException("KeePassXC がつながりを閉じました");
            }

            _buffer.AddRange(_chunk[..count]);
        }
    }

    private JsonObject? TryTake()
    {
        var bytes = _buffer.ToArray();
        if (bytes.Length == 0)
        {
            return null;
        }

        var reader = new Utf8JsonReader(bytes, isFinalBlock: false, default);
        if (!JsonDocument.TryParseValue(ref reader, out var document))
        {
            return null;
        }

        using (document)
        {
            _buffer.RemoveRange(0, (int)reader.BytesConsumed);
            return JsonNode.Parse(document.RootElement.GetRawText())!.AsObject();
        }
    }

    public void Dispose() => _pipe.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint id);
}
