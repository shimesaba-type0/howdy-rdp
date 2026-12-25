using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HowdyRdp.Core.KeePassXc;

public enum KeePassXcError
{
    /// <summary>KeePassXC が動いていないか、ブラウザー統合がオフ。</summary>
    NotRunning,

    /// <summary>データベースがロックされている (解除しなかった)。</summary>
    Locked,

    /// <summary>関連付けがない、または消された。</summary>
    NotAssociated,

    /// <summary>KeePassXC の画面で断られた。</summary>
    Denied,

    /// <summary>返事がない。</summary>
    Timeout,

    /// <summary>それ以外 (つながりが切れた、返事が読めない)。</summary>
    Other,
}

public sealed class KeePassXcException(KeePassXcError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public KeePassXcError Error { get; } = error;
}

/// <summary>関連付けで決まる ID と鍵。知っていればだれでも使えるので、パスワードと同じように守る。</summary>
public sealed record KeePassXcAssociation(string Id, string Key)
{
    // ログや例外の文に混ざらないように、中身を出さない
    public override string ToString() => nameof(KeePassXcAssociation);
}

/// <summary>KeePassXC から届いたエントリ 1 件。</summary>
public sealed record KeePassXcLogin(string Title, string UserName, string Password, string Group, string Uuid)
{
    // パスワードを文字にしない
    public override string ToString() => $"{Title} ({UserName})";
}

/// <summary>
/// KeePassXC のブラウザー連携のプロトコルで話す (1 つのつながりにつき 1 つ)。
/// https://github.com/keepassxreboot/keepassxc-browser/blob/develop/keepassxc-protocol.md
/// </summary>
public sealed class KeePassXcClient : IDisposable
{
    private const int MaxMessageSize = 4 * 1024 * 1024;

    // KeePassXC が返すエラーの番号 (KeePassXC の BrowserMessageBuilder.h)
    private const int DatabaseNotOpened = 1;
    private const int ActionCancelledOrDenied = 6;
    private const int AssociationFailed = 8;
    private const int NoLoginsFound = 15;

