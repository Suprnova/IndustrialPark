using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using IndustrialPark.Other;
using static IndustrialPark.SaveFile.SaveFileScene;

namespace IndustrialPark.SaveFile;

[TypeConverter(typeof(SaveFileFieldsConverter))]
public sealed class SaveFileFields
{
    private readonly Func<byte[]> getData;
    private readonly Action<byte[]> setData;
    private readonly List<PropertyDescriptor> properties = new List<PropertyDescriptor>();
    private readonly string name;
    private readonly Endianness endian;
    private readonly List<(string Name, DataType Type, int Offset)> layout;

    internal SaveFileFields(string name, Func<byte[]> getData, Action<byte[]> setData, Endianness endian,
        List<(string Name, DataType Type, int Offset)> layout = null)
    {
        this.name = name;
        this.getData = getData;
        this.setData = setData;
        this.endian = endian;
        this.layout = layout ?? new List<(string Name, DataType Type, int Offset)>();
    }

    internal PropertyDescriptorCollection Properties => new PropertyDescriptorCollection(properties.ToArray(), true);
    public override string ToString() => name;

    internal byte[] ConvertTo(Endianness target)
    {
        byte[] source = getData();
        byte[] result = ConvertSerialWords(source, endian, target);
        var reader = new BitReader(source, endian);
        foreach (var field in layout)
        {
            uint bits = ReadFieldBits(reader, field.Type, field.Offset);
            SceneField.WriteBits(result, field.Offset, field.Type, bits, target);
        }
        return result;
    }

    internal SaveFileFields Group(string name)
    {
        var group = new SaveFileFields(name, getData, setData, endian, layout);
        properties.Add(new SceneInstanceProperty("Group" + properties.Count, name, typeof(SaveFileFields), typeof(SaveFileFields),
            name, () => group, null));
        return group;
    }

    private static uint ReadFieldBits(BitReader reader, DataType type, int offset)
    {
        reader.Seek(offset);
        return type switch
        {
            DataType.Bit1 => reader.ReadB1(),
            DataType.U8 => reader.ReadByte(),
            DataType.S16 or DataType.U16 => reader.ReadUInt16(),
            DataType.U32 => reader.ReadUInt32(),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    private SceneField ReadField(string name, DataType type, int offset)
    {
        var reader = new BitReader(getData(), endian);
        uint bits = ReadFieldBits(reader, type, offset);
        return new SceneField(name, type, offset, bits, endian);
    }

    internal void Field(string name, DataType type, ref int offset, string description = "", bool convert = true)
    {
        int start = offset;
        if (convert)
            layout.Add((name, type, start));
        int width = BitWidth(type);
        long min = type == DataType.S16 ? short.MinValue : 0;
        long max = type == DataType.S16 ? short.MaxValue : (1L << width) - 1;
        properties.Add(new SceneInstanceProperty("Field" + properties.Count, name, typeof(SaveFileFields), typeof(long),
            $"Serial bits {start}..{start + width - 1} ({type}). Allowed: {min}..{max}. {description}",
            () => ReadField(name, type, start).IntegerValue,
            value =>
            {
                if (value is not long integer)
                    throw new ArgumentException("Enter an integer.", nameof(value));
                var field = ReadField(name, type, start);
                field.IntegerValue = integer;
                byte[] data = getData().ToArray();
                field.WriteTo(data);
                setData(data);
            }));
        offset += width;
    }

    internal void AddConversionField(string name, DataType type, int offset) => layout.Add((name, type, offset));
}

public sealed class SaveFileFieldsConverter : ExpandableObjectConverter
{
    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes) =>
        value is SaveFileFields fields ? fields.Properties : base.GetProperties(context, value, attributes);
}
