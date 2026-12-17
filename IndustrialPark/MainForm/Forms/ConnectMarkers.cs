using IndustrialPark.Archives;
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

        private AssetHost ConnectingMarkerA;
        private AssetHost ConnectingMarkerB;
        private List<Vector3> Positions = new List<Vector3>();
        private MarkerCacheKey? lastCacheKey;
        public Func<IEnumerable<AssetHost>> getMarkers { get; }

        public ConnectMarkers(Func<IEnumerable<AssetHost>> getMarkers)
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

        internal static bool TrySelectMarkerPair(IEnumerable<AssetHost> candidates, out AssetHost markerA, out AssetHost markerB)
        {
            markerA = null;
            markerB = null;
            if (candidates == null)
                return false;

            var markers = candidates
                .Where(m => m != null && EvilHopHostLookups.TryExtractMarkerPosition(m, out _))
                .ToList();

            if (markers.Count != 2)
                return false;

            var ordered = markers.OrderBy(m => m.AssetName).ToList();
            markerA = ordered[0];
            markerB = ordered[1];
            return true;
        }

        internal static bool TryExtractMarkerEndpoints(AssetHost markerA, AssetHost markerB, out Vector3 startPos, out Vector3 endPos)
        {
            startPos = Vector3.Zero;
            endPos = Vector3.Zero;

            if (!EvilHopHostLookups.TryExtractMarkerPosition(markerA, out var posA) ||
                !EvilHopHostLookups.TryExtractMarkerPosition(markerB, out var posB))
                return false;

            startPos = new Vector3(posA.X, posA.Y, posA.Z);
            endPos = new Vector3(posB.X, posB.Y, posB.Z);
            return true;
        }

        public bool SetupConnectMarkers()
        {
            Positions.Clear();
            ConnectingMarkerA = null;
            ConnectingMarkerB = null;
            lastCacheKey = null;

            if (TrySelectMarkerPair(getMarkers?.Invoke(), out var markerA, out var markerB))
            {
                ConnectingMarkerA = markerA;
                ConnectingMarkerB = markerB;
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

            if (!TryExtractMarkerEndpoints(ConnectingMarkerA, ConnectingMarkerB, out var startPos, out var endPos))
                return;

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
            TryExtractMarkerEndpoints(ConnectingMarkerA, ConnectingMarkerB, out var startPos, out var endPos);
            return new MarkerCacheKey(
                startPos,
                endPos,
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
                    Program.ArchiveManager.DeleteHosts([ConnectingMarkerA, ConnectingMarkerB]);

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