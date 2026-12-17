using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalTextEditor : InternalEditor
    {
        private bool suppressTextChanged;

        public InternalTextEditor(AssetTEXT asset, ArchiveEditor archive)
            : this(ResolveAssetHost(asset, archive), archive)
        {
        }

        public InternalTextEditor(AssetHost assetHost, ArchiveEditor archive) : base(assetHost, archive)
        {
            if (this.assetHost.EvilHopAsset is not TextAsset && this.asset is not AssetTEXT)
                throw new ArgumentException("InternalTextEditor requires a TextAsset or AssetTEXT host.", nameof(assetHost));

            InitializeComponent();
            SetTextBoxValue(GetText());

            if (!EnableAssetToolButtons)
            {
                buttonFindCallers.Visible = false;
                buttonHelp.Visible = false;
                tableLayoutPanel1.RowCount = 1;
            }
        }

        internal string GetText()
        {
            if (assetHost?.EvilHopAsset is TextAsset evilText)
                return evilText.Text ?? string.Empty;

            if (base.asset is AssetTEXT legacyText)
                return legacyText.Text ?? string.Empty;

            return string.Empty;
        }

        internal void ApplyTextEdit(string newText)
        {
            newText ??= string.Empty;

            if (assetHost?.EvilHopAsset is TextAsset evilText)
            {
                if (evilText.Text == newText)
                    return;

                evilText.Text = newText;
                suppressTextChanged = true;
                try
                {
                    assetHost.NotifyAssetChanged(true);
                }
                finally
                {
                    suppressTextChanged = false;
                }
                return;
            }

            if (base.asset is AssetTEXT legacyText)
            {
                if (legacyText.Text == newText)
                    return;

                legacyText.Text = newText;
                suppressTextChanged = true;
                try
                {
                    legacyText.InvokePropertyChanged(true);
                }
                finally
                {
                    suppressTextChanged = false;
                }
            }
        }

        internal string EditorText => richTextBoxAssetText.Text;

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
                string targetText = GetText();
                if (richTextBoxAssetText.Text != targetText)
                    SetTextBoxValue(targetText);
            }

            richTextBoxAssetText.Refresh();
        }

        protected override void OnAssetReplaced()
        {
            SetTextBoxValue(GetText());
        }

        private void richTextBoxAssetText_TextChanged(object sender, EventArgs e)
        {
            if (suppressTextChanged)
                return;

            ApplyTextEdit(richTextBoxAssetText.Text);
        }
    }
}
