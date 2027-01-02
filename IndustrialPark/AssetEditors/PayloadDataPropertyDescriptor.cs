using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.ComponentModel;

namespace IndustrialPark.AssetEditors;

internal sealed class PayloadDataPropertyDescriptor : PropertyDescriptor
{
    internal const string PropertyName = "Data";
    internal const string CategoryName = "Generic Asset";

    public PayloadDataPropertyDescriptor()
        : base(PropertyName, [new CategoryAttribute(CategoryName)])
    {
    }

    public override Type ComponentType => typeof(PayloadAsset);

    public override bool IsReadOnly => false;

    public override Type PropertyType => typeof(byte[]);

    public override bool CanResetValue(object component) => false;

    public override object GetValue(object component)
    {
        PayloadAsset payload = UnwrapPayloadAsset(component);
        return payload?.GetPayloadBytes();
    }

    public override void ResetValue(object component)
    {
    }

    public override void SetValue(object component, object value)
    {
        if (component == null)
            return;

        PayloadAsset payload = UnwrapPayloadAsset(component)
            ?? throw new ArgumentException($"Component must be assignable to {nameof(PayloadAsset)}.", nameof(component));

        byte[] bytes = value switch
        {
            null => null,
            byte[] data => data,
            _ => throw new ArgumentException($"Value must be a {nameof(Byte)}[] or null.", nameof(value))
        };

        payload.SetPayloadBytes(bytes);
        OnValueChanged(component, EventArgs.Empty);
    }

    public override bool ShouldSerializeValue(object component) => false;

    private PayloadAsset UnwrapPayloadAsset(object component)
    {
        if (component is PayloadAsset payload)
            return payload;

        if (component is ICustomTypeDescriptor customTypeDescriptor)
            return customTypeDescriptor.GetPropertyOwner(this) as PayloadAsset;

        return null;
    }
}
