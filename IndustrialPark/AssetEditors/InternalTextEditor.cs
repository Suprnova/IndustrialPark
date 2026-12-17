using IndustrialPark.Assets;
using System;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalTextEditor : InternalEditor
    {
        private bool suppressTextChanged;

        public InternalTextEditor(AssetTEXT asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            SetTextBoxValue(this.asset.Text);

            if (!EnableAssetToolButtons)
            {
                buttonFindCallers.Visible = false;
                buttonHelp.Visible = false;
                tableLayoutPanel1.RowCount = 1;
            }
        }

        private void SetTextBoxValue(string value)
        {
            suppressTextChanged = true;
            try
            {
                richTextBoxAssetText.Text = value ?? string.Empty;
            }
            finally
            {
                suppressTextChanged = false;
            }
        }

        public override void RefreshPropertyGrid()
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;
                Invoke(RefreshPropertyGrid);
                return;
            }

            if (!suppressTextChanged)
            {
                string targetText = asset.Text ?? string.Empty;
                if (richTextBoxAssetText.Text != targetText)
                    SetTextBoxValue(targetText);
            }

            richTextBoxAssetText.Refresh();
        }

        private new AssetTEXT asset => (AssetTEXT)base.asset;

        protected override void OnAssetReplaced()
        {
            SetTextBoxValue(asset.Text);
        }

        private void richTextBoxAssetText_TextChanged(object sender, EventArgs e)
        {
            if (suppressTextChanged)
                return;

            string newText = richTextBoxAssetText.Text;
            if (asset.Text == newText)
                return;

            asset.Text = newText;
            suppressTextChanged = true;
            try
            {
                asset.InvokePropertyChanged(true);
            }
            finally
            {
                suppressTextChanged = false;
            }
        }
    }
}
