using System.ComponentModel;
using System.Globalization;
using System.Numerics;

namespace IndustrialPark.Assets
{
    public class Vector3Wrapper
    {
        private const string CategoryName = "Vector3";

        [Category(CategoryName)]
        public float X { get; set; }

        [Category(CategoryName)]
        public float Y { get; set; }

        [Category(CategoryName)]
        public float Z { get; set; }

        public Vector3Wrapper()
        {
        }

        public Vector3Wrapper(Vector3 value)
        {
            X = value.X;
            Y = value.Y;
            Z = value.Z;
        }

        public Vector3Wrapper(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public Vector3 ToVector3() => new(X, Y, Z);

        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"({X}, {Y}, {Z})");
    }
}
