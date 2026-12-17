using SharpDX;
using System;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class ViewConfig : OwnerFocusForm
    {
        public static bool ProgramIsUpdatingValues { get; set; } = true;
        private volatile bool _invalidCameraValues = false;
        private readonly System.Windows.Forms.Timer _updateTimer;

        /*
            ------------
            Constructors
            ------------
        */

        // Default value assignments moved to Program.renderer.

        public ViewConfig()
        {
            InitializeComponent();
            components ??= new System.ComponentModel.Container();
            _updateTimer = new System.Windows.Forms.Timer(components) { Interval = 33 };
            _updateTimer.Tick += UpdateTimer_Tick;

            if (Program.Renderer?.Camera != null)
                Program.Renderer.Camera.CameraChangedEvent += CameraChanged;

            NumericIntervalRotation.Maximum = decimal.MaxValue;
            NumericInterval.Maximum = decimal.MaxValue;
        }

        /// <summary>
        /// Updates the GUI if the invalid flag has been set.
        /// </summary>
        private void UpdateTimer_Tick(object sender, EventArgs e)
        {
            if (!Visible || IsDisposed)
            {
                _updateTimer.Stop();
                return;
            }

            if (_invalidCameraValues)
                UpdateValues();
        }

        /// <summary>
        /// Signal no longer valid camera values when event thrown.
        /// </summary>
        private void CameraChanged(SharpCamera camera)
        {
            _invalidCameraValues = true;
        }

        /*
             ------
             Events
             ------
        */

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown ||
                e.CloseReason == CloseReason.FormOwnerClosing)
            {
                base.OnFormClosing(e);
                return;
            }

            e.Cancel = true;
            Hide();
        }

        private void NumericCamera_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
                Program.Renderer.Camera.SetPosition(new Vector3((float)NumericCameraX.Value, (float)NumericCameraY.Value, (float)NumericCameraZ.Value));
        }

        private void NumericCameraRot_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
            {
                Program.Renderer.Camera.Pitch = (float)NumericCameraPitch.Value;
                Program.Renderer.Camera.Yaw = (float)NumericCameraYaw.Value;
                Program.Renderer.Camera.Roll = (float)NumericCameraRoll.Value;
            }
        }

        private void NumericInterval_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
                Program.Renderer.Camera.Speed = (float)NumericInterval.Value;
        }

        private void NumericIntervalRotation_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
                Program.Renderer.Camera.SpeedRot = (float)NumericIntervalRotation.Value;
        }

        private void NumericDrawD_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
                Program.Renderer.Camera.FarPlane = (float)NumericDrawD.Value;
        }

        private void NumericFOV_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            if (NumericFOV.Value < 1)
                NumericFOV.Value = 1;
            Program.Renderer.Camera.FieldOfView = MathUtil.DegreesToRadians((float)NumericFOV.Value);
        }

        private void numericGrid_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsUpdatingValues)
                Program.MainForm.gizmoManager.Grid = new Vector3((float)numericGridX.Value, (float)numericGridY.Value, (float)numericGridZ.Value);
        }

        private void ViewConfig_VisibleChanged(object sender, EventArgs e)
        {
            if (Visible)
            {
                UpdateValues();
                _updateTimer.Start();
            }
            else
            {
                _updateTimer.Stop();
            }
        }

        /*
            -------
            Methods
            -------
        */

        /// <summary>
        /// Obtains the values from the current Power Plant instance and applies them to the
        /// View Config.
        /// </summary>
        public void UpdateValues()
        {
            var camera = Program.Renderer?.Camera;
            if (camera == null)
            {
                _invalidCameraValues = false;
                return;
            }

            ProgramIsUpdatingValues = true;
            try
            {
                NumericFOV.Value = ViewConfigValueMapper.MapFieldOfViewDegrees(camera.FieldOfView, NumericFOV.Minimum, NumericFOV.Maximum);
                NumericDrawD.Value = ViewConfigValueMapper.MapDrawDistance(camera.FarPlane, NumericDrawD.Minimum, NumericDrawD.Maximum);
                NumericInterval.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Speed, NumericInterval.Minimum, NumericInterval.Maximum, SharpCamera.DEFAULT_SPEED);
                NumericIntervalRotation.Value = ViewConfigValueMapper.ToClampedDecimal(camera.SpeedRot, NumericIntervalRotation.Minimum, NumericIntervalRotation.Maximum, SharpCamera.DEFAULT_SPEED_ROT);
                NumericCameraX.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Position.X, NumericCameraX.Minimum, NumericCameraX.Maximum, 0f);
                NumericCameraY.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Position.Y, NumericCameraY.Minimum, NumericCameraY.Maximum, 0f);
                NumericCameraZ.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Position.Z, NumericCameraZ.Minimum, NumericCameraZ.Maximum, 0f);

                NumericCameraYaw.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Yaw, NumericCameraYaw.Minimum, NumericCameraYaw.Maximum, 0f);
                NumericCameraPitch.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Pitch, NumericCameraPitch.Minimum, NumericCameraPitch.Maximum, 0f);
                NumericCameraRoll.Value = ViewConfigValueMapper.ToClampedDecimal(camera.Roll, NumericCameraRoll.Minimum, NumericCameraRoll.Maximum, 0f);

                var gizmoManager = Program.MainForm?.gizmoManager;
                if (gizmoManager != null)
                {
                    numericGridX.Value = ViewConfigValueMapper.MapGridSize(gizmoManager.Grid.X, numericGridX.Minimum, numericGridX.Maximum);
                    numericGridY.Value = ViewConfigValueMapper.MapGridSize(gizmoManager.Grid.Y, numericGridY.Minimum, numericGridY.Maximum);
                    numericGridZ.Value = ViewConfigValueMapper.MapGridSize(gizmoManager.Grid.Z, numericGridZ.Minimum, numericGridZ.Maximum);
                }
            }
            finally
            {
                ProgramIsUpdatingValues = false;
                _invalidCameraValues = false;
            }
        }

        private void buttonViewControls_Click(object sender, EventArgs e)
        {
            if (!Program.ViewControls.Visible)
                Program.ViewControls.Show(Program.MainForm);
            Program.ViewControls.Activate();
        }

        private void buttonAbout_Click(object sender, EventArgs e)
        {
            if (!Program.AboutBox.Visible)
                Program.AboutBox.Show(Program.MainForm);
            Program.AboutBox.Activate();
        }

        private void buttonResetView_Click(object sender, EventArgs e)
        {
            Program.Renderer.Camera.Reset();
            UpdateValues();
        }

        private void buttonResetSpeeds_Click(object sender, EventArgs e)
        {
            Program.Renderer.Camera.Speed = SharpCamera.DEFAULT_SPEED;
            Program.Renderer.Camera.SpeedRot = SharpCamera.DEFAULT_SPEED_ROT;
            UpdateValues();
        }
    }
}