    private readonly Stream _stream;
    private readonly NaClBox _box = new();
    private readonly string _clientId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(NaClBox.NonceSize));
    private readonly List<string> _signals = [];
    private readonly byte[] _chunk = new byte[16 * 1024];
    private byte[] _received = [];
    private byte[] _serverKey = [];

    private KeePassXcClient(Stream stream)
    {
        _stream = stream;
    }

    /// <summary>人が答えるのを待つ画面 (承認、ロックの解除) の返事を待つ時間。</summary>
    public TimeSpan PersonTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>画面を出さない問い合わせの返事を待つ時間。</summary>
    public TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>つながった相手と鍵を交換する。stream は、このあと Client が閉じる。</summary>
    public static async Task<KeePassXcClient> StartAsync(Stream stream, CancellationToken cancellationToken = default, TimeSpan? replyTimeout = null, TimeSpan? personTimeout = null)
    {
        var client = new KeePassXcClient(stream)
        {
            ReplyTimeout = replyTimeout ?? TimeSpan.FromSeconds(10),
            PersonTimeout = personTimeout ?? TimeSpan.FromMinutes(2),
        };
        try
        {
            await client.ExchangeKeysAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>保存してある ID と鍵が、今開いているデータベースで使えるか。</summary>
    /// <exception cref="KeePassXcException">ロック中 (Locked) など。関連付けがないだけなら false。</exception>
    public async Task<bool> TestAssociationAsync(KeePassXcAssociation association, CancellationToken cancellationToken = default)
    {
        try
        {
            await SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = association.Id, ["key"] = association.Key }, ReplyTimeout, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (KeePassXcException ex) when (ex.Error == KeePassXcError.NotAssociated)
        {
            return false;
        }
    }

    /// <summary>関連付けを頼む。KeePassXC に、名前を付けて承認する画面が出る。</summary>
    public async Task<KeePassXcAssociation> AssociateAsync(CancellationToken cancellationToken = default)
    {
        var key = Convert.ToBase64String(new NaClBox().PublicKey);
        var reply = await SendAsync(
            new JsonObject { ["action"] = "associate", ["key"] = Convert.ToBase64String(_box.PublicKey), ["idKey"] = key },
            PersonTimeout,
            cancellationToken).ConfigureAwait(false);
        var id = Text(reply, "id");
        return id.Length > 0
            ? new KeePassXcAssociation(id, key)
            : throw new KeePassXcException(KeePassXcError.Other, "KeePassXC の返事に ID がありません。");
    }

    /// <summary>
    /// URL に当たるエントリを聞く。KeePassXC に確認の画面が出ることがある。1 件もなければ空。
    /// 関連付けは、持っているものをすべて渡す (KeePassXC が、開いているデータベースのものだけを使う)。
    /// </summary>
    /// <exception cref="KeePassXcException">確認の画面で断られた (Denied) など。</exception>
    public async Task<IReadOnlyList<KeePassXcLogin>> GetLoginsAsync(string url, IReadOnlyList<KeePassXcAssociation> associations, CancellationToken cancellationToken = default)
    {
        JsonObject reply;
        try
        {
            reply = await SendAsync(
                new JsonObject
                {
                    ["action"] = "get-logins",
                    ["url"] = url,
                    ["keys"] = new JsonArray(associations.Select(a => (JsonNode?)new JsonObject { ["id"] = a.Id, ["key"] = a.Key }).ToArray()),
                },
                PersonTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (NoLoginsException)
        {
            return [];
        }

        if (reply["entries"] is not JsonArray entries || entries.Count == 0)
        {
            // 当たるエントリがないときはエラーの返事が来る。成功なのに 0 件なのは、確認の画面で断ったとき
            throw new KeePassXcException(KeePassXcError.Denied, "KeePassXC の確認の画面で断られました。");
        }

        return entries.OfType<JsonObject>()
            .Select(e => new KeePassXcLogin(Text(e, "name"), Text(e, "login"), Text(e, "password"), Text(e, "group"), Text(e, "uuid")))
            .ToList();
    }

    /// <summary>ロック中なら、KeePassXC に解除の画面を出してもらう。</summary>
    /// <returns>もう開いているなら true。ロック中なら false (<see cref="WaitUnlockedAsync"/> で待つ)。</returns>
    public async Task<bool> RequestUnlockAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SendAsync(new JsonObject { ["action"] = "get-databasehash" }, ReplyTimeout, cancellationToken, triggerUnlock: true).ConfigureAwait(false);
            return true;
        }
        catch (KeePassXcException ex) when (ex.Error == KeePassXcError.Locked)
        {
            return false;
        }
    }

    /// <summary>解除されるまで待つ。</summary>
    /// <exception cref="KeePassXcException">時間内に解除されなかった (Locked)。</exception>
    public async Task WaitUnlockedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await WaitForSignalAsync("database-unlocked", PersonTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (KeePassXcException ex) when (ex.Error == KeePassXcError.Timeout)
        {
            throw new KeePassXcException(KeePassXcError.Locked, "KeePassXC のロックが解除されませんでした。", ex);
        }
    }

    public void Dispose() => _stream.Dispose();

    private async Task ExchangeKeysAsync(CancellationToken cancellationToken)
    {
        var nonce = RandomNumberGenerator.GetBytes(NaClBox.NonceSize);
        await WriteAsync(
            new JsonObject
            {
                ["action"] = "change-public-keys",
                ["publicKey"] = Convert.ToBase64String(_box.PublicKey),
                ["nonce"] = Convert.ToBase64String(nonce),
                ["clientID"] = _clientId,
            },
            ReplyTimeout,
            cancellationToken).ConfigureAwait(false);
        var reply = await ReadReplyAsync("change-public-keys", ReplyTimeout, cancellationToken).ConfigureAwait(false);
        ThrowIfError(reply);
        _serverKey = Bytes(reply, "publicKey");
        if (_serverKey.Length != NaClBox.KeySize)
        {
            throw Unreadable();
        }
    }

    /// <summary>暗号化して送り、返事を復号する。</summary>
    private async Task<JsonObject> SendAsync(JsonObject message, TimeSpan timeout, CancellationToken cancellationToken, bool triggerUnlock = false)
    {
        var action = Text(message, "action");
        var nonce = RandomNumberGenerator.GetBytes(NaClBox.NonceSize);
        var outer = new JsonObject
        {
            ["action"] = action,
            ["message"] = Convert.ToBase64String(_box.Seal(Encoding.UTF8.GetBytes(message.ToJsonString()), nonce, _serverKey)),
            ["nonce"] = Convert.ToBase64String(nonce),
            ["clientID"] = _clientId,
        };
        if (triggerUnlock)
        {
            outer["triggerUnlock"] = "true";
        }

        await WriteAsync(outer, ReplyTimeout, cancellationToken).ConfigureAwait(false);
        var reply = await ReadReplyAsync(action, timeout, cancellationToken).ConfigureAwait(false);
        ThrowIfError(reply);

        // 返事の nonce は、送った nonce に 1 を足したもの。前の返事の使い回しを受け付けないように確かめる
        Increment(nonce);
        if (!Bytes(reply, "nonce").AsSpan().SequenceEqual(nonce))
        {
            throw Unreadable();
        }

        byte[] plain;
        try
        {
            plain = _box.Open(Bytes(reply, "message"), nonce, _serverKey);
        }
        catch (CryptographicException ex)
        {
            throw Unreadable(ex);
        }

        try
        {
            return JsonNode.Parse(plain) as JsonObject ?? throw Unreadable();
        }
        catch (JsonException)
        {
            // 元の例外には中身の一部が入ることがあるので、つなげない
            throw Unreadable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>書く。KeePassXC が固まっていて読まないと、書き終わらないことがあるので、ここでも待つ時間を決める。</summary>
    private async Task WriteAsync(JsonObject json, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await _stream.WriteAsync(Encoding.UTF8.GetBytes(json.ToJsonString()), limit.Token).ConfigureAwait(false);
            await _stream.FlushAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw NoReply(ex);
        }
        catch (IOException ex)
        {
            throw Disconnected(ex);
        }
    }

    /// <summary>この action の返事を待つ。間に届いた知らせ (ロックした・解除した) は取っておく。</summary>
    private async Task<JsonObject> ReadReplyAsync(string action, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        while (true)
        {
            var message = await ReadMessageAsync(limit.Token, cancellationToken).ConfigureAwait(false);
            var got = Text(message, "action");
            if (got == action)
            {
                return message;
            }

            _signals.Add(got);
        }
    }

    private async Task WaitForSignalAsync(string signal, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        while (!_signals.Remove(signal))
        {
            _signals.Add(Text(await ReadMessageAsync(limit.Token, cancellationToken).ConfigureAwait(false), "action"));
        }

        _signals.Clear();
    }

    /// <summary>JSON を 1 つ読む。区切りなしで続けて届くことも、途中までで届くこともある。</summary>
    private async Task<JsonObject> ReadMessageAsync(CancellationToken limit, CancellationToken callerToken)
    {
        while (true)
        {
            if (TakeMessage() is { } message)
            {
                return message;
            }

            int count;
            try
            {
                count = await _stream.ReadAsync(_chunk, limit).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!callerToken.IsCancellationRequested)
            {
                throw NoReply(ex);
            }
            catch (IOException ex)
            {
                throw Disconnected(ex);
            }

            if (count == 0)
            {
                throw Disconnected();
            }

            if (_received.Length + count > MaxMessageSize)
            {
                throw Unreadable();
            }

            _received = [.. _received, .. _chunk.AsSpan(0, count)];
        }
    }

    private JsonObject? TakeMessage()
    {
        if (_received.Length == 0)
        {
            return null;
        }

        try
        {
            var reader = new Utf8JsonReader(_received, isFinalBlock: false, default);
            if (!JsonDocument.TryParseValue(ref reader, out var document))
            {
                return null;
            }

            using (document)
            {
                _received = _received[(int)reader.BytesConsumed..];
                return document.RootElement.ValueKind == JsonValueKind.Object
                    ? JsonObject.Create(document.RootElement.Clone())!
                    : throw Unreadable();
            }
        }
        catch (JsonException)
        {
            throw Unreadable();
        }
    }

    private static void ThrowIfError(JsonObject reply)
    {
        if (reply["errorCode"] is not { } code)
        {
            return;
        }

        // 番号は文字で届く
        _ = int.TryParse(code.ToString(), out var number);
        Exception error = number switch
        {
            DatabaseNotOpened => new KeePassXcException(KeePassXcError.Locked, "KeePassXC のデータベースがロックされています。"),
            ActionCancelledOrDenied => new KeePassXcException(KeePassXcError.Denied, "KeePassXC の画面で断られました。"),
            AssociationFailed => new KeePassXcException(KeePassXcError.NotAssociated, "KeePassXC との関連付けがありません。"),
            NoLoginsFound => new NoLoginsException(),
            _ => new KeePassXcException(KeePassXcError.Other, $"KeePassXC がエラーを返しました (番号 {number})。"),
        };
        throw error;
    }

    private static void Increment(byte[] nonce)
    {
        for (var i = 0; i < nonce.Length && ++nonce[i] == 0; i++)
        {
        }
    }

    private static string Text(JsonObject json, string name) =>
        json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private static byte[] Bytes(JsonObject json, string name)
    {
        try
        {
            return Convert.FromBase64String(Text(json, name));
        }
        catch (FormatException)
        {
            throw Unreadable();
        }
    }

    private static KeePassXcException NoReply(Exception inner) => new(KeePassXcError.Timeout, "KeePassXC から返事がありません。", inner);

    private static KeePassXcException Disconnected(Exception? inner = null) =>
        new(KeePassXcError.Other, "KeePassXC とのつながりが切れました。", inner);

    private static KeePassXcException Unreadable(Exception? inner = null) =>
        new(KeePassXcError.Other, "KeePassXC の返事を読めませんでした。", inner);

    private sealed class NoLoginsException() : Exception("当たるエントリがありません。");
}
