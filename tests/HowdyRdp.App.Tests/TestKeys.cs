using HowdyRdp.Core.Tests;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.App.Tests;

/// <summary>Windows Hello の代わりの鍵。Hello の画面が出るところで、画面の様子を見たり、キャンセルしたりできる。</summary>
internal sealed class TestKeys : IVaultKeyProvider
{
    private readonly FakeKeyProvider _keys = new();

    /// <summary>Hello の画面が出るはずのときに呼ぶ。</summary>
    public Action? Asked { get; set; }

    /// <summary>Hello の画面が出るはずだった回数。</summary>
    public int AskedCount { get; private set; }

    /// <summary>次の 1 回を、使う人がキャンセルしたことにする。</summary>
    public void CancelNext() => _keys.CancelNext = true;

    public Task<VaultKeyStatus> GetStatusAsync() => _keys.GetStatusAsync();

    public Task CreateAsync() => _keys.CreateAsync();

    public Task<byte[]> SignAsync(byte[] data)
    {
        AskedCount++;
        Asked?.Invoke();
        return _keys.SignAsync(data);
    }

    public Task DeleteAsync() => _keys.DeleteAsync();
}
