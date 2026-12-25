using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.KeePassXc;

/// <summary>KeePassXC の画面で、人が何をするのを待っているか。</summary>
public enum KeePassXcWait
{
    /// <summary>データベースのロックの解除。</summary>
    Unlock,

    /// <summary>はじめての関連付けの承認。</summary>
    Associate,

    /// <summary>エントリを渡してよいかの確認 (KeePassXC で記憶していれば出ない)。</summary>
    Allow,
}

/// <summary>複数のエントリから選んだもの。Remember なら、このホストでは次から聞かない。</summary>
public sealed record KeePassXcChoice(KeePassXcLogin Login, bool Remember);

/// <summary>KeePassXC から取り出すときに、画面に出すこと。Core は画面を持たないので、画面側がこれを実装する。</summary>
public interface IKeePassXcPrompts
{
    /// <summary>KeePassXC の画面を待っていることを知らせる。返したものを Dispose すると消える。cancel は「やめる」を押したときに呼ぶ。</summary>
    IDisposable ShowWaiting(HostEntry host, KeePassXcWait wait, Action cancel);

    /// <summary>複数のエントリから選んでもらう。やめたら null。</summary>
    KeePassXcChoice? Choose(HostEntry host, IReadOnlyList<KeePassXcLogin> logins);
}

/// <summary>KeePassXC との関連付けの保存先。データベースごとに 1 つずつ、複数持てる。</summary>
public interface IKeePassXcLinks
{
    /// <summary>保存してある関連付け。なければ (この PC では読めないときも) 空。</summary>
    IReadOnlyList<KeePassXcAssociation> Load();

    void Save(IReadOnlyList<KeePassXcAssociation> links);
}
