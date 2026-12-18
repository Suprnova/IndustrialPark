using System;
using System.Text;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class AssetIDGenerator : OwnerFocusForm
    {
        public AssetIDGenerator()
        {
            InitializeComponent();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
                return;
            if (e.CloseReason == CloseReason.FormOwnerClosing)
                return;

            e.Cancel = true;
            Hide();
        }

        internal static string FormatAssetIds(string[] lines)
        {
            if (lines == null || lines.Length == 0)
                return string.Empty;

            var builder = new StringBuilder(lines.Length * 10);
            foreach (string s in lines)
            {
                builder.Append(BKDRHash.Calculate(s ?? "").ToString("X8"));
                builder.Append("\r\n");
            }

            return builder.ToString();
        }

        private void richTextBox1_TextChanged(object sender, EventArgs e)
        {
            richTextBox2.Text = FormatAssetIds(richTextBox1.Lines);
        }
    }
}
