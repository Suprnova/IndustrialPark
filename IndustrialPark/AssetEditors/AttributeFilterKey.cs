using System;
using System.ComponentModel;

namespace IndustrialPark.AssetEditors;

internal readonly struct AttributeFilterKey : IEquatable<AttributeFilterKey>
{
    private enum FilterKind : byte
    {
        Unfiltered = 0,
        BrowsableYes = 1,
        Custom = 2,
    }

    private readonly FilterKind kind;
    private readonly Attribute[] attributes;
    private readonly int hashCode;

    public static AttributeFilterKey Unfiltered => new(FilterKind.Unfiltered, null, 0);
    public static AttributeFilterKey BrowsableYes => new(FilterKind.BrowsableYes, null, 1);

    private AttributeFilterKey(FilterKind kind, Attribute[] attributes, int hashCode)
    {
        this.kind = kind;
        this.attributes = attributes;
        this.hashCode = hashCode;
    }

    public bool IsUnfiltered => kind == FilterKind.Unfiltered;
    public bool IsBrowsableYes => kind == FilterKind.BrowsableYes;
    public Attribute[] Attributes => attributes;

    public static AttributeFilterKey Create(Attribute[] attributes)
    {
        if (attributes == null || attributes.Length == 0)
            return Unfiltered;

        if (attributes.Length == 1)
        {
            Attribute single = attributes[0];
            if (single == null)
                return Unfiltered;
            if (single is BrowsableAttribute browsable && browsable.Browsable)
                return BrowsableYes;

            var singleCopy = new[] { single };
            return new AttributeFilterKey(FilterKind.Custom, singleCopy, ComputeHashCode(singleCopy));
        }

        int nonNullCount = 0;
        Attribute onlyAttribute = null;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attr = attributes[i];
            if (attr != null)
            {
                nonNullCount++;
                onlyAttribute = attr;
            }
        }

        if (nonNullCount == 0)
            return Unfiltered;

        if (nonNullCount == 1 && onlyAttribute is BrowsableAttribute singleBrowsable && singleBrowsable.Browsable)
            return BrowsableYes;

        var copy = new Attribute[nonNullCount];
        int dest = 0;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attr = attributes[i];
            if (attr != null)
                copy[dest++] = attr;
        }

        return new AttributeFilterKey(FilterKind.Custom, copy, ComputeHashCode(copy));
    }

    private static int ComputeHashCode(Attribute[] attributes)
    {
        var hash = new HashCode();
        hash.Add((byte)FilterKind.Custom);
        for (int i = 0; i < attributes.Length; i++)
            hash.Add(attributes[i]);
        return hash.ToHashCode();
    }

    public bool Equals(AttributeFilterKey other)
    {
        if (kind != other.kind)
            return false;

        if (kind != FilterKind.Custom)
            return true;

        if (hashCode != other.hashCode)
            return false;

        Attribute[] left = attributes;
        Attribute[] right = other.attributes;
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null || left.Length != right.Length)
            return false;

        for (int i = 0; i < left.Length; i++)
        {
            if (!Equals(left[i], right[i]))
                return false;
        }

        return true;
    }

    public override bool Equals(object obj) => obj is AttributeFilterKey other && Equals(other);

    public override int GetHashCode() => hashCode;
}
