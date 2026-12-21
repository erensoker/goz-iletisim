using System.Drawing;
using System.Windows.Forms;

namespace GozIletisim.UI
{
    /// <summary>Bakıcının OpenAI anahtarını klavyeyle girdiği küçük pencere.</summary>
    public sealed class KeyDialog : Form
    {
        readonly TextBox box = new TextBox();
        public string Key => box.Text.Trim();

        public KeyDialog(bool hasKey)
        {
            // %125/%150 ölçekli ekranlarda yazı büyür ama kutular büyümezdi (metin kesilir, düğmeler üst üste binerdi)
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Yapay zekâ anahtarı";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = MinimizeBox = false;
            TopMost = true;
            Font = new Font("Segoe UI", 12);
            ClientSize = new Size(620, 230);
            var info = new Label
            {
                Text = "OpenAI API anahtarını yapıştırın (sk- ile başlar).\nAnahtar bu bilgisayarda, yalnızca bu Windows kullanıcısının açabileceği şekilde şifreli saklanır." +
                       (hasKey ? "\nŞu an kayıtlı bir anahtar var. Boş bırakıp Kaydet'e basarsanız silinir." : ""),
                Location = new Point(16, 12), Size = new Size(590, 90)
            };
            box.Location = new Point(16, 110); box.Width = 588; box.UseSystemPasswordChar = true;
            var show = new CheckBox { Text = "Anahtarı göster", Location = new Point(16, 145), AutoSize = true };
            show.CheckedChanged += (s, e) => box.UseSystemPasswordChar = !show.Checked;
            var ok = new Button { Text = "Kaydet", DialogResult = DialogResult.OK, Location = new Point(392, 180), Size = new Size(100, 36) };
            var cancel = new Button { Text = "Vazgeç", DialogResult = DialogResult.Cancel, Location = new Point(504, 180), Size = new Size(100, 36) };
            Controls.AddRange(new Control[] { info, box, show, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
        }
    }
}
