using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Numerics;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public sealed class EvilHopCollectionEditorEnhancementTests
{
    [Fact]
    public void Vector3Wrapper_ExposesEditablePropertiesAndReadableToString()
    {
        var wrapper = new Vector3Wrapper(new Vector3(1.5f, -2.25f, 3.75f));
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(wrapper);

        Assert.NotEmpty(props);
        Assert.NotNull(props[nameof(Vector3Wrapper.X)]);
        Assert.NotNull(props[nameof(Vector3Wrapper.Y)]);
        Assert.NotNull(props[nameof(Vector3Wrapper.Z)]);
        Assert.False(props[nameof(Vector3Wrapper.X)].IsReadOnly);
        Assert.False(props[nameof(Vector3Wrapper.Y)].IsReadOnly);
        Assert.False(props[nameof(Vector3Wrapper.Z)].IsReadOnly);

        props[nameof(Vector3Wrapper.X)].SetValue(wrapper, 10f);
        props[nameof(Vector3Wrapper.Y)].SetValue(wrapper, 20f);
        props[nameof(Vector3Wrapper.Z)].SetValue(wrapper, 30f);

        Assert.Equal(new Vector3(10f, 20f, 30f), wrapper.ToVector3());
        Assert.Equal("(10, 20, 30)", wrapper.ToString());
    }

    [Fact]
    public void PrimitiveValueWrapper_ExposesEditableValueAndReadableToString()
    {
        var intWrapper = new PrimitiveValueWrapper<ushort>(42);
        PropertyDescriptorCollection intProps = TypeDescriptor.GetProperties(intWrapper);
        Assert.NotEmpty(intProps);
        PropertyDescriptor valueProp = intProps[nameof(PrimitiveValueWrapper<ushort>.Value)];
        Assert.NotNull(valueProp);
        Assert.False(valueProp.IsReadOnly);

        valueProp.SetValue(intWrapper, (ushort)99);
        Assert.Equal((ushort)99, intWrapper.Value);
        Assert.Equal("99", intWrapper.ToString());

        var boolWrapper = new PrimitiveValueWrapper<bool>(true);
        Assert.NotEmpty(TypeDescriptor.GetProperties(boolWrapper));
        Assert.Equal("True", boolWrapper.ToString());

        var enumWrapper = new PrimitiveValueWrapper<DiscoFloorAsset.TileState>(DiscoFloorAsset.TileState.On);
        Assert.NotEmpty(TypeDescriptor.GetProperties(enumWrapper));
        Assert.Equal("On", enumWrapper.ToString());
    }

    [Fact]
    public void WrapForEditingAndApplyEditedResult_RoundTripsVector3AcrossArrayListAndImmutableArray()
    {
        // 1. Vector3[]
        Vector3[] sourceArray = [new Vector3(1, 2, 3), new Vector3(4, 5, 6)];
        Array wrappedArray = AssetPropertyCollectionEditor.WrapForEditing(sourceArray);
        var wrappers = Assert.IsType<Vector3Wrapper[]>(wrappedArray);
        Assert.Equal(2, wrappers.Length);
        foreach (Vector3Wrapper item in wrappers)
            Assert.NotEmpty(TypeDescriptor.GetProperties(item));

        wrappers[0].X = 11f;
        wrappers[1].Z = 66f;

        object appliedArray = AssetPropertyCollectionEditor.ApplyEditedResult(wrappers, typeof(Vector3), sourceArray, out bool mutatedArray);
        Assert.False(mutatedArray);
        Assert.Equal([new Vector3(11, 2, 3), new Vector3(4, 5, 66)], Assert.IsType<Vector3[]>(appliedArray));

        // 2. IList<Vector3> (in-place mutation)
        var sourceList = new List<Vector3> { new Vector3(7, 8, 9) };
        Array copiedList = AssetPropertyCollectionEditor.CopyToTypedArray(sourceList, typeof(Vector3));
        var wrappedList = Assert.IsType<Vector3Wrapper[]>(AssetPropertyCollectionEditor.WrapForEditing(copiedList));
        wrappedList[0].Y = 88f;

        object appliedList = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedList, typeof(Vector3), sourceList, out bool mutatedList);
        Assert.True(mutatedList);
        Assert.Same(sourceList, appliedList);
        Assert.Equal([new Vector3(7, 88, 9)], sourceList);

        // 3. ImmutableArray<Vector3>
        ImmutableArray<Vector3> sourceImmutable = ImmutableArray.Create(new Vector3(-1, -2, -3));
        Array copiedImm = AssetPropertyCollectionEditor.CopyToTypedArray(sourceImmutable, typeof(Vector3));
        var wrappedImm = Assert.IsType<Vector3Wrapper[]>(AssetPropertyCollectionEditor.WrapForEditing(copiedImm));
        wrappedImm[0].Z = -33f;

        object appliedImm = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedImm, typeof(Vector3), sourceImmutable, out bool mutatedImm);
        Assert.False(mutatedImm);
        var resultImm = Assert.IsType<ImmutableArray<Vector3>>(appliedImm);
        Assert.Equal([new Vector3(-1, -2, -33)], resultImm.ToArray());
    }

    [Fact]
    public void WrapForEditingAndApplyEditedResult_RoundTripsPrimitivesAcrossArrayListAndImmutableArray()
    {
        // 1. float[]
        float[] sourceArray = [1.25f, 2.5f];
        var wrappedFloats = Assert.IsType<PrimitiveValueWrapper<float>[]>(AssetPropertyCollectionEditor.WrapForEditing(sourceArray));
        foreach (var item in wrappedFloats)
            Assert.NotEmpty(TypeDescriptor.GetProperties(item));
        wrappedFloats[1].Value = 9.75f;

        object appliedArray = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedFloats, typeof(float), sourceArray, out bool mutatedArray);
        Assert.False(mutatedArray);
        Assert.Equal([1.25f, 9.75f], Assert.IsType<float[]>(appliedArray));

        // 2. IList<short> (in-place mutation)
        var sourceList = new List<short> { -10, 20 };
        Array copiedList = AssetPropertyCollectionEditor.CopyToTypedArray(sourceList, typeof(short));
        var wrappedShorts = Assert.IsType<PrimitiveValueWrapper<short>[]>(AssetPropertyCollectionEditor.WrapForEditing(copiedList));
        foreach (var item in wrappedShorts)
            Assert.NotEmpty(TypeDescriptor.GetProperties(item));
        wrappedShorts[0].Value = 321;

        object appliedList = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedShorts, typeof(short), sourceList, out bool mutatedList);
        Assert.True(mutatedList);
        Assert.Same(sourceList, appliedList);
        Assert.Equal([(short)321, (short)20], sourceList);

        // 3. ImmutableArray<ushort>
        ImmutableArray<ushort> sourceImm = ImmutableArray.Create<ushort>(5, 10);
        Array copiedImm = AssetPropertyCollectionEditor.CopyToTypedArray(sourceImm, typeof(ushort));
        var wrappedUShorts = Assert.IsType<PrimitiveValueWrapper<ushort>[]>(AssetPropertyCollectionEditor.WrapForEditing(copiedImm));
        foreach (var item in wrappedUShorts)
            Assert.NotEmpty(TypeDescriptor.GetProperties(item));
        wrappedUShorts[0].Value = 55;

        object appliedImm = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedUShorts, typeof(ushort), sourceImm, out bool mutatedImm);
        Assert.False(mutatedImm);
        Assert.Equal([(ushort)55, (ushort)10], Assert.IsType<ImmutableArray<ushort>>(appliedImm).ToArray());

        // 4. ImmutableArray<bool>
        ImmutableArray<bool> sourceBools = ImmutableArray.Create(false, true);
        Array copiedBools = AssetPropertyCollectionEditor.CopyToTypedArray(sourceBools, typeof(bool));
        var wrappedBools = Assert.IsType<PrimitiveValueWrapper<bool>[]>(AssetPropertyCollectionEditor.WrapForEditing(copiedBools));
        wrappedBools[0].Value = true;

        object appliedBools = AssetPropertyCollectionEditor.ApplyEditedResult(wrappedBools, typeof(bool), sourceBools, out bool mutatedBools);
        Assert.False(mutatedBools);
        Assert.Equal([true, true], Assert.IsType<ImmutableArray<bool>>(appliedBools).ToArray());
    }

    [Fact]
    public void GetFormTitle_DisplaysCleanTitlesForWrappers()
    {
        Assert.Equal("Asset ID Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(AssetIdWrapper)));
        Assert.Equal("Vector3 Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(Vector3Wrapper)));
        Assert.Equal("Single Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(PrimitiveValueWrapper<float>)));
        Assert.Equal("UInt16 Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(PrimitiveValueWrapper<ushort>)));
        Assert.Equal("Boolean Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(PrimitiveValueWrapper<bool>)));
        Assert.DoesNotContain("Wrapper", CollectionEditorCoordinator.GetFormTitle(typeof(Vector3Wrapper)));
        Assert.DoesNotContain("Wrapper", CollectionEditorCoordinator.GetFormTitle(typeof(PrimitiveValueWrapper<int>)));
    }

    [Fact]
    public void ClipboardJson_RoundTripsConcreteUIMotionCommandSubtypes()
    {
        UIMotionCommand[] commands =
        [
            new UIMotionCommand.Move { StartTime = 0.25f, EndTime = 1.5f, DistanceX = 100f, DistanceY = 200f },
            new UIMotionCommand.Scale { StartTime = 0.5f, EndTime = 2.0f, AmountX = 64f, AmountY = 32f },
            new UIMotionCommand.Rotate { StartTime = 1.0f, EndTime = 2.5f, Rotation = 90f },
            new UIMotionCommand.Opacity { StartTime = 0.1f, EndTime = 0.9f, EndOpacity = 128 },
            new UIMotionCommand.AbsoluteScale { StartTime = 0.2f, EndTime = 0.8f, EndX = 10f, EndY = 20f },
            new UIMotionCommand.Brightness { StartTime = 0.3f, EndTime = 0.7f, EndBrightness = 200 },
            new UIMotionCommand.Color { StartTime = 0.4f, EndTime = 0.6f, EndColor = new EvilHop.Primitives.Rgb(255, 128, 64) },
            new UIMotionCommand.UVScroll { StartTime = 0.0f, EndTime = 3.0f, AmountU = 1.25f, AmountV = -0.5f }
        ];

        string json = CollectionEditorCoordinator.SerializeItemsForClipboard(typeof(UIMotionCommand), commands);
        List<object> pasted = CollectionEditorCoordinator.DeserializeItemsFromClipboard(typeof(UIMotionCommand), GameVersion.BFBB, json);

        Assert.Equal(commands.Length, pasted.Count);
        var move = Assert.IsType<UIMotionCommand.Move>(pasted[0]);
        Assert.Equal(100f, move.DistanceX);
        Assert.Equal(200f, move.DistanceY);

        var scale = Assert.IsType<UIMotionCommand.Scale>(pasted[1]);
        Assert.Equal(64f, scale.AmountX);
        Assert.Equal(32f, scale.AmountY);

        var rotate = Assert.IsType<UIMotionCommand.Rotate>(pasted[2]);
        Assert.Equal(90f, rotate.Rotation);

        var opacity = Assert.IsType<UIMotionCommand.Opacity>(pasted[3]);
        Assert.Equal((byte)128, opacity.EndOpacity);

        var absScale = Assert.IsType<UIMotionCommand.AbsoluteScale>(pasted[4]);
        Assert.Equal(10f, absScale.EndX);
        Assert.Equal(20f, absScale.EndY);

        var brightness = Assert.IsType<UIMotionCommand.Brightness>(pasted[5]);
        Assert.Equal((byte)200, brightness.EndBrightness);

        var color = Assert.IsType<UIMotionCommand.Color>(pasted[6]);
        Assert.Equal(new EvilHop.Primitives.Rgb(255, 128, 64), color.EndColor);

        var uvScroll = Assert.IsType<UIMotionCommand.UVScroll>(pasted[7]);
        Assert.Equal(1.25f, uvScroll.AmountU);
        Assert.Equal(-0.5f, uvScroll.AmountV);
    }

    [Fact]
    public void ClipboardJson_RoundTripsConcreteSoundHeaderSubtypes()
    {
        var dsp = new SoundInfoAsset.DspHeader
        {
            SoundAssetId = new AssetId(0x11223344u),
            SampleRate = 32000,
            SampleCount = 1024,
            IsLooped = true
        };
        var wave = new SoundInfoAsset.WaveHeader
        {
            SoundAssetId = new AssetId(0x22334455u),
            SampleRate = 44100,
            ChannelCount = 2,
            BitsPerSample = 16
        };
        var vag = new SoundInfoAsset.VagHeader
        {
            SoundAssetId = new AssetId(0x33445566u),
            SampleRate = 22050,
            DataSize = 4096
        };

        string json = CollectionEditorCoordinator.SerializeItemsForClipboard(
            typeof(SoundInfoAsset.SoundHeader),
            [dsp, wave, vag]);

        List<object> pasted = CollectionEditorCoordinator.DeserializeItemsFromClipboard(
            typeof(SoundInfoAsset.SoundHeader),
            GameVersion.BFBB,
            json);

        Assert.Equal(3, pasted.Count);

        var pastedDsp = Assert.IsType<SoundInfoAsset.DspHeader>(pasted[0]);
        Assert.Equal(0x11223344u, pastedDsp.SoundAssetId.Value);
        Assert.Equal(32000u, pastedDsp.SampleRate);
        Assert.True(pastedDsp.IsLooped);

        var pastedWave = Assert.IsType<SoundInfoAsset.WaveHeader>(pasted[1]);
        Assert.Equal(0x22334455u, pastedWave.SoundAssetId.Value);
        Assert.Equal(44100u, pastedWave.SampleRate);
        Assert.Equal((ushort)2, pastedWave.ChannelCount);

        var pastedVag = Assert.IsType<SoundInfoAsset.VagHeader>(pasted[2]);
        Assert.Equal(0x33445566u, pastedVag.SoundAssetId.Value);
        Assert.Equal(22050u, pastedVag.SampleRate);
        Assert.Equal(4096u, pastedVag.DataSize);
    }

    [Fact]
    public void ClipboardJson_RejectsUntrustedNonAllowlistedTypePayloads()
    {
        const string maliciousPayload =
            "[{\"$type\":\"System.Diagnostics.Process, System.Diagnostics.Process\",\"StartInfo\":{}}]";

        Assert.Throws<JsonSerializationException>((Action)(() =>
            CollectionEditorCoordinator.DeserializeItemsFromClipboard(typeof(UIMotionCommand), GameVersion.BFBB, maliciousPayload)));

        Assert.Throws<JsonSerializationException>((Action)(() =>
            CollectionEditorCoordinator.DeserializeItemsFromClipboard(typeof(SoundInfoAsset.SoundHeader), GameVersion.BFBB, maliciousPayload)));

        const string nonAllowlistedEvilHopType =
            "[{\"$type\":\"EvilHop.Assets.PortalAsset, EvilHop\"}]";

        Assert.Throws<JsonSerializationException>((Action)(() =>
            CollectionEditorCoordinator.DeserializeItemsFromClipboard(typeof(UIMotionCommand), GameVersion.BFBB, nonAllowlistedEvilHopType)));
    }

    [Fact]
    public void ClipboardJson_SerializesCutsceneTableEntryWithoutReferenceLoopException()
    {
        var entry = new CutsceneTableEntry
        {
            SoundLeft = "LEFT_SFX",
            SoundRight = "RIGHT_SFX"
        };

        string json = CollectionEditorCoordinator.SerializeItemsForClipboard(typeof(CutsceneTableEntry), [entry]);
        Assert.False(string.IsNullOrWhiteSpace(json));
        Assert.DoesNotContain("\"Physical\"", json, StringComparison.Ordinal);

        List<object> pasted = CollectionEditorCoordinator.DeserializeItemsFromClipboard(typeof(CutsceneTableEntry), GameVersion.BFBB, json);
        var pastedEntry = Assert.IsType<CutsceneTableEntry>(Assert.Single(pasted));
        Assert.Equal("LEFT_SFX", pastedEntry.SoundLeft);
        Assert.Equal("RIGHT_SFX", pastedEntry.SoundRight);
    }

    [Fact]
    public void CreateItemFactory_SoundHeader_CreatesPlatformSpecificSubtypeAndSupportsFallbacks()
    {
        // Explicit platform context
        Assert.IsType<SoundInfoAsset.DspHeader>(
            CollectionEditorCoordinator.CreateItemFactory(typeof(SoundInfoAsset.SoundHeader), GameVersion.BFBB, platform: Platform.GameCube)());
        Assert.IsType<SoundInfoAsset.WaveHeader>(
            CollectionEditorCoordinator.CreateItemFactory(typeof(SoundInfoAsset.SoundHeader), GameVersion.BFBB, platform: Platform.Xbox)());
        Assert.IsType<SoundInfoAsset.VagHeader>(
            CollectionEditorCoordinator.CreateItemFactory(typeof(SoundInfoAsset.SoundHeader), GameVersion.BFBB, platform: Platform.PlayStation2)());

        // Inferred from existing items when platform is null
        Assert.IsType<SoundInfoAsset.DspHeader>(
            CollectionEditorCoordinator.CreateItemFactory(
                typeof(SoundInfoAsset.SoundHeader),
                GameVersion.BFBB,
                existingItems: new SoundInfoAsset.SoundHeader[] { new SoundInfoAsset.DspHeader() })());
        Assert.IsType<SoundInfoAsset.WaveHeader>(
            CollectionEditorCoordinator.CreateItemFactory(
                typeof(SoundInfoAsset.SoundHeader),
                GameVersion.BFBB,
                existingItems: new SoundInfoAsset.SoundHeader[] { new SoundInfoAsset.WaveHeader() })());
        Assert.IsType<SoundInfoAsset.VagHeader>(
            CollectionEditorCoordinator.CreateItemFactory(
                typeof(SoundInfoAsset.SoundHeader),
                GameVersion.BFBB,
                existingItems: new SoundInfoAsset.SoundHeader[] { new SoundInfoAsset.VagHeader() })());

        // Enum picker fallback when neither platform nor existing items are available
        Type requestedEnumType = null;
        var pickerFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(SoundInfoAsset.SoundHeader),
            GameVersion.BFBB,
            enumChooser: (enumType, _) =>
            {
                requestedEnumType = enumType;
                return (Platform.PlayStation2, true);
            });
        Assert.IsType<SoundInfoAsset.VagHeader>(pickerFactory());
        Assert.Equal(typeof(Platform), requestedEnumType);

        // Cancelled picker returns null without throwing
        var cancelledFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(SoundInfoAsset.SoundHeader),
            GameVersion.BFBB,
            enumChooser: (_, _) => (null, false));
        Assert.Null(cancelledFactory());
    }

    [Fact]
    public void ResolvePlatform_ResolvesFromAssetHostAndLinkContextProvider()
    {
        var soundInfo = new SoundInfoAsset { Id = new AssetId(0x12345678u) };
        var host = AssetHost.FromEvilHop(soundInfo, GameVersion.BFBB, Platform.GameCube);

        Assert.Equal(Platform.GameCube, AssetPropertyCollectionEditor.ResolvePlatform(host));

        var linkProvider = new HostLinkContextProvider(host);
        var serviceProvider = new DictionaryServiceProvider().Register<ILinkContextProvider>(linkProvider);
        Assert.Equal(Platform.GameCube, AssetPropertyCollectionEditor.ResolvePlatform(soundInfo, serviceProvider));
        Assert.Null(AssetPropertyCollectionEditor.ResolvePlatform(soundInfo));
    }

    [Fact]
    public void FixedLengthImmutableArrayProperties_ExposeFixedLengthCollectionOptionsAttribute()
    {
        AssetMetadataRegistration.EnsureRegistered();

        (Type Owner, string Property)[] fixedLengthProperties =
        [
            (typeof(AttackTableAsset.State), nameof(AttackTableAsset.State.HitBones)),
            (typeof(AttackTableAsset.State), nameof(AttackTableAsset.State.EffectBonesOutside)),
            (typeof(AttackTableAsset.State), nameof(AttackTableAsset.State.EffectBonesInside)),
            (typeof(TaskBoxDynamicAsset), nameof(TaskBoxDynamicAsset.Stages)),
            (typeof(AnimationListAsset), nameof(AnimationListAsset.Ids)),
            (typeof(AnimationListAsset), nameof(AnimationListAsset.HasPhysics)),
            (typeof(CutsceneManagerAsset), nameof(CutsceneManagerAsset.EmitterCues)),
            (typeof(PlatformMotion.Springboard), nameof(PlatformMotion.Springboard.JumpHeights)),
            (typeof(SurfaceAsset), nameof(SurfaceAsset.TextureAnims)),
            (typeof(SurfaceAsset), nameof(SurfaceAsset.Uvfxs)),
            (typeof(Physical.IAnimationListAsset), nameof(Physical.IAnimationListAsset.StateHashes)),
            (typeof(Physical.IRingControlDynamicAsset), nameof(Physical.IRingControlDynamicAsset.Sounds)),
            (typeof(Physical.ISurfaceAsset), nameof(Physical.ISurfaceAsset.HitDecals)),
            (typeof(EvilHop.Assets.Link), nameof(EvilHop.Assets.Link.Params)),
            (typeof(ScriptAsset.ScriptEvent), nameof(ScriptAsset.ScriptEvent.Param)),
            (typeof(ProgressScriptAsset.ProgressEvent), nameof(ProgressScriptAsset.ProgressEvent.Param))
        ];

        foreach (var (owner, propName) in fixedLengthProperties)
        {
            PropertyDescriptor prop = TypeDescriptor.GetProperties(owner)[propName];
            Assert.NotNull(prop);
            Assert.IsType<AssetPropertyCollectionEditor>(prop.GetEditor(typeof(UITypeEditor)));
            var options = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(
                prop.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
            Assert.False(options.AllowAdd);
            Assert.False(options.AllowRemove);
            Assert.False(options.AllowCopy);
        }
    }

    [Fact]
    public void AssetPropertyCollectionEditor_FixedLengthMetadataAndMultiTargetRollback_PreventInvalidCommits()
    {
        var editor = new AssetPropertyCollectionEditor();

        // 1. Single-target annotated fixed-length ImmutableArray rejects resize read-only with zero setter writes
        var annotatedHost = new AnnotatedFixedLengthHost();
        PropertyDescriptor annotatedProp = TypeDescriptor.GetProperties(annotatedHost)[nameof(AnnotatedFixedLengthHost.FixedValues)];
        Assert.NotNull(annotatedProp);
        var annotatedContext = new SimpleContext(annotatedHost, annotatedProp);

        var resizeProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, _, _) =>
            {
                Assert.Equal(typeof(PrimitiveValueWrapper<int>), elementType);
                return new[] { new PrimitiveValueWrapper<int>(10), new PrimitiveValueWrapper<int>(20) };
            }));

        object original = annotatedHost.FixedValues;
        object result = editor.EditValue(annotatedContext, resizeProvider, original);
        var unchanged = Assert.IsType<ImmutableArray<int>>(result);
        Assert.Equal([1, 2, 3], unchanged.ToArray());
        Assert.Equal([1, 2, 3], annotatedHost.FixedValues.ToArray());
        Assert.Equal(0, annotatedHost.SetterCallCount);

        // Same length (3 elements) -> returns updated values cleanly without premature setter writes
        var editInPlaceLengthProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[]
                {
                    new PrimitiveValueWrapper<int>(10),
                    new PrimitiveValueWrapper<int>(20),
                    new PrimitiveValueWrapper<int>(30)
                }));

        object edited = editor.EditValue(annotatedContext, editInPlaceLengthProvider, original);
        Assert.Equal([10, 20, 30], Assert.IsType<ImmutableArray<int>>(edited).ToArray());
        Assert.Equal(0, annotatedHost.SetterCallCount);

        // 2. Multi-target commit with an unannotated fixed-length setter rolls back gracefully on ArgumentException
        var host1 = new UnannotatedFixedLengthHost();
        var host2 = new UnannotatedFixedLengthHost();
        PropertyDescriptor unannotatedProp = TypeDescriptor.GetProperties(host1)[nameof(UnannotatedFixedLengthHost.FixedValues)];
        Assert.NotNull(unannotatedProp);
        var multiContext = new SimpleContext(new object[] { host1, host2 }, unannotatedProp);

        object multiResult = editor.EditValue(multiContext, resizeProvider, host1.FixedValues);
        Assert.Equal([1, 2, 3], Assert.IsType<ImmutableArray<int>>(multiResult).ToArray());
        Assert.Equal([1, 2, 3], host1.FixedValues.ToArray());
        Assert.Equal([1, 2, 3], host2.FixedValues.ToArray());
    }

    private sealed class AnnotatedFixedLengthHost
    {
        private ImmutableArray<int> fixedValues = ImmutableArray.Create(1, 2, 3);
        public int SetterCallCount { get; private set; }

        [AssetPropertyCollectionOptions(allowAdd: false, allowRemove: false, allowCopy: false)]
        public ImmutableArray<int> FixedValues
        {
            get => fixedValues;
            set
            {
                SetterCallCount++;
                if (value.Length != 3)
                    throw new ArgumentException("FixedValues must contain exactly 3 elements.", nameof(value));
                fixedValues = value;
            }
        }
    }

    private sealed class UnannotatedFixedLengthHost
    {
        private ImmutableArray<int> fixedValues = ImmutableArray.Create(1, 2, 3);

        public ImmutableArray<int> FixedValues
        {
            get => fixedValues;
            set
            {
                if (value.Length != 3)
                    throw new ArgumentException("FixedValues must contain exactly 3 elements.", nameof(value));
                fixedValues = value;
            }
        }
    }

    private sealed class SimpleContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    private sealed class DictionaryServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> services = new();
        public DictionaryServiceProvider Register<T>(T service)
        {
            services[typeof(T)] = service;
            return this;
        }
        public object GetService(Type serviceType) => services.TryGetValue(serviceType, out object service) ? service : null;
    }

    private sealed class FakeCollectionEditorService(Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> callback) : ICollectionEditorService
    {
        public Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options) =>
            callback(game, elementType, items, options);
    }
}
