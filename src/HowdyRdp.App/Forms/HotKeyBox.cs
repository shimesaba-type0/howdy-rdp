using System.Runtime.InteropServices;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>押したキーの組み合わせを、そのまま入れる欄。使えない組み合わせは入らない。</summary>
internal sealed class HotKeyBox : TextBox
{
    private HotKey _value = HotKey.TryParse(HotKey.DefaultText, out var key) ? key : throw new InvalidOperationException();

    public HotKeyBox()
    {
        ReadOnly = true;
        BackColor = SystemColors.Window;
        Text = _value.ToString();
        ShortcutsEnabled = false;
    }

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public HotKey Value
    {
        get => _value;
        set
        {
            _value = value;
            Text = value.ToString();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = new HotKey(IsWinDown(), keyData.HasFlag(Keys.Control), keyData.HasFlag(Keys.Alt), keyData.HasFlag(Keys.Shift), (int)(keyData & Keys.KeyCode));
        if (key.IsValid)
        {
            Value = key;
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Win キーを押しているか (WinForms の修飾キーには入っていないので、自分で見る)。</summary>
    private static bool IsWinDown() => GetKeyState((int)Keys.LWin) < 0 || GetKeyState((int)Keys.RWin) < 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetKeyState(int nVirtKey);
}
