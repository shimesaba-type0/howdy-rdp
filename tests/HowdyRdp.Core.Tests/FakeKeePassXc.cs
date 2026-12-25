using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HowdyRdp.Core.KeePassXc;

namespace HowdyRdp.Core.Tests;

/// <summary>
/// KeePassXC の代わり。本物と同じプロトコルで、メモリの中のストリーム越しに答える
/// (返事の形とエラーの番号は、本物の KeePassXC 2.8.0 と 2.7.12 の返事に合わせてある)。
/// </summary>
internal sealed class FakeKeePassXc
{
    private readonly NaClBox _box = new();
    private readonly SemaphoreSlim _writing = new(1);
    private byte[] _clientKey = [];
    private Stream? _stream;

    public bool Running { get; set; } = true;

    public bool Locked { get; set; }

    /// <summary>関連付けの画面で許可するか。</summary>
    public bool AllowAssociate { get; set; } = true;

    /// <summary>エントリの確認の画面で許可するか。</summary>
    public bool AllowAccess { get; set; } = true;

    /// <summary>エントリの確認の画面で、人が答えるまで待たせる。null なら待たせない。</summary>
    public Task? AnswerAfter { get; set; }

    /// <summary>返事の nonce を違うものにする。</summary>
    public bool WrongNonce { get; set; }

    /// <summary>承認した関連付け (ID → 鍵)。</summary>
    public Dictionary<string, string> Links { get; } = [];

    /// <summary>URL (ポートなし) → エントリ。</summary>
    public Dictionary<string, List<KeePassXcLogin>> Entries { get; } = [];

    /// <summary>届いた問い合わせ (action と URL)。</summary>
    public List<string> Requests { get; } = [];

    public void Add(string url, string user, string password, string title = "entry", string uuid = "")
    {
        if (!Entries.TryGetValue(url, out var list))
        {
            Entries[url] = list = [];
        }

        list.Add(new KeePassXcLogin(title, user, password, "Root", uuid.Length > 0 ? uuid : Guid.NewGuid().ToString("N")));
    }

    /// <summary>つなぐ (<see cref="Credentials.KeePassXcCredentialSource"/> に渡す)。</summary>
    public Task<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        if (!Running)
        {
            throw new KeePassXcException(KeePassXcError.NotRunning, "つながりません。");
        }

        var toServer = new Pipe();
        var toClient = new Pipe();
        _stream = new Duplex(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        _ = Task.Run(() => ServeAsync(_stream), CancellationToken.None);
        return Task.FromResult<Stream>(new Duplex(toClient.Reader.AsStream(), toServer.Writer.AsStream()));
    }

    /// <summary>使う人がロックを解除した。</summary>
    public Task UnlockAsync()
    {
        Locked = false;
        return WriteAsync(_stream!, new JsonObject { ["action"] = "database-unlocked" }.ToJsonString());
    }

