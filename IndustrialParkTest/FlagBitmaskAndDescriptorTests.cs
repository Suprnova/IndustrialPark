using HipHopFile;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.ComponentModel;
using System.Reflection;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class FlagBitmaskAndDescriptorTests
{
    private static readonly FieldInfo FlagBitmaskPropertiesField =
        typeof(FlagBitmask).GetField("_properties", BindingFlags.Instance | BindingFlags.NonPublic);

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void FlagBitmask_LazilyMaterializesPropertiesOnlyWhenInspected(int bitSize)
    {
        Assert.NotNull(FlagBitmaskPropertiesField);

        var bitmask = new FlagBitmask(bitSize, "Visible", null, "Solid");
        Assert.Null(FlagBitmaskPropertiesField.GetValue(bitmask));

        // Direct flag writes must not materialize PropertyDescriptors.
        bitmask.FlagValueInt = 0x5u;
        bitmask.FlagValueShort = 0x3;
        bitmask.FlagValueByte = 0x1;
        Assert.Null(FlagBitmaskPropertiesField.GetValue(bitmask));

        PropertyDescriptorCollection first = TypeDescriptor.GetProperties(bitmask);
        Assert.NotNull(FlagBitmaskPropertiesField.GetValue(bitmask));
        Assert.Equal(bitSize, first.Count);

        PropertyDescriptorCollection second = ((ICustomTypeDescriptor)bitmask).GetProperties();
        Assert.Same(first, second);
    }

    [Fact]
    public void FlagBitmask_AssetCreationDoesNotMaterializeFlagDescriptors()
    {
        var plat = new AssetPLAT("LAZY_PLAT", Vector3.Zero, AssetTemplate.Platform);

        Assert.Null(FlagBitmaskPropertiesField.GetValue(plat.VisibilityFlags));
        Assert.Null(FlagBitmaskPropertiesField.GetValue(plat.Flag0A));
        Assert.Null(FlagBitmaskPropertiesField.GetValue(plat.SolidityFlags));
        Assert.Null(FlagBitmaskPropertiesField.GetValue(plat.PlatformFlags));
        Assert.Null(FlagBitmaskPropertiesField.GetValue(plat.Motion.MotionFlags));
        Assert.False(typeof(DynamicTypeDescriptor).IsAssignableFrom(typeof(FlagBitmask)));
    }

    [Fact]
    public void FlagBitmask_ReadsAndWritesByteShortIntAndFormatsHex()
    {
        var byteFlags = new FlagBitmask(8);
        Assert.Equal("00", byteFlags.ToString());
        byteFlags.FlagValueByte = 0xA5;
        Assert.Equal((byte)0xA5, byteFlags.FlagValueByte);
        Assert.Equal(0xA5u, byteFlags.FlagValueInt);
        Assert.Equal("A5", byteFlags.ToString());

        var shortFlags = new FlagBitmask(16);
        Assert.Equal("0000", shortFlags.ToString());
        shortFlags.FlagValueShort = 0x0F1E;
        Assert.Equal((ushort)0x0F1E, shortFlags.FlagValueShort);
        Assert.Equal(0x0F1Eu, shortFlags.FlagValueInt);
        Assert.Equal("0F1E", shortFlags.ToString());

        var intFlags = new FlagBitmask(32);
        Assert.Equal("00000000", intFlags.ToString());
        intFlags.FlagValueInt = 0x80000001u;
        Assert.Equal(0x80000001u, intFlags.FlagValueInt);
        Assert.Equal("80000001", intFlags.ToString());

        // Writing FlagValueByte or FlagValueShort clears upper bits as before.
        intFlags.FlagValueShort = 0x1234;
        Assert.Equal(0x00001234u, intFlags.FlagValueInt);
        intFlags.FlagValueByte = 0x56;
        Assert.Equal(0x00000056u, intFlags.FlagValueInt);
    }

    [Fact]
    public void FlagBitmask_PropertyDescriptorParityWithNamesDefaultsAndMutations()
    {
        var bitmask = new FlagBitmask(16, "Enabled", null, "Locked", "");
        bitmask.FlagValueShort = 0b0000_0000_0000_0101; // bits 0 and 2

        var converter = TypeDescriptor.GetConverter(bitmask);
        Assert.IsType<ExpandableObjectConverter>(converter);
        Assert.Equal("0005", converter.ConvertToString(bitmask));

        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(bitmask);
        Assert.Equal(16, props.Count);

        PropertyDescriptor bit0 = props["Flag_0"];
        PropertyDescriptor bit1 = props["Flag_1"];
        PropertyDescriptor bit2 = props["Flag_2"];
        PropertyDescriptor bit3 = props["Flag_3"];
        PropertyDescriptor bit15 = props["Flag_15"];

        Assert.NotNull(bit0);
        Assert.NotNull(bit1);
        Assert.NotNull(bit2);
        Assert.NotNull(bit3);
        Assert.NotNull(bit15);

        Assert.Equal("Enabled", bit0.DisplayName);
        Assert.Equal("Flag 01", bit1.DisplayName);
        Assert.Equal("Locked", bit2.DisplayName);
        Assert.Equal("Flag_3", bit3.DisplayName);
        Assert.Equal("Flag 15", bit15.DisplayName);

        foreach (PropertyDescriptor prop in props)
        {
            Assert.Equal(typeof(bool), prop.PropertyType);
            Assert.Equal(typeof(FlagBitmask), prop.ComponentType);
            Assert.False(prop.IsReadOnly);
            Assert.True(prop.CanResetValue(bitmask));
            Assert.False(prop.ShouldSerializeValue(bitmask));
            var defaultAttr = Assert.IsType<DefaultValueAttribute>(prop.Attributes[typeof(DefaultValueAttribute)]);
            Assert.Equal(false, defaultAttr.Value);
            Assert.Same(bitmask, ((ICustomTypeDescriptor)bitmask).GetPropertyOwner(prop));
        }

        Assert.Equal(true, bit0.GetValue(bitmask));
        Assert.Equal(false, bit1.GetValue(bitmask));
        Assert.Equal(true, bit2.GetValue(bitmask));

        bit1.SetValue(bitmask, true);
        Assert.Equal((ushort)0b0111, bitmask.FlagValueShort);
        Assert.Equal("0007", bitmask.ToString());

        bit15.SetValue(bitmask, true);
        Assert.Equal((ushort)0x8007, bitmask.FlagValueShort);
        Assert.Equal("8007", bitmask.ToString());

        bit2.ResetValue(bitmask);
        Assert.Equal(false, bit2.GetValue(bitmask));
        Assert.Equal((ushort)0x8003, bitmask.FlagValueShort);
        Assert.Equal("8003", bitmask.ToString());
    }

    [Fact]
    public void DynamicTypeDescriptor_FromComponentBindsInPlaceWithoutSecondAllocation()
    {
        var host = new LazyHost();
        var descriptor = new DynamicTypeDescriptor(typeof(LazyHost));
        DynamicTypeDescriptor bound = descriptor.FromComponent(host);

        Assert.Same(descriptor, bound);
        Assert.Same(host, descriptor.Component);
        Assert.Equal(0, host.GetterCalls);

        PropertyDescriptor prop = descriptor.Properties[nameof(LazyHost.Computed)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(prop);
        Assert.Equal(99, prop.GetValue(host));
        Assert.Equal(1, host.GetterCalls);
    }

    [Fact]
    public void DynamicTypeDescriptor_InPlaceRemovalHandlesSingleAndCategoryRemovals()
    {
        var descriptor = new DynamicTypeDescriptor(typeof(CategorizedHost));
        Assert.Equal(4, descriptor.Properties.Count);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Alpha1)]);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Alpha2)]);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Beta1)]);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Beta2)]);

        PropertyDescriptorCollection beforeNoOp = descriptor.Properties;
        descriptor.RemoveProperty("DoesNotExist");
        Assert.Same(beforeNoOp, descriptor.Properties);
        Assert.Equal(4, descriptor.Properties.Count);

        descriptor.RemoveProperty(nameof(CategorizedHost.Beta1));
        Assert.Equal(3, descriptor.Properties.Count);
        Assert.Null(descriptor.Properties[nameof(CategorizedHost.Beta1)]);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Beta2)]);

        descriptor.RemovePropertiesByCategory("Alpha");
        Assert.Equal(1, descriptor.Properties.Count);
        Assert.Null(descriptor.Properties[nameof(CategorizedHost.Alpha1)]);
        Assert.Null(descriptor.Properties[nameof(CategorizedHost.Alpha2)]);
        Assert.NotNull(descriptor.Properties[nameof(CategorizedHost.Beta2)]);

        // Metadata cache must remain isolated for subsequent instances.
        var fresh = new DynamicTypeDescriptor(typeof(CategorizedHost));
        Assert.Equal(4, fresh.Properties.Count);
        Assert.NotNull(fresh.Properties[nameof(CategorizedHost.Alpha1)]);
        Assert.NotNull(fresh.Properties[nameof(CategorizedHost.Beta1)]);
    }

    [Fact]
    public void DynamicTypeDescriptor_PreservesAssetVoluPropertyReplacement()
    {
        var volu = new AssetVOLU("TEST_VOLU", Vector3.Zero, AssetTemplate.Volume_Box);
        volu.SetGame(GameVersion.N100F);
        volu.UnknownInt34 = 1234;

        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(volu);
        Assert.Same(volu, descriptor.Component);
        Assert.Null(descriptor.Properties[nameof(AssetVOLU.QuickCullData)]);
        Assert.Null(descriptor.Properties[nameof(AssetVOLU.BoundMatrix)]);

        PropertyDescriptor ptrProp = descriptor.Properties[nameof(AssetVOLU.UnknownInt34)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(ptrProp);
        Assert.Equal("Bound Matrix Pointer", ptrProp.DisplayName);
        Assert.Equal("Stored pointer to the bound's transformation matrix.", ptrProp.Description);
        Assert.Equal(1234, ptrProp.GetValue(volu));

        ptrProp.SetValue(volu, 5678);
        Assert.Equal(5678, volu.UnknownInt34);
    }

    [Fact]
    public void AssetPlatAndMotion_CacheDescriptorsAndRefreshOnReassignment()
    {
        var plat = new AssetPLAT("CACHED_PLAT", Vector3.Zero, AssetTemplate.Platform);

        DynamicTypeDescriptor firstSpecific = plat.PlatformSpecificDescriptor;
        DynamicTypeDescriptor secondSpecific = plat.PlatformSpecificDescriptor;
        Assert.NotNull(firstSpecific);
        Assert.Same(firstSpecific, secondSpecific);
        Assert.Same(plat.PlatformSpecific, firstSpecific.Component);

        var newSpecific = new PlatSpecific_Springboard(plat.game);
        plat.PlatformSpecific = newSpecific;
        DynamicTypeDescriptor refreshedSpecific = plat.PlatformSpecificDescriptor;
        Assert.NotSame(firstSpecific, refreshedSpecific);
        Assert.Same(newSpecific, refreshedSpecific.Component);
        Assert.Same(refreshedSpecific, plat.PlatformSpecificDescriptor);

        DynamicTypeDescriptor firstMotion = plat.MotionDescriptor;
        DynamicTypeDescriptor secondMotion = plat.MotionDescriptor;
        Assert.NotNull(firstMotion);
        Assert.Same(firstMotion, secondMotion);
        Assert.Same(plat.Motion, firstMotion.Component);

        var newMotion = new Motion_Mechanism(plat.game);
        plat.Motion = newMotion;
        DynamicTypeDescriptor refreshedMotion = plat.MotionDescriptor;
        Assert.NotSame(firstMotion, refreshedMotion);
        Assert.Same(newMotion, refreshedMotion.Component);
        Assert.Same(refreshedMotion, plat.MotionDescriptor);

        plat.PlatformSpecific = null;
        plat.Motion = null;
        Assert.Null(plat.PlatformSpecificDescriptor);
        Assert.Null(plat.MotionDescriptor);
    }

    [Fact]
    public void DynamicTypeDescriptor_PrunedSurfaceExcludesRemovedMembers()
    {
        const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        Type dtd = typeof(DynamicTypeDescriptor);
        Type dp = typeof(DynamicTypeDescriptor.DynamicProperty);

        Assert.Null(dtd.GetMethod("DFD_FromComponent", AllMembers));
        Assert.Null(dtd.GetMethod("GetPropertyValue", AllMembers));
        Assert.Null(dtd.GetMethod("SetPropertyValue", AllMembers));
        Assert.Null(dtd.GetProperty("ClassName", AllMembers));
        Assert.Null(dtd.GetProperty("ComponentName", AllMembers));

        MethodInfo[] addPropertyOverloads = Array.FindAll(dtd.GetMethods(AllMembers), m => m.Name == "AddProperty");
        MethodInfo singleAddProperty = Assert.Single(addPropertyOverloads);
        Assert.Equal([typeof(PropertyDescriptor)], Array.ConvertAll(singleAddProperty.GetParameters(), p => p.ParameterType));

        Assert.Null(dp.GetNestedType("InvalidatingAttributeList", AllMembers));
        Assert.Null(dp.GetProperty("AttributesList", AllMembers));
        Assert.Null(dp.GetMethod("EnsureAttributesList", AllMembers));
        Assert.Null(dp.GetMethod("RemoveAttributesOfType", AllMembers));
        Assert.Null(dp.GetMethod("SetCategory", AllMembers));
        Assert.Null(dp.GetMethod("SetDescription", AllMembers));
        Assert.Null(dp.GetMethod("SetDisplayName", AllMembers));
        Assert.Null(dp.GetMethod("SetBrowsable", AllMembers));
        Assert.Null(dp.GetMethod("SetIsReadOnly", AllMembers));
        Assert.Null(dp.GetMethod("SetEditor", AllMembers));
    }

    private sealed class LazyHost
    {
        public int GetterCalls { get; private set; }

        public int Computed
        {
            get
            {
                GetterCalls++;
                return 99;
            }
        }
    }

    private sealed class CategorizedHost
    {
        [Category("Alpha")]
        public int Alpha1 { get; set; }

        [Category("Alpha")]
        public int Alpha2 { get; set; }

        [Category("Beta")]
        public int Beta1 { get; set; }

        [Category("Beta")]
        public int Beta2 { get; set; }
    }
}
