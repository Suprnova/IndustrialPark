using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class ConnectMarkers : OwnerFocusForm
    {
        private readonly record struct MarkerCacheKey(
            Vector3 StartPos,
            Vector3 EndPos,
            decimal Number,
            decimal Angle,
            decimal Arc,
            int Mode);

        private AssetMRKR ConnectingMarkerA;
        private AssetMRKR ConnectingMarkerB;
        private List<Vector3> Positions = new List<Vector3>();
        private MarkerCacheKey? lastCacheKey;
        public Func<IEnumerable<AssetMRKR>> getMarkers { get; }

        public ConnectMarkers(Func<IEnumerable<AssetMRKR>> getMarkers)
        {
            InitializeComponent();

            radioArc.CheckedChanged += (sender, e) => Setup();
            radioCircle.CheckedChanged += (sender, e) => Setup();
            radioLine.CheckedChanged += (sender, e) => Setup();

            this.getMarkers = getMarkers;

        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.FormOwnerClosing)
            {
                base.OnFormClosing(e);
                return;
            }

            e.Cancel = true;

            Positions.Clear();
            ConnectingMarkerA = null;
            ConnectingMarkerB = null;
            lastCacheKey = null;
            Hide();
            base.OnFormClosing(e);
        }

        private void Setup()
        {
            if (radioLine.Checked)
            {
                numericNumber.Minimum = 3;
                numericAngle.Visible = false;
                labelAngle.Visible = false;
                numericArc.Visible = false;
                labelArc.Visible = false;
            }
            else if (radioCircle.Checked)
            {
                numericNumber.Minimum = 2;
                numericAngle.Visible = true;
                labelAngle.Visible = true;
                numericArc.Visible = false;
                labelArc.Visible = false;
            }
            else if (radioArc.Checked)
            {
                numericNumber.Minimum = 3;
                numericAngle.Visible = true;
                labelAngle.Visible = true;
                numericArc.Visible = true;
                labelArc.Visible = true;
            }
        }

        public bool SetupConnectMarkers()
        {
            Positions.Clear();
            ConnectingMarkerA = null;
            ConnectingMarkerB = null;
            lastCacheKey = null;

            var markers = getMarkers();

            if (markers.Count() == 2)
            {
                markers = markers.OrderBy(m => m.assetName);
                ConnectingMarkerA = markers.First();
                ConnectingMarkerB = markers.Last();
                return true;
            }

            return false;
        }

        public void CreateTransformMatrix()
        {
            Positions.Clear();

            if (ConnectingMarkerA == null || ConnectingMarkerB == null)
                return;

            MarkerLayoutMode? mode = radioLine.Checked
                ? MarkerLayoutMode.Line
                : radioCircle.Checked
                    ? MarkerLayoutMode.Circle
                    : radioArc.Checked
                        ? MarkerLayoutMode.Arc
                        : null;

            if (!mode.HasValue)
                return;

            var startPos = new Vector3(ConnectingMarkerA.PositionX, ConnectingMarkerA.PositionY, ConnectingMarkerA.PositionZ);
            var endPos = new Vector3(ConnectingMarkerB.PositionX, ConnectingMarkerB.PositionY, ConnectingMarkerB.PositionZ);

            MarkerLayoutCalculator.CalculatePositions(
                mode.Value,
                startPos,
                endPos,
                (int)numericNumber.Value,
                (float)numericAngle.Value,
                (float)numericArc.Value,
                Positions);
        }

        private MarkerCacheKey GetCurrentCacheKey()
        {
            int mode = radioLine.Checked ? 0 : radioCircle.Checked ? 1 : radioArc.Checked ? 2 : -1;
            return new MarkerCacheKey(
                new Vector3(ConnectingMarkerA.PositionX, ConnectingMarkerA.PositionY, ConnectingMarkerA.PositionZ),
                new Vector3(ConnectingMarkerB.PositionX, ConnectingMarkerB.PositionY, ConnectingMarkerB.PositionZ),
                numericNumber.Value,
                numericAngle.Value,
                numericArc.Value,
                mode);
        }

        public void Draw(SharpRenderer renderer)
        {
            if (ConnectingMarkerA == null || ConnectingMarkerB == null)
                return;

            var currentKey = GetCurrentCacheKey();
            if (lastCacheKey != currentKey)
            {
                CreateTransformMatrix();
                lastCacheKey = currentKey;
            }

            for (int i = 0; i < Positions.Count; i++)
            {
                var pos = Positions[i];
                var world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(pos + new Vector3(0f, 0.5f, 0f));
                renderer.DrawPyramid(world, false, 1f, color: renderer.colors.camColor);
            }
        }

        private void buttonCreate_Click(object sender, EventArgs e)
        {
            if (Program.ArchiveManager.PlaceTemplatesAt(Program.MainForm.CurrentAssetTemplate, Positions))
            {
                if (checkDeleteMarkers.Checked)
                    Program.ArchiveManager.DeleteAssets([ConnectingMarkerA, ConnectingMarkerB]);

                Positions.Clear();
                ConnectingMarkerA = null;
                ConnectingMarkerB = null;
                lastCacheKey = null;
                Hide();
            }
        }

        private void button1_Click(object sender, EventArgs e)
        {
            (ConnectingMarkerA, ConnectingMarkerB) = (ConnectingMarkerB, ConnectingMarkerA);
            lastCacheKey = null;
        }
    }
}