    private async Task ServeAsync(Stream stream)
    {
        var received = new List<byte>();
        var chunk = new byte[4096];
        try
        {
            while (true)
            {
                var count = await stream.ReadAsync(chunk);
                if (count == 0)
                {
                    return;
                }

                received.AddRange(chunk.AsSpan(0, count));
                while (Take(received) is { } request)
                {
                    await WriteAsync(stream, (await ReplyAsync(request)).ToJsonString());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // 相手が閉じた
        }
    }

    private static JsonObject? Take(List<byte> received)
    {
        if (received.Count == 0)
        {
            return null;
        }

        var reader = new Utf8JsonReader(received.ToArray(), isFinalBlock: false, default);
        if (!JsonDocument.TryParseValue(ref reader, out var document))
        {
            return null;
        }

        received.RemoveRange(0, (int)reader.BytesConsumed);
        return JsonObject.Create(document.RootElement.Clone());
    }

    private async Task WriteAsync(Stream stream, string text)
    {
        await _writing.WaitAsync();
        try
        {
            // 途中までで届くことがあるので、2 つに分けて送る
            var bytes = Encoding.UTF8.GetBytes(text);
            await stream.WriteAsync(bytes.AsMemory(0, bytes.Length / 2));
            await stream.FlushAsync();
            await stream.WriteAsync(bytes.AsMemory(bytes.Length / 2));
            await stream.FlushAsync();
        }
        finally
        {
            _writing.Release();
        }
    }

    private async Task<JsonObject> ReplyAsync(JsonObject request)
    {
        var action = (string)request["action"]!;
        var nonce = Convert.FromBase64String((string)request["nonce"]!);
        if (action == "change-public-keys")
        {
            _clientKey = Convert.FromBase64String((string)request["publicKey"]!);
            Requests.Add(action);
            Increment(nonce);
            return new JsonObject
            {
                ["action"] = action, ["publicKey"] = Convert.ToBase64String(_box.PublicKey), ["nonce"] = Convert.ToBase64String(nonce), ["success"] = "true", ["version"] = "2.8.0",
            };
        }

        var inner = (JsonObject)JsonNode.Parse(_box.Open(Convert.FromBase64String((string)request["message"]!), nonce, _clientKey))!;
        Requests.Add((action + " " + (string?)inner["url"] + ((string?)request["triggerUnlock"] == "true" ? "unlock" : "")).Trim());
        if (Locked)
        {
            return Error(action, 1, "Database not opened");
        }

        var reply = new JsonObject { ["success"] = "true", ["version"] = "2.8.0" };
        switch (action)
        {
            case "get-databasehash":
                reply["hash"] = "hash";
                break;
            case "test-associate":
                if (!Links.TryGetValue((string)inner["id"]!, out var known) || known != (string)inner["key"]!)
                {
                    return Error(action, 8, "KeePassXC association failed, try again");
                }

                reply["id"] = (string)inner["id"]!;
                break;
            case "associate":
                if (!AllowAssociate)
                {
                    return Error(action, 6, "Action cancelled or denied");
                }

                var id = $"howdy-rdp-{Links.Count + 1}";
                Links[id] = (string)inner["idKey"]!;
                reply["id"] = id;
                break;
            case "get-logins":
                if (!inner["keys"]!.AsArray().Any(k => Links.TryGetValue((string)k!["id"]!, out var key) && key == (string)k["key"]!))
                {
                    return Error(action, 8, "KeePassXC association failed, try again");
                }

                var url = (string)inner["url"]!;
                if (!Entries.TryGetValue(url[..url.LastIndexOf(':')], out var found))
                {
                    return Error(action, 15, "No logins found");
                }

                if (AnswerAfter is { } answer)
                {
                    await answer;
                }

                reply["count"] = AllowAccess ? found.Count.ToString(CultureInfo.InvariantCulture) : "0";
                reply["entries"] = new JsonArray(AllowAccess
                    ? found.Select(e => (JsonNode?)new JsonObject { ["name"] = e.Title, ["login"] = e.UserName, ["password"] = e.Password, ["group"] = e.Group, ["uuid"] = e.Uuid }).ToArray()
                    : []);
                break;
            default:
                return Error(action, 12, "Incorrect action");
        }

        Increment(nonce);
        reply["nonce"] = Convert.ToBase64String(nonce);
        var message = Convert.ToBase64String(_box.Seal(Encoding.UTF8.GetBytes(reply.ToJsonString()), nonce, _clientKey));
        if (WrongNonce)
        {
            Increment(nonce);
        }

        return new JsonObject { ["action"] = action, ["message"] = message, ["nonce"] = Convert.ToBase64String(nonce) };
    }

    private static JsonObject Error(string action, int code, string text) =>
        new() { ["action"] = action, ["errorCode"] = code.ToString(CultureInfo.InvariantCulture), ["error"] = text };

    private static void Increment(byte[] nonce)
    {
        for (var i = 0; i < nonce.Length && ++nonce[i] == 0; i++)
        {
        }
    }

    /// <summary>読むほうと書くほうを 1 本にまとめる。</summary>
    private sealed class Duplex(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => write.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => write.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => read.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => write.WriteAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                read.Dispose();
                write.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>関連付けをメモリに置く。</summary>
internal sealed class FakeLinks : IKeePassXcLinks
{
    public IReadOnlyList<KeePassXcAssociation> Saved { get; set; } = [];

    public IReadOnlyList<KeePassXcAssociation> Load() => Saved;

    public void Save(IReadOnlyList<KeePassXcAssociation> links) => Saved = links;
}
