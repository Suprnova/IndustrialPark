namespace IndustrialPark.MainWindow.Forms
{
    partial class ProgressBar
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            pBar = new System.Windows.Forms.ProgressBar();
            labelLoading = new System.Windows.Forms.Label();
            buttonCancel = new System.Windows.Forms.Button();
            SuspendLayout();
            // 
            // pBar
            // 
            pBar.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            pBar.Location = new System.Drawing.Point(12, 12);
            pBar.Name = "pBar";
            pBar.Size = new System.Drawing.Size(360, 26);
            pBar.TabIndex = 0;
            // 
            // labelLoading
            // 
            labelLoading.AutoEllipsis = true;
            labelLoading.Location = new System.Drawing.Point(12, 44);
            labelLoading.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            labelLoading.Name = "labelLoading";
            labelLoading.Size = new System.Drawing.Size(277, 20);
            labelLoading.TabIndex = 1;
            labelLoading.Text = "Loading";
            // 
            // buttonCancel
            // 
            buttonCancel.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            buttonCancel.Location = new System.Drawing.Point(297, 44);
            buttonCancel.Name = "buttonCancel";
            buttonCancel.Size = new System.Drawing.Size(75, 23);
            buttonCancel.TabIndex = 2;
            buttonCancel.Text = "Cancel";
            buttonCancel.UseVisualStyleBackColor = true;
            buttonCancel.Visible = false;
            buttonCancel.Click += buttonCancel_Click;
            // 
            // ProgressBar
            // 
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Inherit;
            ClientSize = new System.Drawing.Size(384, 79);
            ControlBox = false;
            Controls.Add(buttonCancel);
            Controls.Add(labelLoading);
            Controls.Add(pBar);
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            MaximizeBox = false;
            MinimizeBox = false;
            Name = "ProgressBar";
            ShowIcon = false;
            ShowInTaskbar = false;
            SizeGripStyle = System.Windows.Forms.SizeGripStyle.Hide;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            Text = "Opening Archive";
            ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ProgressBar pBar;
        private System.Windows.Forms.Label labelLoading;
        private System.Windows.Forms.Button buttonCancel;
    }
}