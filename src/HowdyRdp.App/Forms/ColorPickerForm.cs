using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// グループやホストの色を選ぶ。おすすめの 24 色 (12 色相 × 2 段) から選ぶか、「その他の色」で好きな色を指定する。
/// 「なし」は、グループなら色なし、ホストならグループの色を使う。
/// </summary>
internal sealed class ColorPickerForm : Form
{
    private readonly Label _current = new() { AutoSize = true, Padding = new Padding(4, 6, 0, 0) };
    private readonly PictureBox _currentSwatch = new() { Size = new Size(24, 24), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 2, 4, 0) };
    private readonly string _noneText;

    public ColorPickerForm(string title, string? current, string noneText)
    {
        Selected = HostColors.Normalize(current);
        _noneText = noneText;
        Ui.SetupDialog(this, title);

        var grid = new TableLayoutPanel { ColumnCount = HostColors.PaletteColumns, AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
        for (var i = 0; i < HostColors.Palette.Count; i++)
        {
            var (name, hex) = HostColors.Palette[i];
            var swatch = new Button
            {
                Size = new Size(36, 28),
                BackColor = Ui.ToColor(hex)!.Value,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(2),
                AccessibleName = name,
            };
            swatch.FlatAppearance.BorderColor = Color.FromArgb(80, 0, 0, 0);
            new ToolTip().SetToolTip(swatch, $"{name} ({hex})");
            swatch.Click += (_, _) => SetSelected(hex);
            grid.Controls.Add(swatch, i % HostColors.PaletteColumns, i / HostColors.PaletteColumns);
        }

        var other = new Button { Text = "その他の色…", AutoSize = true };
        other.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { FullOpen = true, AnyColor = true };
            if (Ui.ToColor(Selected) is { } c)
            {
                dialog.Color = c;
            }

            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                SetSelected(Ui.ToHex(dialog.Color));
            }
        };
        var none = new Button { Text = noneText, AutoSize = true };
        none.Click += (_, _) => SetSelected(null);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        buttons.Controls.Add(other);
        buttons.Controls.Add(none);

        var currentRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        currentRow.Controls.Add(_currentSwatch);
        currentRow.Controls.Add(_current);

        var stack = Ui.Stack();
        stack.Controls.Add(Ui.Caption("おすすめの色"));
        stack.Controls.Add(grid);
        stack.Controls.Add(buttons);
        stack.Controls.Add(Ui.Caption("選んでいる色"));
        stack.Controls.Add(currentRow);
        stack.Controls.Add(Ui.Note("色は、ホスト一覧の行、セッションのタブ、ウィンドウの上の帯、タイトル バー (Windows 11) に出ます。画面の上には重ねません。", 380));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "OK"));

        SetSelected(Selected);
    }

    /// <summary>選んだ色 ("#RRGGBB")。null は「なし」。</summary>
    public string? Selected { get; private set; }

    private void SetSelected(string? hex)
    {
        Selected = HostColors.Normalize(hex);
        _currentSwatch.Image?.Dispose();
        _currentSwatch.Image = Ui.Swatch(Selected, 24);
        _current.Text = Selected is null ? _noneText : $"{HostColors.NameOf(Selected)} ({Selected})";
    }
}
