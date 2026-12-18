using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class PrimitiveValueWrapper<T>
    {
        private const string CategoryName = "Value";

        [Category(CategoryName)]
        public T Value { get; set; }

        public PrimitiveValueWrapper()
        {
        }

        public PrimitiveValueWrapper(T value)
        {
            Value = value;
        }

        public override string ToString() => Value?.ToString() ?? string.Empty;
    }
}
