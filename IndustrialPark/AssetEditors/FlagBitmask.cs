using System;
using System.ComponentModel;

namespace IndustrialPark.AssetEditors;

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class FlagBitmask : ICustomTypeDescriptor
{
    private uint _flags;
    private readonly int _bitSize;
    private readonly string[] _flagNames;
    private PropertyDescriptorCollection _properties;

    public FlagBitmask(int bitSize, params string[] flagNames)
    {
        if (bitSize <= 0 || bitSize > 32)
            throw new ArgumentOutOfRangeException(nameof(bitSize));

        _bitSize = bitSize;
        _flagNames = flagNames ?? Array.Empty<string>();
    }

    [Browsable(false)]
    public uint FlagValueInt
    {
        get => _flags;
        set => _flags = value;
    }

    [Browsable(false)]
    public ushort FlagValueShort
    {
        get => (ushort)_flags;
        set => _flags = value;
    }

    [Browsable(false)]
    public byte FlagValueByte
    {
        get => (byte)_flags;
        set => _flags = value;
    }

    public override string ToString() => _flags.ToString($"X{_bitSize / 4}");

    private bool GetFlag(int bit) => (_flags & (1u << bit)) != 0;

    private void SetFlag(int bit, bool value)
    {
        uint mask = 1u << bit;
        _flags = value ? (_flags | mask) : (_flags & ~mask);
    }

    private PropertyDescriptorCollection GetFlagProperties()
    {
        if (_properties == null)
        {
            var descriptors = new PropertyDescriptor[_bitSize];
            for (int i = 0; i < _bitSize; i++)
            {
                string displayName = i < _flagNames.Length && _flagNames[i] != null
                    ? _flagNames[i]
                    : $"Flag {i:d2}";
                descriptors[i] = new FlagBitPropertyDescriptor(i, displayName);
            }
            _properties = new PropertyDescriptorCollection(descriptors, readOnly: true);
        }

        return _properties;
    }

    AttributeCollection ICustomTypeDescriptor.GetAttributes() => TypeDescriptor.GetAttributes(this, true);

    string ICustomTypeDescriptor.GetClassName() => TypeDescriptor.GetClassName(this, true);

    string ICustomTypeDescriptor.GetComponentName() => ToString();

    TypeConverter ICustomTypeDescriptor.GetConverter() => TypeDescriptor.GetConverter(this, true);

    EventDescriptor ICustomTypeDescriptor.GetDefaultEvent() => TypeDescriptor.GetDefaultEvent(this, true);

    PropertyDescriptor ICustomTypeDescriptor.GetDefaultProperty() => TypeDescriptor.GetDefaultProperty(this, true);

    object ICustomTypeDescriptor.GetEditor(Type editorBaseType) => TypeDescriptor.GetEditor(this, editorBaseType, true);

    EventDescriptorCollection ICustomTypeDescriptor.GetEvents() => TypeDescriptor.GetEvents(this, true);

    EventDescriptorCollection ICustomTypeDescriptor.GetEvents(Attribute[] attributes) => TypeDescriptor.GetEvents(this, attributes, true);

    PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties() => GetFlagProperties();

    PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties(Attribute[] attributes) => GetFlagProperties();

    object ICustomTypeDescriptor.GetPropertyOwner(PropertyDescriptor pd) => this;

    private sealed class FlagBitPropertyDescriptor : PropertyDescriptor
    {
        private readonly int _bitIndex;

        public FlagBitPropertyDescriptor(int bitIndex, string displayName)
            : base($"Flag_{bitIndex}", CreateAttributes(displayName))
        {
            _bitIndex = bitIndex;
        }

        private static Attribute[] CreateAttributes(string displayName)
        {
            if (string.IsNullOrEmpty(displayName))
                return [new DefaultValueAttribute(false)];

            return [new DisplayNameAttribute(displayName), new DefaultValueAttribute(false)];
        }

        public override Type ComponentType => typeof(FlagBitmask);

        public override bool IsReadOnly => false;

        public override Type PropertyType => typeof(bool);

        public override bool CanResetValue(object component) => true;

        public override object GetValue(object component) => ((FlagBitmask)component).GetFlag(_bitIndex);

        public override void ResetValue(object component)
        {
            ((FlagBitmask)component).SetFlag(_bitIndex, false);
            OnValueChanged(component, EventArgs.Empty);
        }

        public override void SetValue(object component, object value)
        {
            bool flagValue = value is bool b ? b : Convert.ToBoolean(value);
            ((FlagBitmask)component).SetFlag(_bitIndex, flagValue);
            OnValueChanged(component, EventArgs.Empty);
        }

        public override bool ShouldSerializeValue(object component) => false;
    }
}
