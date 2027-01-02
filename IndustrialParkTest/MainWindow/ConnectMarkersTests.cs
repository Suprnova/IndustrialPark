using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.MainWindow;

public class ConnectMarkersTests
{
    [Fact]
    public void LineMode_InterpolatesEvenlyBetweenStartAndEnd()
    {
        var start = new Vector3(1f, 2f, 3f);
        var end = new Vector3(5f, 10f, 15f);

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Line, start, end, count: 5, rotationDegrees: 0f, arcDegrees: 0f);

        Assert.Equal(5, positions.Count);
        AssertVectorEqual(start, positions[0]);
        AssertVectorEqual(new Vector3(3f, 6f, 9f), positions[2]);
        AssertVectorEqual(end, positions[^1]);
    }

    [Fact]
    public void CircleMode_PlacesPointsAtRadiusAroundStart()
    {
        var start = new Vector3(2f, 3f, 4f);
        var end = new Vector3(12f, 3f, 4f);
        float radius = (end - start).Length();

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Circle, start, end, count: 4, rotationDegrees: 0f, arcDegrees: 0f);

        Assert.Equal(4, positions.Count);
        AssertVectorEqual(end, positions[0]);
        foreach (var p in positions)
            Assert.Equal(radius, Vector3.Distance(start, p), precision: 3);
    }

    [Theory]
    [InlineData(45f, 0f)]
    [InlineData(90f, 0f)]
    [InlineData(180f, 0f)]
    [InlineData(270f, 0f)]
    [InlineData(-45f, 0f)]
    [InlineData(-90f, 0f)]
    [InlineData(-180f, 0f)]
    [InlineData(-270f, 0f)]
    [InlineData(90f, 45f)]
    [InlineData(135f, -60f)]
    [InlineData(-120f, 90f)]
    public void ArcMode_HitsStartAndEndMarkersExactly_AndLiesOnConstantRadiusArc(float arcDegrees, float rotationDegrees)
    {
        var start = new Vector3(0f, 0f, 0f);
        var end = new Vector3(10f, 0f, 0f);
        int count = 9;

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Arc, start, end, count, rotationDegrees, arcDegrees);

        Assert.Equal(count, positions.Count);
        AssertVectorEqual(start, positions[0], precision: 3);
        AssertVectorEqual(end, positions[^1], precision: 3);

        // Verify all points are finite and equidistant from the arc center
        float halfAngle = arcDegrees * (MathF.PI / 180f) / 2f;
        float expectedRadius = MathF.Abs(10f / (2f * MathF.Sin(halfAngle)));
        var direction = Vector3.Normalize(end - start);
        var side = Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitY));
        var twist = Matrix.RotationAxis(direction, rotationDegrees * (MathF.PI / 180f));
        side = Vector3.Normalize(Vector3.TransformNormal(side, twist));
        var normal = Vector3.Normalize(Vector3.Cross(direction, side));
        float signedRadius = 10f / (2f * MathF.Sin(halfAngle));
        var center = (start + end) / 2f + normal * (signedRadius * MathF.Cos(halfAngle));

        foreach (var p in positions)
        {
            AssertFinite(p);
            Assert.Equal(expectedRadius, Vector3.Distance(center, p), precision: 3);
        }

        // Verify midpoint bulges away from the chord along -normal (positive arc) or +normal (negative arc)
        var mid = positions[count / 2];
        var chordMid = (start + end) / 2f;
        float bulgeAlongNormal = Vector3.Dot(mid - chordMid, normal);
        if (arcDegrees > 0f)
            Assert.True(bulgeAlongNormal < 0f, $"Expected positive arc midpoint to bulge along -normal, got {bulgeAlongNormal}");
        else
            Assert.True(bulgeAlongNormal > 0f, $"Expected negative arc midpoint to bulge along +normal, got {bulgeAlongNormal}");
    }

    [Fact]
    public void ArcMode_VerticalMarkers_HitsBothEndpoints()
    {
        var start = new Vector3(1f, 0f, 2f);
        var end = new Vector3(1f, 10f, 2f);

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Arc, start, end, count: 7, rotationDegrees: 30f, arcDegrees: 120f);

        Assert.Equal(7, positions.Count);
        AssertVectorEqual(start, positions[0], precision: 3);
        AssertVectorEqual(end, positions[^1], precision: 3);
        foreach (var p in positions)
            AssertFinite(p);
    }

    [Theory]
    [InlineData(359.9999f)]
    [InlineData(360f)]
    [InlineData(500f)]
    [InlineData(-359.9999f)]
    [InlineData(-360f)]
    [InlineData(-500f)]
    public void ArcMode_NearOrBeyondFullCircle_ClampsSafelyAndHitsEndpoints(float arcDegrees)
    {
        var start = new Vector3(0f, 0f, 0f);
        var end = new Vector3(10f, 0f, 0f);

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Arc, start, end, count: 9, rotationDegrees: 0f, arcDegrees: arcDegrees);

        Assert.Equal(9, positions.Count);
        foreach (var p in positions)
            AssertFinite(p);

        AssertVectorEqual(start, positions[0], precision: 2);
        AssertVectorEqual(end, positions[^1], precision: 2);
    }

    [Fact]
    public void ArcMode_NearZeroAngle_FallsBackToLinearInterpolation()
    {
        var start = new Vector3(0f, 0f, 0f);
        var end = new Vector3(10f, 4f, -6f);

        var positions = MarkerLayoutCalculator.CalculatePositions(
            MarkerLayoutMode.Arc, start, end, count: 5, rotationDegrees: 0f, arcDegrees: 0f);

        Assert.Equal(5, positions.Count);
        AssertVectorEqual(start, positions[0], precision: 4);
        AssertVectorEqual(new Vector3(5f, 2f, -3f), positions[2], precision: 4);
        AssertVectorEqual(end, positions[^1], precision: 4);
    }

    [Fact]
    public void DegenerateInputs_ReturnEmptyListSafely()
    {
        var p = new Vector3(1f, 2f, 3f);

        // Coincident markers
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Arc, p, p, 5, 0f, 90f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Line, p, p, 5, 0f, 0f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Circle, p, p, 5, 0f, 0f));

        // Insufficient counts
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Line, p, p + Vector3.UnitX, 1, 0f, 0f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Circle, p, p + Vector3.UnitX, 1, 0f, 0f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Arc, p, p + Vector3.UnitX, 2, 0f, 90f));

        // Non-finite inputs
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Arc, new Vector3(float.NaN, 0f, 0f), p, 5, 0f, 90f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Arc, p, p + Vector3.UnitX, 5, float.NaN, 90f));
        Assert.Empty(MarkerLayoutCalculator.CalculatePositions(MarkerLayoutMode.Arc, p, p + Vector3.UnitX, 5, 0f, float.PositiveInfinity));
    }

    [Theory]
    [InlineData(true, false, false, true, true, true)]
    [InlineData(false, false, false, true, true, false)]
    [InlineData(true, true, false, true, true, false)]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(true, false, false, false, true, false)]
    [InlineData(true, false, false, true, false, false)]
    [InlineData(true, false, false, false, false, false)]
    public void CanDrawOverlay_GuardsVisibilityDisposalAndMarkers(
        bool visible,
        bool isDisposed,
        bool disposing,
        bool hasMarkerA,
        bool hasMarkerB,
        bool expected)
    {
        AssetHost markerA = hasMarkerA ? CreateMarkerHost("MRKR_A", 0f, 0f, 0f, out _) : null;
        AssetHost markerB = hasMarkerB ? CreateMarkerHost("MRKR_B", 10f, 0f, 0f, out _) : null;

        Assert.Equal(expected, ConnectMarkers.CanDrawOverlay(visible, isDisposed, disposing, markerA, markerB));
    }

    [Fact]
    public void SetupConnectMarkers_RefreshesPositionsAndCachesKey_WithoutCallingDraw()
    {
        var hostA = CreateMarkerHost("MRKR_A", 0f, 0f, 0f, out _);
        var hostB = CreateMarkerHost("MRKR_B", 10f, 0f, 0f, out _);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 5m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostB, hostA],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        Assert.Same(hostA, connector.CurrentMarkerA);
        Assert.Same(hostB, connector.CurrentMarkerB);
        Assert.True(connector.HasCachedKey);
        Assert.Equal(5, connector.CurrentPositions.Count);
        AssertVectorEqual(new Vector3(0f, 0f, 0f), connector.CurrentPositions[0]);
        AssertVectorEqual(new Vector3(10f, 0f, 0f), connector.CurrentPositions[^1]);

        // Subsequent refresh without changes is a cache hit
        Assert.False(connector.RefreshPositionsIfNeeded());
    }

    [Fact]
    public void SwapMarkers_InvalidatesCacheAndRecomputesPositions_WithoutCallingDraw()
    {
        var hostA = CreateMarkerHost("MRKR_A", 1f, 2f, 3f, out _);
        var hostB = CreateMarkerHost("MRKR_B", 11f, 2f, 3f, out _);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 5m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA, hostB],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        AssertVectorEqual(new Vector3(1f, 2f, 3f), connector.CurrentPositions[0]);
        AssertVectorEqual(new Vector3(11f, 2f, 3f), connector.CurrentPositions[^1]);

        connector.SwapMarkers();

        Assert.Same(hostB, connector.CurrentMarkerA);
        Assert.Same(hostA, connector.CurrentMarkerB);
        Assert.True(connector.HasCachedKey);
        Assert.Equal(5, connector.CurrentPositions.Count);
        AssertVectorEqual(new Vector3(11f, 2f, 3f), connector.CurrentPositions[0]);
        AssertVectorEqual(new Vector3(1f, 2f, 3f), connector.CurrentPositions[^1]);
        Assert.False(connector.RefreshPositionsIfNeeded());
    }

    [Fact]
    public void ParameterAndMarkerPositionEdits_InvalidateCacheAndRefreshPositions_WithoutCallingDraw()
    {
        var hostA = CreateMarkerHost("MRKR_A", 0f, 0f, 0f, out _);
        var hostB = CreateMarkerHost("MRKR_B", 10f, 0f, 0f, out var markerB);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 3m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA, hostB],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        Assert.Equal(3, connector.CurrentPositions.Count);

        // Editing count invalidates cache
        parameters = parameters with { Number = 5m };
        Assert.True(connector.RefreshPositionsIfNeeded());
        Assert.Equal(5, connector.CurrentPositions.Count);
        Assert.False(connector.RefreshPositionsIfNeeded());

        // Switching to Arc mode and changing arc angle invalidates cache
        parameters = parameters with { Mode = MarkerLayoutMode.Arc, Arc = 90m };
        Assert.True(connector.RefreshPositionsIfNeeded());
        var arcMidBeforeRotation = connector.CurrentPositions[2];
        Assert.NotEqual(new Vector3(5f, 0f, 0f), arcMidBeforeRotation);

        // Editing rotation angle invalidates cache
        parameters = parameters with { Angle = 90m };
        Assert.True(connector.RefreshPositionsIfNeeded());
        Assert.NotEqual(arcMidBeforeRotation, connector.CurrentPositions[2]);

        // Moving marker position invalidates cache
        markerB.Position = new System.Numerics.Vector3(20f, 0f, 0f);
        Assert.True(connector.RefreshPositionsIfNeeded());
        AssertVectorEqual(new Vector3(20f, 0f, 0f), connector.CurrentPositions[^1], precision: 3);
        Assert.False(connector.RefreshPositionsIfNeeded());
    }

    [Fact]
    public void PlaceTemplatesCore_RefreshesEditedParametersBeforePlacement_AndClearsStateOnSuccess()
    {
        var hostA = CreateMarkerHost("MRKR_A", 0f, 0f, 0f, out _);
        var hostB = CreateMarkerHost("MRKR_B", 10f, 0f, 0f, out _);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 3m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA, hostB],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        Assert.Equal(3, connector.CurrentPositions.Count);

        // Edit parameters without calling Draw or RefreshPositionsIfNeeded
        parameters = parameters with { Number = 6m };

        List<Vector3> placedPositions = null;
        AssetHost[] deletedHosts = null;
        bool onPlacedCalled = false;

        bool result = connector.PlaceTemplatesCore(
            positions =>
            {
                placedPositions = new List<Vector3>(positions);
                return true;
            },
            hosts => deletedHosts = hosts,
            deleteMarkersAfterPlacing: true,
            onPlaced: () => onPlacedCalled = true);

        Assert.True(result);
        Assert.NotNull(placedPositions);
        Assert.Equal(6, placedPositions.Count);
        AssertVectorEqual(new Vector3(0f, 0f, 0f), placedPositions[0]);
        AssertVectorEqual(new Vector3(10f, 0f, 0f), placedPositions[^1]);
        Assert.NotNull(deletedHosts);
        Assert.Equal(2, deletedHosts.Length);
        Assert.Same(hostA, deletedHosts[0]);
        Assert.Same(hostB, deletedHosts[1]);
        Assert.True(onPlacedCalled);
        Assert.Empty(connector.CurrentPositions);
        Assert.Null(connector.CurrentMarkerA);
        Assert.Null(connector.CurrentMarkerB);
        Assert.False(connector.HasCachedKey);
    }

    [Fact]
    public void PlaceTemplatesCore_DegenerateCoincidentMarkers_ReturnsFalseWithoutPlacingOrDeleting()
    {
        var hostA = CreateMarkerHost("MRKR_A", 5f, 5f, 5f, out _);
        var hostB = CreateMarkerHost("MRKR_B", 5f, 5f, 5f, out var markerB);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 5m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA, hostB],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        Assert.Empty(connector.CurrentPositions);

        bool placeCalled = false;
        bool deleteCalled = false;
        bool onPlacedCalled = false;

        bool result = connector.PlaceTemplatesCore(
            _ =>
            {
                placeCalled = true;
                return true;
            },
            _ => deleteCalled = true,
            deleteMarkersAfterPlacing: true,
            onPlaced: () => onPlacedCalled = true);

        Assert.False(result);
        Assert.False(placeCalled);
        Assert.False(deleteCalled);
        Assert.False(onPlacedCalled);
        Assert.Same(hostA, connector.CurrentMarkerA);
        Assert.Same(hostB, connector.CurrentMarkerB);

        // Moving markerB apart allows subsequent placement without calling Draw
        markerB.Position = new System.Numerics.Vector3(15f, 5f, 5f);
        List<Vector3> placedPositions = null;

        bool retryResult = connector.PlaceTemplatesCore(
            positions =>
            {
                placedPositions = new List<Vector3>(positions);
                return true;
            },
            _ => deleteCalled = true,
            deleteMarkersAfterPlacing: false,
            onPlaced: () => onPlacedCalled = true);

        Assert.True(retryResult);
        Assert.NotNull(placedPositions);
        Assert.Equal(5, placedPositions.Count);
        Assert.False(deleteCalled);
        Assert.True(onPlacedCalled);
    }

    [Fact]
    public void RefreshPositionsIfNeeded_WhenMarkersMissing_ClearsPositionsAndCacheKey()
    {
        var hostA = CreateMarkerHost("MRKR_A", 0f, 0f, 0f, out _);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 5m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA],
            () => parameters);

        Assert.False(connector.SetupConnectMarkers());
        Assert.False(connector.RefreshPositionsIfNeeded());
        Assert.Empty(connector.CurrentPositions);
        Assert.False(connector.HasCachedKey);
    }

    private static AssetHost CreateMarkerHost(string name, float x, float y, float z, out MarkerAsset marker)
    {
        marker = new MarkerAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new System.Numerics.Vector3(x, y, z)
        };
        return AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);
    }

    private static void AssertFinite(Vector3 v)
    {
        Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z), $"Vector {v} is not finite");
    }

    private static void AssertVectorEqual(Vector3 expected, Vector3 actual, int precision = 4)
    {
        Assert.Equal(expected.X, actual.X, precision);
        Assert.Equal(expected.Y, actual.Y, precision);
        Assert.Equal(expected.Z, actual.Z, precision);
    }
}
