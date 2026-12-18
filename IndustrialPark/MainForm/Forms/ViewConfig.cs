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

        internal static decimal ClampFieldOfViewDegrees(decimal value) => value < 1m ? 1m : value;

        internal static bool TryApplyFieldOfViewChange(
            decimal currentValue,
            Func<bool> isProgramUpdatingValues,
            Action<bool> setProgramUpdatingValues,
            Action<decimal> setControlValue,
            Action<float> setCameraFieldOfViewRadians)
        {
            if (isProgramUpdatingValues())
                return false;

            decimal clamped = ClampFieldOfViewDegrees(currentValue);
            if (clamped != currentValue)
            {
                setProgramUpdatingValues(true);
                try
                {
                    setControlValue(clamped);
                }
                finally
                {
                    setProgramUpdatingValues(false);
                }
            }

            setCameraFieldOfViewRadians?.Invoke(MathUtil.DegreesToRadians((float)clamped));
            return true;
        }

        private void NumericCamera_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.SetPosition(new Vector3((float)NumericCameraX.Value, (float)NumericCameraY.Value, (float)NumericCameraZ.Value));
        }

        private void NumericCameraRot_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.Pitch = (float)NumericCameraPitch.Value;
            camera.Yaw = (float)NumericCameraYaw.Value;
            camera.Roll = (float)NumericCameraRoll.Value;
        }

        private void NumericInterval_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.Speed = (float)NumericInterval.Value;
        }

        private void NumericIntervalRotation_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.SpeedRot = (float)NumericIntervalRotation.Value;
        }

        private void NumericDrawD_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.FarPlane = (float)NumericDrawD.Value;
        }

        private void NumericFOV_ValueChanged(object sender, EventArgs e)
        {
            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            TryApplyFieldOfViewChange(
                NumericFOV.Value,
                () => ProgramIsUpdatingValues,
                updating => ProgramIsUpdatingValues = updating,
                clamped => NumericFOV.Value = clamped,
                radians => camera.FieldOfView = radians);
        }

        private void numericGrid_ValueChanged(object sender, EventArgs e)
        {
            if (ProgramIsUpdatingValues)
                return;

            var gizmoManager = Program.MainForm?.gizmoManager;
            if (gizmoManager == null)
                return;

            gizmoManager.Grid = new Vector3((float)numericGridX.Value, (float)numericGridY.Value, (float)numericGridZ.Value);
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
            if (Program.ViewControls == null || Program.ViewControls.IsDisposed || Program.ViewControls.Disposing)
                Program.ViewControls = new ViewControls();

            if (Program.ViewControls.WindowState == FormWindowState.Minimized)
                Program.ViewControls.WindowState = FormWindowState.Normal;

            if (!Program.ViewControls.Visible)
                Program.ViewControls.Show(Program.MainForm);
            Program.ViewControls.Activate();
        }

        private void buttonAbout_Click(object sender, EventArgs e)
        {
            if (Program.AboutBox == null || Program.AboutBox.IsDisposed || Program.AboutBox.Disposing)
                Program.AboutBox = new AboutBox();

            if (Program.AboutBox.WindowState == FormWindowState.Minimized)
                Program.AboutBox.WindowState = FormWindowState.Normal;

            if (!Program.AboutBox.Visible)
                Program.AboutBox.Show(Program.MainForm);
            Program.AboutBox.Activate();
        }

        private void buttonResetView_Click(object sender, EventArgs e)
        {
            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.Reset();
            UpdateValues();
        }

        private void buttonResetSpeeds_Click(object sender, EventArgs e)
        {
            var camera = Program.Renderer?.Camera;
            if (camera == null)
                return;

            camera.Speed = SharpCamera.DEFAULT_SPEED;
            camera.SpeedRot = SharpCamera.DEFAULT_SPEED_ROT;
            UpdateValues();
        }
    }
}
