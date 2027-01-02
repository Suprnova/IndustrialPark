using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class ConnectMarkers : OwnerFocusForm
    {
        internal readonly record struct LayoutParameters(
            MarkerLayoutMode? Mode,
            decimal Number,
            decimal Angle,
            decimal Arc);

        private readonly record struct MarkerCacheKey(
            Vector3 StartPos,
            Vector3 EndPos,
            decimal Number,
            decimal Angle,
            decimal Arc,
            MarkerLayoutMode? Mode);

        private AssetHost ConnectingMarkerA;
        private AssetHost ConnectingMarkerB;
        private List<Vector3> Positions = new List<Vector3>();
        private MarkerCacheKey? lastCacheKey;
        private Func<IEnumerable<AssetHost>> _getMarkers;
        private Func<LayoutParameters> readLayoutParametersOverride;

        public Func<IEnumerable<AssetHost>> getMarkers => _getMarkers;
        internal IReadOnlyList<Vector3> CurrentPositions => Positions;
        internal AssetHost CurrentMarkerA => ConnectingMarkerA;
        internal AssetHost CurrentMarkerB => ConnectingMarkerB;
        internal bool HasCachedKey => lastCacheKey.HasValue;

        public ConnectMarkers(Func<IEnumerable<AssetHost>> getMarkers)
        {
            InitializeComponent();

            radioArc.CheckedChanged += (sender, e) => Setup();
            radioCircle.CheckedChanged += (sender, e) => Setup();
            radioLine.CheckedChanged += (sender, e) => Setup();

            _getMarkers = getMarkers;
        }

        internal static ConnectMarkers CreateHeadlessForTesting(
            Func<IEnumerable<AssetHost>> getMarkers,
            Func<LayoutParameters> readLayoutParameters)
        {
            var form = (ConnectMarkers)RuntimeHelpers.GetUninitializedObject(typeof(ConnectMarkers));
            form.Positions = new List<Vector3>();
            form._getMarkers = getMarkers;
            form.readLayoutParametersOverride = readLayoutParameters;
            return form;
        }

        internal static bool CanDrawOverlay(bool visible, bool isDisposed, bool disposing, AssetHost markerA, AssetHost markerB)
        {
            return visible && !isDisposed && !disposing && markerA != null && markerB != null;
        }

        protected override bool HideOnUserClose => true;

        protected override void OnHidingOnClose()
        {
            Positions.Clear();
            ConnectingMarkerA = null;
            ConnectingMarkerB = null;
            lastCacheKey = null;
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
                RefreshPositionsIfNeeded();
                return true;
            }

            return false;
        }

        private LayoutParameters ReadLayoutParameters()
        {
            if (readLayoutParametersOverride != null)
                return readLayoutParametersOverride();

            MarkerLayoutMode? mode = radioLine.Checked
                ? MarkerLayoutMode.Line
                : radioCircle.Checked
                    ? MarkerLayoutMode.Circle
                    : radioArc.Checked
                        ? MarkerLayoutMode.Arc
                        : null;

            return new LayoutParameters(mode, numericNumber.Value, numericAngle.Value, numericArc.Value);
        }

        public void CreateTransformMatrix()
        {
            Positions.Clear();

            if (ConnectingMarkerA == null || ConnectingMarkerB == null)
                return;

            var parameters = ReadLayoutParameters();
            if (!parameters.Mode.HasValue)
                return;

            if (!TryExtractMarkerEndpoints(ConnectingMarkerA, ConnectingMarkerB, out var startPos, out var endPos))
                return;

            MarkerLayoutCalculator.CalculatePositions(
                parameters.Mode.Value,
                startPos,
                endPos,
                (int)parameters.Number,
                (float)parameters.Angle,
                (float)parameters.Arc,
                Positions);
        }

        private MarkerCacheKey GetCurrentCacheKey()
        {
            var parameters = ReadLayoutParameters();
            TryExtractMarkerEndpoints(ConnectingMarkerA, ConnectingMarkerB, out var startPos, out var endPos);
            return new MarkerCacheKey(
                startPos,
                endPos,
                parameters.Number,
                parameters.Angle,
                parameters.Arc,
                parameters.Mode);
        }

        internal bool RefreshPositionsIfNeeded()
        {
            if (ConnectingMarkerA == null || ConnectingMarkerB == null)
            {
                Positions.Clear();
                lastCacheKey = null;
                return false;
            }

            var currentKey = GetCurrentCacheKey();
            if (lastCacheKey != currentKey)
            {
                CreateTransformMatrix();
                lastCacheKey = currentKey;
                return true;
            }

            return false;
        }

        public void Draw(SharpRenderer renderer)
        {
            if (!CanDrawOverlay(Visible, IsDisposed, Disposing, ConnectingMarkerA, ConnectingMarkerB))
                return;

            RefreshPositionsIfNeeded();

            for (int i = 0; i < Positions.Count; i++)
            {
                var pos = Positions[i];
                var world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(pos + new Vector3(0f, 0.5f, 0f));
                renderer.DrawPyramid(world, false, 1f, color: renderer.colors.camColor);
            }
        }

        internal bool PlaceTemplatesCore(
            Func<List<Vector3>, bool> placeTemplates,
            Action<AssetHost[]> deleteMarkers,
            bool deleteMarkersAfterPlacing,
            Action onPlaced)
        {
            ArgumentNullException.ThrowIfNull(placeTemplates);

            RefreshPositionsIfNeeded();
            if (Positions.Count == 0)
                return false;

            if (placeTemplates(Positions))
            {
                if (deleteMarkersAfterPlacing)
                    deleteMarkers?.Invoke([ConnectingMarkerA, ConnectingMarkerB]);

                Positions.Clear();
                ConnectingMarkerA = null;
                ConnectingMarkerB = null;
                lastCacheKey = null;
                onPlaced?.Invoke();
                return true;
            }

            return false;
        }

        internal void SwapMarkers()
        {
            (ConnectingMarkerA, ConnectingMarkerB) = (ConnectingMarkerB, ConnectingMarkerA);
            lastCacheKey = null;
            RefreshPositionsIfNeeded();
        }

        internal bool TryPlaceTemplatesFromGlobals(
            bool isMainFormLive,
            Func<AssetTemplate> getCurrentTemplate,
            ArchiveEditorManager archiveManager,
            bool deleteMarkersAfterPlacing,
            Action onPlaced)
        {
            if (!isMainFormLive || archiveManager == null)
                return false;

            return PlaceTemplatesCore(
                positions => archiveManager.PlaceTemplatesAt(getCurrentTemplate(), positions),
                hosts => archiveManager.DeleteHosts(hosts),
                deleteMarkersAfterPlacing,
                onPlaced);
        }

        private void buttonCreate_Click(object sender, EventArgs e)
        {
            bool isMainFormLive = LiveFormGuard.TryGetLiveMainForm(out var liveMainForm);
            TryPlaceTemplatesFromGlobals(
                isMainFormLive,
                () => liveMainForm.CurrentAssetTemplate,
                Program.ArchiveManager,
                checkDeleteMarkers.Checked,
                Hide);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            SwapMarkers();
        }
    }
}