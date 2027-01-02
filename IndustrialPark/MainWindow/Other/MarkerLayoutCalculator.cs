using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.MainWindow.Other
{
    public enum MarkerLayoutMode
    {
        Line = 0,
        Circle = 1,
        Arc = 2
    }

    public static class MarkerLayoutCalculator
    {
        public const float MaxArcDegrees = 359f;
        private const float MinArcRadians = 0.0001f;

        private static bool IsFinite(Vector3 v) =>
            float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        public static List<Vector3> CalculatePositions(
            MarkerLayoutMode mode,
            Vector3 startPos,
            Vector3 endPos,
            int count,
            float rotationDegrees,
            float arcDegrees)
        {
            var positions = new List<Vector3>();
            CalculatePositions(mode, startPos, endPos, count, rotationDegrees, arcDegrees, positions);
            return positions;
        }

        public static void CalculatePositions(
            MarkerLayoutMode mode,
            Vector3 startPos,
            Vector3 endPos,
            int count,
            float rotationDegrees,
            float arcDegrees,
            List<Vector3> positions)
        {
            ArgumentNullException.ThrowIfNull(positions);
            positions.Clear();

            if (!IsFinite(startPos) || !IsFinite(endPos) || !float.IsFinite(rotationDegrees) || !float.IsFinite(arcDegrees))
                return;

            var delta = endPos - startPos;
            var length = delta.Length();

            if (!float.IsFinite(length) || length <= 0f)
                return;

            switch (mode)
            {
                case MarkerLayoutMode.Line:
                    if (count < 2)
                        return;

                    for (int i = 0; i < count; i++)
                        positions.Add(Vector3.Lerp(startPos, endPos, i / (float)(count - 1)));
                    break;

                case MarkerLayoutMode.Circle:
                    if (count < 2)
                        return;

                    var right = Vector3.Normalize(delta);
                    var reference = MathF.Abs(Vector3.Dot(right, Vector3.UnitY)) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
                    var perpendicular = Vector3.Normalize(Vector3.Cross(right, reference));
                    var angleRadians = rotationDegrees * (MathF.PI / 180f);
                    var forward = perpendicular * MathF.Cos(angleRadians) + Vector3.Cross(right, perpendicular) * MathF.Sin(angleRadians);

                    for (int i = 0; i < count; i++)
                    {
                        var theta = 2f * MathF.PI * i / count;
                        var offset = right * (MathF.Cos(theta) * length) + forward * (MathF.Sin(theta) * length);
                        positions.Add(startPos + offset);
                    }
                    break;

                case MarkerLayoutMode.Arc:
                    if (count < 3)
                        return;

                    var direction = Vector3.Normalize(delta);
                    var side = Vector3.Cross(direction, Vector3.UnitY);
                    if (side.LengthSquared() < 0.000001f)
                        side = Vector3.Cross(direction, Vector3.UnitX);
                    side = Vector3.Normalize(side);

                    var twist = Matrix.RotationAxis(direction, rotationDegrees * (MathF.PI / 180f));
                    side = Vector3.Normalize(Vector3.TransformNormal(side, twist));
                    var normal = Vector3.Normalize(Vector3.Cross(direction, side));

                    var clampedArcDegrees = Math.Clamp(arcDegrees, -MaxArcDegrees, MaxArcDegrees);
                    var arcRadians = clampedArcDegrees * (MathF.PI / 180f);

                    if (MathF.Abs(arcRadians) < MinArcRadians)
                    {
                        for (int i = 0; i < count; i++)
                            positions.Add(Vector3.Lerp(startPos, endPos, i / (float)(count - 1)));
                        return;
                    }

                    var halfAngle = arcRadians / 2f;
                    var radius = length / (2f * MathF.Sin(halfAngle));
                    var center = (startPos + endPos) / 2f + normal * (radius * MathF.Cos(halfAngle));
                    var startRadius = startPos - center;

                    for (int i = 0; i < count; i++)
                    {
                        var theta = arcRadians * i / (count - 1);
                        var rotationMatrix = Matrix.RotationAxis(side, -theta);
                        var offset = Vector3.TransformNormal(startRadius, rotationMatrix);
                        positions.Add(center + offset);
                    }
                    break;
            }
        }
    }
}
