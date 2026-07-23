namespace UrlWallpaper;

public sealed class UrlPromptForm : Form
{
    private readonly TextBox _textBox;
    public string ResultUrl => _textBox.Text.Trim();

    public UrlPromptForm(string currentUrl)
    {
        Text = "Set wallpaper URL";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(480, 120);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var label = new Label { Text = "Website URL:", Left = 16, Top = 16, Width = 448 };
        _textBox = new TextBox { Left = 16, Top = 40, Width = 448, Text = currentUrl };

        var okButton = new Button { Text = "Apply", Left = 288, Top = 76, Width = 80, DialogResult = DialogResult.OK };
        var cancelButton = new Button { Text = "Cancel", Left = 384, Top = 76, Width = 80, DialogResult = DialogResult.Cancel };

        AcceptButton = okButton;
        CancelButton = cancelButton;

        Controls.AddRange([label, _textBox, okButton, cancelButton]);
    }
}
