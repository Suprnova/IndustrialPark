using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class AboutBox : OwnerFocusForm
    {
        private static Color DarkModeLinkColor => Color.FromArgb(100, 180, 255);

        public const string WikiLink = "https://www.heavyironmodding.org/wiki/";
        private const string DiscordLink = "https://discord.gg/9eAE6UB";
        private const string SourceLink = "https://github.com/igorseabra4/IndustrialPark";
        private const string IssuesLink = "https://github.com/igorseabra4/IndustrialPark/issues";

        public AboutBox()
        {
            InitializeComponent();

            welcomeLayout.Controls.Add(CreateLinkLabel("Wiki - Use Guide and Modding Information", WikiLink), 0, 3);
            welcomeLayout.Controls.Add(CreateLinkLabel("Discord Server", DiscordLink), 0, 4);
            welcomeLayout.Controls.Add(CreateLinkLabel("Source on GitHub", SourceLink), 0, 5);
            welcomeLayout.Controls.Add(CreateLinkLabel("Report Issues and Feature Requests", IssuesLink), 0, 6);

            labelProductName.Text = $"Industrial Park {new IPversion().version}";
            if (!string.IsNullOrWhiteSpace(ArchiveEditors.ArchiveEditor.IconPackTitle))
                aboutText.Text += "\r\nAsset Icon Pack: " + ArchiveEditors.ArchiveEditor.IconPackTitle;

        }

        private bool _isUpdatingCheckState;

        public bool ShowOnStartup => checkShowOnStartup.Checked;

        internal static void RunProgrammaticCheckUpdate(ref bool isUpdatingFlag, Action updateAction)
        {
            isUpdatingFlag = true;
            try
            {
                updateAction();
            }
            finally
            {
                isUpdatingFlag = false;
            }
        }

        internal static bool TryForwardCheckForUpdatesChanged(
            bool isUpdatingCheckState,
            bool isMainFormLive,
            bool isChecked,
            Action<bool> setCheckForUpdates)
        {
            if (isUpdatingCheckState || !isMainFormLive)
                return false;

            setCheckForUpdates?.Invoke(isChecked);
            return true;
        }

        internal static bool TryForwardViewControlsClick(
            bool isMainFormLive,
            Action<KeyboardAction> handleAction)
        {
            if (!isMainFormLive)
                return false;

            handleAction?.Invoke(KeyboardAction.ViewControls);
            return true;
        }

        internal void SetCheckForUpdatesOnStartup(bool value)
        {
            if (IsDisposed || Disposing || checkForUpdatesOnStartup.Checked == value)
                return;

            RunProgrammaticCheckUpdate(ref _isUpdatingCheckState, () => checkForUpdatesOnStartup.Checked = value);
        }

        public void ApplySettings(IPSettings settings)
        {
            if (settings == null || IsDisposed || Disposing)
                return;

            RunProgrammaticCheckUpdate(ref _isUpdatingCheckState, () =>
            {
                checkShowOnStartup.Checked = settings.ShowAboutOnStartup;
                checkForUpdatesOnStartup.Checked = settings.CheckForUpdatesOnStartup;
            });
        }

        protected override bool HideOnUserClose => true;

        private LinkLabel CreateLinkLabel(string text, string url)
        {
            var result = new LinkLabel
            {
                Text = text,
                Tag = url,
                AutoSize = true
            };
            if (Program.IsDarkMode)
                result.LinkColor = DarkModeLinkColor;
            result.LinkClicked += LinkLabel_LinkClicked;
            return result;
        }

        private void LinkLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            TryOpenLink((sender as LinkLabel)?.Tag as string, this);
        }

        internal static bool TryOpenLink(string url, IWin32Window owner, Action<string> openUrl = null)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            Action<string> launch = openUrl ?? (targetUrl =>
            {
                using (Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true })) { }
            });

            return MainForm.TryRunOsAction(
                () => launch(url),
                ex => MessageBox.Show(
                    ModalOwnerResolver.Resolve(owner),
                    $"Failed to open link:\n{ex.Message}",
                    "Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error));
        }

        private void buttonClose_Click(object sender, EventArgs e)
        {
            Hide();
        }

        private void checkForUpdatesOnStartup_CheckedChanged(object sender, EventArgs e)
        {
            bool isLive = LiveFormGuard.TryGetLiveMainForm(out var mainForm);
            TryForwardCheckForUpdatesChanged(
                _isUpdatingCheckState,
                isLive,
                checkForUpdatesOnStartup.Checked,
                value => mainForm.SetCheckForUpdatesOnStartup(value));
        }

        private void buttonViewControls_Click(object sender, EventArgs e)
        {
            bool isLive = LiveFormGuard.TryGetLiveMainForm(out var mainForm);
            TryForwardViewControlsClick(isLive, action => mainForm.HandleAction(action));
        }
    }
}