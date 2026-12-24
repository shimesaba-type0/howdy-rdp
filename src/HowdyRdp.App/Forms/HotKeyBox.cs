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
        var key = new HotKey(keyData.HasFlag(Keys.Control), keyData.HasFlag(Keys.Alt), keyData.HasFlag(Keys.Shift), (int)(keyData & Keys.KeyCode));
        if (key.IsValid)
        {
            Value = key;
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }
}
