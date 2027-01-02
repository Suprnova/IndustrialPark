using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.AssetEditors;
using Endianness = IndustrialPark.Other.Endianness;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public sealed class MultiTargetPropertyGridEditorTests
{
    [Fact]
    public void LinkListEditor_MultiAssetEvilHopLinks_SeedsFromFirstTargetClonesPerTargetNotifiesOnceAndPreservesCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var portal1 = new PortalAsset { Id = new AssetId(0x91000001u) };
        portal1.Links.Add(new EvilLink
        {
            SourceEvent = 1,
            DestinationEvent = 2,
            DestinationAssetId = new AssetId(0xA0000001u),
            Params = ImmutableArray.Create<Parameter>(
                new RawParameter([0x12, 0x34, 0x56, 0x78]),
                new FloatParameter(2.5f),
                new AssetIdParameter(new AssetId(0xA0000002u)),
                new IntParameter(-7))
        });

        var portal2 = new PortalAsset { Id = new AssetId(0x91000002u) };
        portal2.Links.Add(new EvilLink
        {
            SourceEvent = 9,
            DestinationEvent = 10,
            DestinationAssetId = new AssetId(0xB0000001u)
        });

        var host1 = AssetHost.FromEvilHop(portal1, GameVersion.BFBB, Platform.GameCube);
        var host2 = AssetHost.FromEvilHop(portal2, GameVersion.BFBB, Platform.GameCube);
        object[] multiSelection = [DynamicTypeDescriptor.Create(portal1), DynamicTypeDescriptor.Create(portal2)];
        PropertyDescriptor linksProp = TypeDescriptor.GetProperties(typeof(PortalAsset))[nameof(EvilBaseAsset.Links)];
        Assert.NotNull(linksProp);

        var context = new SimpleContext(multiSelection, linksProp);
        var notifier = new RecordingChangeNotifier();
        var editor = new LinkListEditor();

        // Cancel -> seeds from portal1, zero mutations, zero notifications
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
            {
                var seeded = Assert.Single(currentLinks);
                Assert.Equal((AssetID)0xA0000001u, seeded.TargetAsset);
                Assert.Equal(LinkParameterKind.Raw, seeded.ParameterKind1);
                Assert.Equal(LinkParameterKind.Float, seeded.ParameterKind2);
                Assert.Equal(LinkParameterKind.AssetId, seeded.ParameterKind3);
                Assert.Equal(LinkParameterKind.Int, seeded.ParameterKind4);
                return null;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal(new AssetId(0xA0000001u), portal1.Links[0].DestinationAssetId);
        Assert.Equal(new AssetId(0xB0000001u), portal2.Links[0].DestinationAssetId);

        // Confirm -> both portals populated with fresh distinct EvilLink instances, parameter subtypes preserved, 1 notification
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
            {
                currentLinks[0].TargetAsset = 0xC0000001u;
                currentLinks[0].Parameter1 = 0xAABBCCDDu;
                return currentLinks;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        editor.EditValue(context, confirmProvider, null);
        Assert.Equal(1, notifier.NotificationCount);
        Assert.Single(portal1.Links);
        Assert.Single(portal2.Links);
        Assert.NotSame(portal1.Links[0], portal2.Links[0]);
        Assert.Equal(new AssetId(0xC0000001u), portal1.Links[0].DestinationAssetId);
        Assert.Equal(new AssetId(0xC0000001u), portal2.Links[0].DestinationAssetId);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, Assert.IsType<RawParameter>(portal1.Links[0].Params[0]).Bytes.ToArray());
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, Assert.IsType<RawParameter>(portal2.Links[0].Params[0]).Bytes.ToArray());
        Assert.Equal(2.5f, Assert.IsType<FloatParameter>(portal2.Links[0].Params[1]).Value);
        Assert.Equal(0xA0000002u, Assert.IsType<AssetIdParameter>(portal2.Links[0].Params[2]).Value.Value);
        Assert.Equal(-7, Assert.IsType<IntParameter>(portal2.Links[0].Params[3]).Value);

        // Mutating portal1's link must not affect portal2's link
        portal1.Links[0].DestinationAssetId = new AssetId(0xDDDDDDD1u);
        Assert.Equal(new AssetId(0xC0000001u), portal2.Links[0].DestinationAssetId);
    }

    [Fact]
    public void LinkListEditor_MultiAssetScriptAndProgressEvents_PopulateAllTargetsWithDistinctInstancesAndSingleNotification()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var editor = new LinkListEditor();

        // 1. ScriptAsset.Events
        {
            var script1 = new ScriptAsset { Id = new AssetId(0x92000001u) };
            script1.Events.Add(new ScriptAsset.ScriptEvent
            {
                Time = 1.25f,
                WidgetId = new AssetId(0x92000010u),
                Enabled = true
            });
            var script2 = new ScriptAsset { Id = new AssetId(0x92000002u) };
            script2.Events.Add(new ScriptAsset.ScriptEvent
            {
                Time = 9.0f,
                WidgetId = new AssetId(0x92000020u),
                Enabled = false
            });

            var host1 = AssetHost.FromEvilHop(script1, GameVersion.ROTU, Platform.GameCube);
            var host2 = AssetHost.FromEvilHop(script2, GameVersion.ROTU, Platform.GameCube);
            object[] multiSelection = [DynamicTypeDescriptor.Create(script1), DynamicTypeDescriptor.Create(script2)];
            PropertyDescriptor eventsProp = TypeDescriptor.GetProperties(typeof(ScriptAsset))[nameof(ScriptAsset.Events)];
            var context = new SimpleContext(multiSelection, eventsProp);
            var notifier = new RecordingChangeNotifier();

            // Cancel
            var cancelProvider = new DictionaryServiceProvider()
                .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
                .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, linkType, _) =>
                {
                    Assert.Equal(LinkType.TimedRotu, linkType);
                    Assert.Equal(1.25f, Assert.Single(currentLinks).Time);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Equal(1.25f, script1.Events[0].Time);
            Assert.Equal(9.0f, script2.Events[0].Time);

            // Confirm
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
                .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
                {
                    currentLinks[0].Time = 3.5f;
                    currentLinks[0].TargetAsset = 0x92000099u;
                    return currentLinks;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            editor.EditValue(context, confirmProvider, null);
            Assert.Equal(1, notifier.NotificationCount);
            Assert.Single(script1.Events);
            Assert.Single(script2.Events);
            Assert.NotSame(script1.Events[0], script2.Events[0]);
            Assert.Equal(3.5f, script1.Events[0].Time);
            Assert.Equal(3.5f, script2.Events[0].Time);
            Assert.Equal(new AssetId(0x92000099u), script2.Events[0].WidgetId);

            script1.Events[0].Time = 99f;
            Assert.Equal(3.5f, script2.Events[0].Time);
        }

        // 2. ProgressScriptAsset.Events
        {
            var progress1 = new ProgressScriptAsset { Id = new AssetId(0x93000001u) };
            progress1.Events.Add(new ProgressScriptAsset.ProgressEvent
            {
                Percent = 0.25f,
                Flags = ProgressScriptAsset.Behavior.Once,
                WidgetId = new AssetId(0x93000010u)
            });
            var progress2 = new ProgressScriptAsset { Id = new AssetId(0x93000002u) };
            progress2.Events.Add(new ProgressScriptAsset.ProgressEvent
            {
                Percent = 0.9f,
                WidgetId = new AssetId(0x93000020u)
            });

            var host1 = AssetHost.FromEvilHop(progress1, GameVersion.Incredibles, Platform.GameCube);
            var host2 = AssetHost.FromEvilHop(progress2, GameVersion.Incredibles, Platform.GameCube);
            object[] multiSelection = [DynamicTypeDescriptor.Create(progress1), DynamicTypeDescriptor.Create(progress2)];
            PropertyDescriptor eventsProp = TypeDescriptor.GetProperties(typeof(ProgressScriptAsset))[nameof(ProgressScriptAsset.Events)];
            var context = new SimpleContext(multiSelection, eventsProp);
            var notifier = new RecordingChangeNotifier();

            // Cancel
            var cancelProvider = new DictionaryServiceProvider()
                .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
                .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, linkType, _) =>
                {
                    Assert.Equal(LinkType.Progress, linkType);
                    Assert.Equal(0.25f, Assert.Single(currentLinks).Time);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Equal(0.25f, progress1.Events[0].Percent);
            Assert.Equal(0.9f, progress2.Events[0].Percent);

            // Confirm
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
                .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
                {
                    currentLinks[0].Time = 0.75f;
                    currentLinks[0].TargetAsset = 0x93000099u;
                    return currentLinks;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            editor.EditValue(context, confirmProvider, null);
            Assert.Equal(1, notifier.NotificationCount);
            Assert.Single(progress1.Events);
            Assert.Single(progress2.Events);
            Assert.NotSame(progress1.Events[0], progress2.Events[0]);
            Assert.Equal(0.75f, progress1.Events[0].Percent);
            Assert.Equal(0.75f, progress2.Events[0].Percent);
            Assert.Equal(new AssetId(0x93000099u), progress2.Events[0].WidgetId);

            progress1.Events[0].Percent = 0.1f;
            Assert.Equal(0.75f, progress2.Events[0].Percent);
        }
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetCollection_ClonesMutableElementsNotifiesOnceAndPreservesCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var shrapnel1 = new ShrapnelAsset { Id = new AssetId(0x94000001u) };
        shrapnel1.Frags.Add(new ShrapnelAsset.Fragment
        {
            Kind = ShrapnelAsset.FragmentKind.Particle,
            Data = [1, 2, 3, 4]
        });
        var shrapnel2 = new ShrapnelAsset { Id = new AssetId(0x94000002u) };
        shrapnel2.Frags.Add(new ShrapnelAsset.Fragment
        {
            Kind = ShrapnelAsset.FragmentKind.Sound,
            Data = [9, 9]
        });

        object[] multiSelection = [DynamicTypeDescriptor.Create(shrapnel1), DynamicTypeDescriptor.Create(shrapnel2)];
        PropertyDescriptor fragsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(shrapnel1))[nameof(ShrapnelAsset.Frags)];
        Assert.NotNull(fragsProp);

        var context = new SimpleContext(multiSelection, fragsProp);
        var notifier = new RecordingChangeNotifier();
        var editor = new AssetPropertyCollectionEditor();

        // Cancel -> seeds from shrapnel1, zero mutations, zero notifications
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
            {
                Assert.Equal(typeof(ShrapnelAsset.Fragment), elementType);
                var seeded = Assert.Single(items.Cast<ShrapnelAsset.Fragment>());
                Assert.Equal(ShrapnelAsset.FragmentKind.Particle, seeded.Kind);
                return null;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal(ShrapnelAsset.FragmentKind.Particle, shrapnel1.Frags[0].Kind);
        Assert.Equal(ShrapnelAsset.FragmentKind.Sound, shrapnel2.Frags[0].Kind);

        // Confirm -> both assets updated with independent cloned Fragment and byte[] Data buffers, 1 notification
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[]
                {
                    new ShrapnelAsset.Fragment
                    {
                        Kind = ShrapnelAsset.FragmentKind.Explosion,
                        Data = [10, 20, 30]
                    }
                }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        editor.EditValue(context, confirmProvider, null);
        Assert.Equal(1, notifier.NotificationCount);
        Assert.Single(shrapnel1.Frags);
        Assert.Single(shrapnel2.Frags);
        Assert.NotSame(shrapnel1.Frags[0], shrapnel2.Frags[0]);
        Assert.NotSame(shrapnel1.Frags[0].Data, shrapnel2.Frags[0].Data);
        Assert.Equal(ShrapnelAsset.FragmentKind.Explosion, shrapnel1.Frags[0].Kind);
        Assert.Equal(ShrapnelAsset.FragmentKind.Explosion, shrapnel2.Frags[0].Kind);
        Assert.Equal(new byte[] { 10, 20, 30 }, shrapnel1.Frags[0].Data);
        Assert.Equal(new byte[] { 10, 20, 30 }, shrapnel2.Frags[0].Data);

        // Mutating shrapnel1's fragment or its byte[] must not affect shrapnel2
        shrapnel1.Frags[0].Kind = ShrapnelAsset.FragmentKind.Fire;
        shrapnel1.Frags[0].Data[0] = 0xFF;
        Assert.Equal(ShrapnelAsset.FragmentKind.Explosion, shrapnel2.Frags[0].Kind);
        Assert.Equal((byte)10, shrapnel2.Frags[0].Data[0]);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetImmutableArray_ValidatesFixedLengthAcrossAllTargetsWithRollback()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. TaskBoxDynamicAsset.Stages (fixed 6 elements in EvilHop)
        var box1 = new TaskBoxDynamicAsset { Id = new AssetId(0x95000001u) };
        var box2 = new TaskBoxDynamicAsset { Id = new AssetId(0x95000002u) };
        box1.Stages = ImmutableArray.Create(
            new AssetId(1), new AssetId(2), new AssetId(3), new AssetId(4), new AssetId(5), new AssetId(6));
        box2.Stages = ImmutableArray.Create(
            new AssetId(11), new AssetId(12), new AssetId(13), new AssetId(14), new AssetId(15), new AssetId(16));

        object[] multiSelection = [DynamicTypeDescriptor.Create(box1), DynamicTypeDescriptor.Create(box2)];
        PropertyDescriptor stagesProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(box1))[nameof(TaskBoxDynamicAsset.Stages)];
        Assert.NotNull(stagesProp);

        var context = new SimpleContext(multiSelection, stagesProp);
        var editor = new AssetPropertyCollectionEditor();

        // Invalid length (2 instead of 6) rejected when value == null -> returns null, targets unchanged
        var invalidProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, items, _) =>
            {
                Assert.Equal(6, items.Length);
                Assert.Equal((AssetID)1u, ((AssetIdWrapper)items.GetValue(0)).Value);
                return new[] { new AssetIdWrapper(0x1111u), new AssetIdWrapper(0x2222u) };
            }));

        object rejected = editor.EditValue(context, invalidProvider, null);
        Assert.Null(rejected);
        Assert.Equal(new AssetId(1), box1.Stages[0]);
        Assert.Equal(new AssetId(11), box2.Stages[0]);

        // 2. Heterogeneous multi-target where target 0 accepts new length and target 1 rejects it during commit -> target 0 rolled back
        var flexibleTarget = new FixedLengthImmutableHolder(requiredLength: null)
        {
            Values = ImmutableArray.Create(1, 2, 3)
        };
        var strictTarget = new FixedLengthImmutableHolder(requiredLength: 3)
        {
            Values = ImmutableArray.Create(4, 5, 6)
        };
        PropertyDescriptor valuesProp = TypeDescriptor.GetProperties(typeof(FixedLengthImmutableHolder))[nameof(FixedLengthImmutableHolder.Values)];
        var heteroContext = new SimpleContext(new object[] { flexibleTarget, strictTarget }, valuesProp);

        bool committed = CollectionCommitCoordinator.TryCommitMultiTargetImmutableOrArray(
            heteroContext,
            [flexibleTarget, strictTarget],
            options: null,
            candidateValue: ImmutableArray.Create(10, 20),
            out int updatedCount,
            out string errorMessage);

        Assert.False(committed);
        Assert.Equal(0, updatedCount);
        Assert.False(string.IsNullOrEmpty(errorMessage));
        Assert.Equal([1, 2, 3], flexibleTarget.Values.ToArray());
        Assert.Equal([4, 5, 6], strictTarget.Values.ToArray());
    }

    [Fact]
    public void AssetColorEditor_MultiAssetDifferingValues_SeedsFromFirstTargetAndHandlesOkAndCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. AssetColor
        {
            var holder1 = new ColorTestHolder { LegacyColor = new AssetColor(0x11, 0x22, 0x33, 0xFF) };
            var holder2 = new ColorTestHolder { LegacyColor = new AssetColor(0xAA, 0xBB, 0xCC, 0xFF) };
            PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(ColorTestHolder))[nameof(ColorTestHolder.LegacyColor)];
            var context = new SimpleContext(new object[] { holder1, holder2 }, prop);

            Color? observedInitial = null;
            var okEditor = new AssetColorEditor(initial =>
            {
                observedInitial = initial;
                return (DialogResult.OK, Color.FromArgb(0xFF, 0x44, 0x55, 0x66));
            });

            var edited = Assert.IsType<AssetColor>(okEditor.EditValue(context, null, null));
            Assert.Equal(Color.FromArgb(0xFF, 0x11, 0x22, 0x33), observedInitial);
            Assert.Equal(0x44, edited.R);
            Assert.Equal(0x55, edited.G);
            Assert.Equal(0x66, edited.B);

            var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
            Assert.Null(cancelEditor.EditValue(context, null, null));
        }

        // 2. Rgba (preserves first target's alpha)
        {
            var holder1 = new ColorTestHolder { EvilRgba = new Rgba(1f, 0f, 0f, 0.4f) };
            var holder2 = new ColorTestHolder { EvilRgba = new Rgba(0f, 1f, 0f, 0.9f) };
            PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(ColorTestHolder))[nameof(ColorTestHolder.EvilRgba)];
            var context = new SimpleContext(new object[] { DynamicTypeDescriptor.Create(holder1), DynamicTypeDescriptor.Create(holder2) }, prop);

            Color? observedInitial = null;
            var okEditor = new AssetColorEditor(initial =>
            {
                observedInitial = initial;
                return (DialogResult.OK, Color.FromArgb(255, 0x33, 0x66, 0x99));
            });

            var edited = Assert.IsType<Rgba>(okEditor.EditValue(context, null, null));
            Assert.Equal(Color.FromArgb(102, 255, 0, 0), observedInitial);
            Assert.Equal(0x33 / 255f, edited.R, 5);
            Assert.Equal(0x66 / 255f, edited.G, 5);
            Assert.Equal(0x99 / 255f, edited.B, 5);
            Assert.Equal(0.4f, edited.A);

            var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
            Assert.Null(cancelEditor.EditValue(context, null, null));
        }

        // 3. Rgb
        {
            var holder1 = new ColorTestHolder { EvilRgb = new Rgb(0f, 0.5f, 1f) };
            var holder2 = new ColorTestHolder { EvilRgb = new Rgb(1f, 0f, 0f) };
            PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(ColorTestHolder))[nameof(ColorTestHolder.EvilRgb)];
            var context = new SimpleContext(new object[] { holder1, holder2 }, prop);

            Color? observedInitial = null;
            var okEditor = new AssetColorEditor(initial =>
            {
                observedInitial = initial;
                return (DialogResult.OK, Color.FromArgb(255, 0x10, 0x20, 0x30));
            });

            var edited = Assert.IsType<Rgb>(okEditor.EditValue(context, null, null));
            Assert.Equal(Color.FromArgb(255, 0, 128, 255), observedInitial);
            Assert.Equal(0x10 / 255f, edited.R, 5);
            Assert.Equal(0x20 / 255f, edited.G, 5);
            Assert.Equal(0x30 / 255f, edited.B, 5);

            var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
            Assert.Null(cancelEditor.EditValue(context, null, null));
        }
    }

    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0x44)]
    [InlineData((byte)0xFF)]
    public void AssetColorEditor_MultiAssetAssetColor_PreservesFirstTargetAlphaWithoutMutatingSeed(byte firstTargetAlpha)
    {
        AssetMetadataRegistration.EnsureRegistered();

        var firstColor = new AssetColor(0x11, 0x22, 0x33, firstTargetAlpha);
        var holder1 = new ColorTestHolder { LegacyColor = firstColor };
        var holder2 = new ColorTestHolder { LegacyColor = new AssetColor(0xAA, 0xBB, 0xCC, 0x99) };
        PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(ColorTestHolder))[nameof(ColorTestHolder.LegacyColor)];
        var context = new SimpleContext(new object[] { holder1, holder2 }, prop);

        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, Color.FromArgb(0xFF, 0x44, 0x55, 0x66));
        });

        var edited = Assert.IsType<AssetColor>(okEditor.EditValue(context, null, null));
        Assert.Equal(Color.FromArgb(firstTargetAlpha, 0x11, 0x22, 0x33), observedInitial);
        Assert.NotSame(firstColor, edited);
        Assert.Equal(0x44, edited.R);
        Assert.Equal(0x55, edited.G);
        Assert.Equal(0x66, edited.B);
        Assert.Equal(firstTargetAlpha, edited.A);
        Assert.Equal(0x11, firstColor.R);
        Assert.Equal(0x22, firstColor.G);
        Assert.Equal(0x33, firstColor.B);
        Assert.Equal(firstTargetAlpha, firstColor.A);

        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
        Assert.Null(cancelEditor.EditValue(context, null, null));
    }

    [Fact]
    public void AssetColorEditor_MultiAssetAssetColor_NullFirstTargetDefaultsAlphaTo255()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var holder1 = new ColorTestHolder { LegacyColor = null };
        var holder2 = new ColorTestHolder { LegacyColor = new AssetColor(0xAA, 0xBB, 0xCC, 0x44) };
        PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(ColorTestHolder))[nameof(ColorTestHolder.LegacyColor)];
        var context = new SimpleContext(new object[] { holder1, holder2 }, prop);

        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, Color.FromArgb(0xFF, 0x44, 0x55, 0x66));
        });

        var edited = Assert.IsType<AssetColor>(okEditor.EditValue(context, null, null));
        Assert.Equal(Color.White, observedInitial);
        Assert.Equal(0x44, edited.R);
        Assert.Equal(0x55, edited.G);
        Assert.Equal(0x66, edited.B);
        Assert.Equal(0xFF, edited.A);

        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
        Assert.Null(cancelEditor.EditValue(context, null, null));
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetParticleSystemCommands_UpdatesAllTargetsWithIndependentBuffers()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var pars1 = new ParticleSystemAsset { Id = new AssetId(0x96000001u) };
        pars1.Physical.CommandCount = 1;
        pars1.Physical.CommandData = EvilHopParticleCommandAdapter.EncodeCommands(
            [new ParticleCommand_Age { Enabled = true, Mode = 0, AgeRate = 1.5f }],
            Endianness.Big);

        var pars2 = new ParticleSystemAsset { Id = new AssetId(0x96000002u) };
        pars2.Physical.CommandCount = 0;
        pars2.Physical.CommandData = [];

        var host1 = AssetHost.FromEvilHop(pars1, GameVersion.BFBB, Platform.GameCube);
        var host2 = AssetHost.FromEvilHop(pars2, GameVersion.BFBB, Platform.GameCube);

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(pars1))[nameof(ParticleSystemAsset.Physical)];
        PropertyDescriptor commandDataProp = physicalProp.Converter.GetProperties(pars1.Physical)[nameof(Physical.IParticleSystemAsset.CommandData)];
        Assert.NotNull(commandDataProp);

        object[] multiSelection = [pars1.Physical, pars2.Physical];
        var context = new SimpleContext(multiSelection, commandDataProp);
        var notifier = new RecordingChangeNotifier();
        var editor = new AssetPropertyCollectionEditor();

        byte[] origBytes1 = pars1.Physical.CommandData;
        byte[] origBytes2 = pars2.Physical.CommandData;

        // Cancel -> seeds from pars1, zero mutations, zero notifications
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
            {
                Assert.Equal(typeof(ParticleCommand), elementType);
                var seeded = Assert.IsType<ParticleCommand_Age>(Assert.Single(items.Cast<ParticleCommand>()));
                Assert.Equal(1.5f, (float)seeded.AgeRate);
                return null;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal((byte)1, pars1.Physical.CommandCount);
        Assert.Same(origBytes1, pars1.Physical.CommandData);
        Assert.Equal((byte)0, pars2.Physical.CommandCount);
        Assert.Same(origBytes2, pars2.Physical.CommandData);

        // Confirm -> both particle systems get CommandCount == 2 and independent CommandData byte[] buffers, 1 notification
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalMultiAssetEditor.CreateLinkContextProvider([host1, host2]))
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, items, _) =>
            {
                var list = items.Cast<ParticleCommand>().ToList();
                list.Add(new ParticleCommand_Age { Enabled = true, Mode = 1, AgeRate = 4.25f });
                return list.ToArray();
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        editor.EditValue(context, confirmProvider, null);
        Assert.Equal(1, notifier.NotificationCount);
        Assert.Equal((byte)2, pars1.Physical.CommandCount);
        Assert.Equal((byte)2, pars2.Physical.CommandCount);
        Assert.NotSame(pars1.Physical.CommandData, pars2.Physical.CommandData);
        Assert.Equal(pars1.Physical.CommandData, pars2.Physical.CommandData);

        var decoded1 = EvilHopParticleCommandAdapter.DecodeCommands(pars1.Physical.CommandData, pars1.Physical.CommandCount, GameVersion.BFBB, Endianness.Big);
        var decoded2 = EvilHopParticleCommandAdapter.DecodeCommands(pars2.Physical.CommandData, pars2.Physical.CommandCount, GameVersion.BFBB, Endianness.Big);
        Assert.Equal(2, decoded1.Length);
        Assert.Equal(2, decoded2.Length);
        Assert.Equal(4.25f, (float)Assert.IsType<ParticleCommand_Age>(decoded2[1]).AgeRate);

        // Mutating pars1's CommandData buffer must not affect pars2's CommandData buffer
        byte originalFirstByte = pars2.Physical.CommandData[0];
        pars1.Physical.CommandData[0] = (byte)(originalFirstByte ^ 0xFF);
        Assert.Equal(originalFirstByte, pars2.Physical.CommandData[0]);
    }

    [Fact]
    public void LinkListEditor_MultiAssetLegacyLinkArray_ClonesPerTargetNotifiesOnceAndPreservesCancel()
    {
        var holder1 = new LegacyLinkHolder
        {
            Links = [new IpLink(GameVersion.BFBB) { LinkType = LinkType.Normal, TargetAsset = 0x11110001u }]
        };
        var holder2 = new LegacyLinkHolder
        {
            Links = [new IpLink(GameVersion.BFBB) { LinkType = LinkType.Normal, TargetAsset = 0x22220002u }]
        };

        PropertyDescriptor linksProp = TypeDescriptor.GetProperties(typeof(LegacyLinkHolder))[nameof(LegacyLinkHolder.Links)];
        Assert.NotNull(linksProp);
        var context = new SimpleContext(new object[] { holder1, holder2 }, linksProp);
        var notifier = new RecordingChangeNotifier();
        var editor = new LinkListEditor();

        // Cancel -> seeds from holder1, zero mutations, zero notifications
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
            {
                Assert.Equal((AssetID)0x11110001u, Assert.Single(currentLinks).TargetAsset);
                return null;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal((AssetID)0x11110001u, holder1.Links[0].TargetAsset);
        Assert.Equal((AssetID)0x22220002u, holder2.Links[0].TargetAsset);

        // Confirm -> each holder gets a distinct cloned Link[] and Link instance, 1 notification
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((game, _, linkType, _) =>
                [new IpLink(game) { LinkType = linkType, TargetAsset = 0x33330003u }]))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, confirmProvider, null));
        Assert.Equal(1, notifier.NotificationCount);
        Assert.NotSame(holder1.Links, holder2.Links);
        Assert.NotSame(holder1.Links[0], holder2.Links[0]);
        Assert.Equal((AssetID)0x33330003u, holder1.Links[0].TargetAsset);
        Assert.Equal((AssetID)0x33330003u, holder2.Links[0].TargetAsset);

        holder1.Links[0].TargetAsset = 0x99999999u;
        Assert.Equal((AssetID)0x33330003u, holder2.Links[0].TargetAsset);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetImmutableArrayMutableElements_ClonesPerTargetNotifiesOncePreservesCancelAndRollsBack()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Real EvilHop fixed-length ImmutableArray<SurfaceAsset.UVEffect> (mutable class elements)
        {
            var surf1 = new SurfaceAsset { Id = new AssetId(0x97000001u) };
            surf1.Uvfxs[0].IsEnabled = true;
            surf1.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(1.5f, -0.5f, 0f);
            surf1.Uvfxs[1].RotationSpeed = 12f;

            var surf2 = new SurfaceAsset { Id = new AssetId(0x97000002u) };
            surf2.Uvfxs[0].IsEnabled = false;
            surf2.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(9.0f, 8.0f, 0f);
            surf2.Uvfxs[1].RotationSpeed = 45f;

            object[] multiSelection = [DynamicTypeDescriptor.Create(surf1), DynamicTypeDescriptor.Create(surf2)];
            PropertyDescriptor uvfxsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(surf1))[nameof(SurfaceAsset.Uvfxs)];
            Assert.NotNull(uvfxsProp);

            var context = new SimpleContext(multiSelection, uvfxsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            // Cancel -> seeds from surf1, zero mutations, zero notifications
            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(SurfaceAsset.UVEffect), elementType);
                    var seeded = items.Cast<SurfaceAsset.UVEffect>().ToArray();
                    Assert.Equal(2, seeded.Length);
                    Assert.True(seeded[0].IsEnabled);
                    Assert.Equal(1.5f, seeded[0].TranslationSpeed.X);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Equal(1.5f, surf1.Uvfxs[0].TranslationSpeed.X);
            Assert.Equal(9.0f, surf2.Uvfxs[0].TranslationSpeed.X);

            // Invalid length (1 instead of 2) -> rejected before mutating any target, zero notifications
            var invalidLengthProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[] { new SurfaceAsset.UVEffect { IsEnabled = true, RotationSpeed = 99f } }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, invalidLengthProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Equal(2, surf1.Uvfxs.Length);
            Assert.Equal(2, surf2.Uvfxs.Length);
            Assert.Equal(1.5f, surf1.Uvfxs[0].TranslationSpeed.X);
            Assert.Equal(9.0f, surf2.Uvfxs[0].TranslationSpeed.X);

            // Confirm -> both assets updated with distinct cloned UVEffect instances, 1 notification, returns original value
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[]
                    {
                        new SurfaceAsset.UVEffect
                        {
                            IsEnabled = true,
                            TranslationSpeed = new System.Numerics.Vector3(3.25f, 4.5f, 0f)
                        },
                        new SurfaceAsset.UVEffect
                        {
                            IsEnabled = false,
                            RotationSpeed = 77f
                        }
                    }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, confirmProvider, null));
            Assert.Equal(1, notifier.NotificationCount);
            Assert.Equal(2, surf1.Uvfxs.Length);
            Assert.Equal(2, surf2.Uvfxs.Length);
            Assert.NotSame(surf1.Uvfxs[0], surf2.Uvfxs[0]);
            Assert.NotSame(surf1.Uvfxs[1], surf2.Uvfxs[1]);
            Assert.Equal(new System.Numerics.Vector3(3.25f, 4.5f, 0f), surf1.Uvfxs[0].TranslationSpeed);
            Assert.Equal(new System.Numerics.Vector3(3.25f, 4.5f, 0f), surf2.Uvfxs[0].TranslationSpeed);
            Assert.Equal(77f, surf1.Uvfxs[1].RotationSpeed);
            Assert.Equal(77f, surf2.Uvfxs[1].RotationSpeed);

            // Post-edit mutation of surf1 must not affect surf2
            surf1.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(-100f, 0f, 0f);
            surf1.Uvfxs[1].RotationSpeed = -1f;
            Assert.Equal(new System.Numerics.Vector3(3.25f, 4.5f, 0f), surf2.Uvfxs[0].TranslationSpeed);
            Assert.Equal(77f, surf2.Uvfxs[1].RotationSpeed);
        }

        // 2. Setter validation failure on target 1 rolls back target 0 and suppresses notification
        {
            var originalElem1 = new MutableCollectionElement { Label = "orig-1", Weight = 10 };
            var originalElem2 = new MutableCollectionElement { Label = "orig-2", Weight = 20 };
            var flexibleTarget = new MutableImmutableArrayHolder(requiredLength: null)
            {
                Items = ImmutableArray.Create(originalElem1)
            };
            var strictTarget = new MutableImmutableArrayHolder(requiredLength: 1)
            {
                Items = ImmutableArray.Create(originalElem2)
            };

            PropertyDescriptor itemsProp = TypeDescriptor.GetProperties(typeof(MutableImmutableArrayHolder))[nameof(MutableImmutableArrayHolder.Items)];
            Assert.NotNull(itemsProp);
            var context = new SimpleContext(new object[] { flexibleTarget, strictTarget }, itemsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            var failingProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[]
                    {
                        new MutableCollectionElement { Label = "new-a", Weight = 1 },
                        new MutableCollectionElement { Label = "new-b", Weight = 2 }
                    }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, failingProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Same(originalElem1, Assert.Single(flexibleTarget.Items));
            Assert.Same(originalElem2, Assert.Single(strictTarget.Items));
        }

        // 3. Direct TryValidateImmutableArrayCommit performs zero live-target writes
        {
            var originalElem1 = new MutableCollectionElement { Label = "old-1", Weight = 1 };
            var originalElem2 = new MutableCollectionElement { Label = "old-2", Weight = 2 };
            var target1 = new MutableImmutableArrayHolder(requiredLength: null)
            {
                Items = ImmutableArray.Create(originalElem1)
            };
            var target2 = new MutableImmutableArrayHolder(requiredLength: null)
            {
                Items = ImmutableArray.Create(originalElem2)
            };
            target1.ObservedWrites.Clear();
            target2.ObservedWrites.Clear();

            PropertyDescriptor itemsProp = TypeDescriptor.GetProperties(typeof(MutableImmutableArrayHolder))[nameof(MutableImmutableArrayHolder.Items)];
            var context = new SimpleContext(new object[] { target1, target2 }, itemsProp);
            var candidate = ImmutableArray.Create(
                new MutableCollectionElement { Label = "probe-a", Weight = 5 },
                new MutableCollectionElement { Label = "probe-b", Weight = 6 });

            bool valid = AssetPropertyCollectionEditor.TryValidateImmutableArrayCommit(
                context,
                options: null,
                originalValue: null,
                candidateValue: candidate,
                out string errorMessage);

            Assert.True(valid);
            Assert.Null(errorMessage);

            // Zero live-target writes during read-only validation
            Assert.Empty(target1.ObservedWrites);
            Assert.Empty(target2.ObservedWrites);
            Assert.Same(originalElem1, Assert.Single(target1.Items));
            Assert.Same(originalElem2, Assert.Single(target2.Items));
        }
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetPhysicalExplicitInterface_UpdatesAllTargetsNotifiesOnceAndPreservesCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var surf1 = new SurfaceAsset { Id = new AssetId(0x98000001u) };
        surf1.Physical.HitDecals = ImmutableArray.Create(
            new SurfaceAsset.HitDecal(new AssetId(0x1001u), 1.0f, 1.5f),
            new SurfaceAsset.HitDecal(new AssetId(0x1002u), 2.0f, 2.5f),
            new SurfaceAsset.HitDecal(new AssetId(0x1003u), 3.0f, 3.5f));

        var surf2 = new SurfaceAsset { Id = new AssetId(0x98000002u) };
        surf2.Physical.HitDecals = ImmutableArray.Create(
            new SurfaceAsset.HitDecal(new AssetId(0x2001u), 4.0f, 4.5f),
            new SurfaceAsset.HitDecal(new AssetId(0x2002u), 5.0f, 5.5f),
            new SurfaceAsset.HitDecal(new AssetId(0x2003u), 6.0f, 6.5f));

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(surf1))[nameof(SurfaceAsset.Physical)];
        Assert.NotNull(physicalProp);
        PropertyDescriptor hitDecalsProp = physicalProp.Converter.GetProperties(surf1.Physical)[nameof(Physical.ISurfaceAsset.HitDecals)];
        Assert.NotNull(hitDecalsProp);

        object[] multiSelection = [surf1.Physical, surf2.Physical];
        var context = new SimpleContext(multiSelection, hitDecalsProp);
        var notifier = new RecordingChangeNotifier();
        var editor = new AssetPropertyCollectionEditor();

        // Cancel -> seeds from surf1.Physical, zero mutations, zero notifications
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
            {
                Assert.Equal(typeof(SurfaceAsset.HitDecal), elementType);
                var seeded = items.Cast<SurfaceAsset.HitDecal>().ToArray();
                Assert.Equal(3, seeded.Length);
                Assert.Equal(new AssetId(0x1001u), seeded[0].Texture);
                return null;
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal(new AssetId(0x1001u), surf1.Physical.HitDecals[0].Texture);
        Assert.Equal(new AssetId(0x2001u), surf2.Physical.HitDecals[0].Texture);

        // Invalid length (1 instead of 3) -> rejected before mutating any target, zero notifications
        var invalidLengthProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[] { new SurfaceAsset.HitDecal(new AssetId(0x9999u), 9f, 9f) }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, invalidLengthProvider, null));
        Assert.Equal(0, notifier.NotificationCount);
        Assert.Equal(new AssetId(0x1001u), surf1.Physical.HitDecals[0].Texture);
        Assert.Equal(new AssetId(0x2001u), surf2.Physical.HitDecals[0].Texture);

        // Confirm -> updates both explicit Physical interface targets, 1 notification, returns original value
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[]
                {
                    new SurfaceAsset.HitDecal(new AssetId(0x3001u), 7.5f, 8.5f),
                    new SurfaceAsset.HitDecal(new AssetId(0x3002u), 1.25f, 2.25f),
                    new SurfaceAsset.HitDecal(new AssetId(0x3003u), 0.5f, 0.75f)
                }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, confirmProvider, null));
        Assert.Equal(1, notifier.NotificationCount);
        Assert.Equal(3, surf1.Physical.HitDecals.Length);
        Assert.Equal(3, surf2.Physical.HitDecals.Length);
        Assert.Equal(new AssetId(0x3001u), surf1.Physical.HitDecals[0].Texture);
        Assert.Equal(new AssetId(0x3001u), surf2.Physical.HitDecals[0].Texture);
        Assert.Equal(7.5f, surf1.Physical.HitDecals[0].XSize);
        Assert.Equal(7.5f, surf2.Physical.HitDecals[0].XSize);
        Assert.Equal(new AssetId(0x3003u), surf2.Physical.HitDecals[2].Texture);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_MultiAssetArray_ClonesArrayAndElementsNotifiesOncePreservesCancelAndRollsBack()
    {
        // 1. Mutable T[] array: cancel, confirm with distinct array + element references, isolated mutation
        {
            var holder1 = new MutableElementArrayHolder(requiredLength: null)
            {
                Items = [new MutableCollectionElement { Label = "h1", Weight = 1 }]
            };
            var holder2 = new MutableElementArrayHolder(requiredLength: null)
            {
                Items = [new MutableCollectionElement { Label = "h2", Weight = 2 }]
            };

            PropertyDescriptor itemsProp = TypeDescriptor.GetProperties(typeof(MutableElementArrayHolder))[nameof(MutableElementArrayHolder.Items)];
            Assert.NotNull(itemsProp);
            var context = new SimpleContext(new object[] { holder1, holder2 }, itemsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            MutableCollectionElement[] origArray1 = holder1.Items;
            MutableCollectionElement[] origArray2 = holder2.Items;

            // Cancel -> seeds from holder1, zero mutations, zero notifications
            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(MutableCollectionElement), elementType);
                    var seeded = Assert.Single(items.Cast<MutableCollectionElement>());
                    Assert.Equal("h1", seeded.Label);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Same(origArray1, holder1.Items);
            Assert.Same(origArray2, holder2.Items);

            // Confirm -> distinct T[] and element references per target, 1 notification, returns original value
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[]
                    {
                        new MutableCollectionElement { Label = "shared-edit", Weight = 42, Payload = [1, 2, 3] }
                    }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, confirmProvider, null));
            Assert.Equal(1, notifier.NotificationCount);
            Assert.NotSame(holder1.Items, holder2.Items);
            Assert.NotSame(holder1.Items[0], holder2.Items[0]);
            Assert.NotSame(holder1.Items[0].Payload, holder2.Items[0].Payload);
            Assert.Equal("shared-edit", holder1.Items[0].Label);
            Assert.Equal("shared-edit", holder2.Items[0].Label);
            Assert.Equal(new byte[] { 1, 2, 3 }, holder1.Items[0].Payload);
            Assert.Equal(new byte[] { 1, 2, 3 }, holder2.Items[0].Payload);

            // Post-edit mutation of holder1's element, nested array, and array slot must not affect holder2
            holder1.Items[0].Label = "changed";
            holder1.Items[0].Payload[0] = 0xFF;
            holder1.Items[0] = new MutableCollectionElement { Label = "replaced", Weight = 99 };
            Assert.Equal("shared-edit", holder2.Items[0].Label);
            Assert.Equal(42, holder2.Items[0].Weight);
            Assert.Equal((byte)1, holder2.Items[0].Payload[0]);
        }

        // 2. Setter validation failure on target 1 rolls back target 0 and suppresses notification
        {
            var origArray1 = new[] { new MutableCollectionElement { Label = "keep-1", Weight = 10 } };
            var origArray2 = new[] { new MutableCollectionElement { Label = "keep-2", Weight = 20 } };
            var flexibleTarget = new MutableElementArrayHolder(requiredLength: null) { Items = origArray1 };
            var strictTarget = new MutableElementArrayHolder(requiredLength: 1) { Items = origArray2 };

            PropertyDescriptor itemsProp = TypeDescriptor.GetProperties(typeof(MutableElementArrayHolder))[nameof(MutableElementArrayHolder.Items)];
            var context = new SimpleContext(new object[] { flexibleTarget, strictTarget }, itemsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            var failingProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[]
                    {
                        new MutableCollectionElement { Label = "bad-1", Weight = 1 },
                        new MutableCollectionElement { Label = "bad-2", Weight = 2 }
                    }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, failingProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Same(origArray1, flexibleTarget.Items);
            Assert.Same(origArray2, strictTarget.Items);
        }

        // 3. All read-only targets -> no mutations, no notification
        {
            var ro1 = new ReadOnlyArrayHolder([new MutableCollectionElement { Label = "ro-1", Weight = 1 }]);
            var ro2 = new ReadOnlyArrayHolder([new MutableCollectionElement { Label = "ro-2", Weight = 2 }]);

            PropertyDescriptor itemsProp = TypeDescriptor.GetProperties(typeof(ReadOnlyArrayHolder))[nameof(ReadOnlyArrayHolder.Items)];
            Assert.NotNull(itemsProp);
            Assert.True(itemsProp.IsReadOnly);

            var context = new SimpleContext(new object[] { ro1, ro2 }, itemsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                    new[] { new MutableCollectionElement { Label = "ignored", Weight = 99 } }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            Assert.Null(editor.EditValue(context, confirmProvider, null));
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Equal("ro-1", ro1.Items[0].Label);
            Assert.Equal("ro-2", ro2.Items[0].Label);
        }
    }

    [Fact]
    public void TryResolvePropertyDescriptorForTarget_MergePropertyDescriptor_MatchesDirectExplicitInterfaceAndMissingLookups()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Direct property on EvilHop ModelInfoAsset
        var minf1 = new ModelInfoAsset { Id = new AssetId(0x9A000001u) };
        var minf2 = new ModelInfoAsset { Id = new AssetId(0x9A000002u) };
        PropertyDescriptor expectedDirect = TypeDescriptor.GetProperties(typeof(ModelInfoAsset))[nameof(ModelInfoAsset.Parameters)];
        Assert.NotNull(expectedDirect);

        var directMerge = new MergePropertyDescriptor(nameof(ModelInfoAsset.Parameters));
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(directMerge, minf1, out PropertyDescriptor resolvedDirect1, out object ownerDirect1));
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(directMerge, minf2, out PropertyDescriptor resolvedDirect2, out object ownerDirect2));
        Assert.Same(minf1, ownerDirect1);
        Assert.Same(minf2, ownerDirect2);
        Assert.Same(expectedDirect, resolvedDirect1);
        Assert.Same(expectedDirect, resolvedDirect2);
        Assert.Same(minf1.Parameters, resolvedDirect1.GetValue(ownerDirect1));
        Assert.Same(minf2.Parameters, resolvedDirect2.GetValue(ownerDirect2));

        // 2. Explicit-interface property on EvilHop SurfaceAsset.Physical (Physical.ISurfaceAsset.HitDecals)
        var surf1 = new SurfaceAsset { Id = new AssetId(0x9A000011u) };
        surf1.Physical.HitDecals = ImmutableArray.Create(
            new SurfaceAsset.HitDecal(new AssetId(0x1111u), 1f, 2f),
            new SurfaceAsset.HitDecal(new AssetId(0x1112u), 3f, 4f),
            new SurfaceAsset.HitDecal(new AssetId(0x1113u), 5f, 6f));
        var surf2 = new SurfaceAsset { Id = new AssetId(0x9A000012u) };
        surf2.Physical.HitDecals = ImmutableArray.Create(
            new SurfaceAsset.HitDecal(new AssetId(0x2221u), 7f, 8f),
            new SurfaceAsset.HitDecal(new AssetId(0x2222u), 9f, 10f),
            new SurfaceAsset.HitDecal(new AssetId(0x2223u), 11f, 12f));

        PropertyDescriptor expectedIface = TypeDescriptor.GetProperties(typeof(Physical.ISurfaceAsset))[nameof(Physical.ISurfaceAsset.HitDecals)];
        Assert.NotNull(expectedIface);

        var ifaceMerge = new MergePropertyDescriptor(nameof(Physical.ISurfaceAsset.HitDecals));
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(ifaceMerge, surf1.Physical, out PropertyDescriptor resolvedIface1, out object ownerIface1));
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(ifaceMerge, surf2.Physical, out PropertyDescriptor resolvedIface2, out object ownerIface2));
        Assert.Same(surf1.Physical, ownerIface1);
        Assert.Same(surf2.Physical, ownerIface2);
        Assert.Same(expectedIface, resolvedIface1);
        Assert.Same(expectedIface, resolvedIface2);
        Assert.Equal(surf1.Physical.HitDecals, Assert.IsType<ImmutableArray<SurfaceAsset.HitDecal>>(resolvedIface1.GetValue(ownerIface1)));
        Assert.Equal(surf2.Physical.HitDecals, Assert.IsType<ImmutableArray<SurfaceAsset.HitDecal>>(resolvedIface2.GetValue(ownerIface2)));

        // 3. Missing property (null miss cached cleanly on both direct and explicit-interface targets)
        var missingMerge = new MergePropertyDescriptor("NonExistentProperty_CacheTest");
        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(missingMerge, minf1, out PropertyDescriptor missingDesc1, out object missingOwner1));
        Assert.Null(missingDesc1);
        Assert.Null(missingOwner1);
        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(missingMerge, minf2, out PropertyDescriptor missingDesc2, out object missingOwner2));
        Assert.Null(missingDesc2);
        Assert.Null(missingOwner2);
        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(missingMerge, surf1.Physical, out PropertyDescriptor missingDesc3, out object missingOwner3));
        Assert.Null(missingDesc3);
        Assert.Null(missingOwner3);
    }

    [Fact]
    public void TryResolvePropertyDescriptorForTarget_ICustomTypeDescriptorAndGenericAssetDataContainer_BypassTypeKeyedCacheAndReflectMutations()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Two GenericAssetDataContainer instances of the same CLR type with different dynamic properties
        var withDynamic = new DynamicPropertyTestContainer { ExposeDynamicProperty = true, DynamicBackingValue = "alpha", StandardValue = 11 };
        var withoutDynamic = new DynamicPropertyTestContainer { ExposeDynamicProperty = false, DynamicBackingValue = "beta", StandardValue = 22 };

        DynamicTypeDescriptor dtdWith = DynamicTypeDescriptor.Create(withDynamic);
        DynamicTypeDescriptor dtdWithout = DynamicTypeDescriptor.Create(withoutDynamic);

        var dynamicMerge = new MergePropertyDescriptor(DynamicPropertyTestContainer.DynamicPropertyName);

        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(dynamicMerge, dtdWith, out PropertyDescriptor dynProp1, out object dynOwner1));
        Assert.Same(withDynamic, dynOwner1);
        Assert.Equal("alpha", dynProp1.GetValue(dynOwner1));

        // Same CLR type, different instance without dynamic property -> must not leak cached descriptor
        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(dynamicMerge, dtdWithout, out PropertyDescriptor dynProp2, out object dynOwner2));
        Assert.Null(dynProp2);
        Assert.Null(dynOwner2);

        // Mutate dynamic properties on both instances after initial lookup
        dtdWithout.AddProperty(new DynamicPropertyTestContainer.DynamicBackingPropertyDescriptor());
        dtdWith.RemoveProperty(DynamicPropertyTestContainer.DynamicPropertyName);

        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(dynamicMerge, dtdWithout, out PropertyDescriptor dynPropAfterAdd, out object dynOwnerAfterAdd));
        Assert.Same(withoutDynamic, dynOwnerAfterAdd);
        Assert.Equal("beta", dynPropAfterAdd.GetValue(dynOwnerAfterAdd));

        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(dynamicMerge, dtdWith, out PropertyDescriptor dynPropAfterRemove, out object dynOwnerAfterRemove));
        Assert.Null(dynPropAfterRemove);
        Assert.Null(dynOwnerAfterRemove);

        // 2. Non-DynamicTypeDescriptor ICustomTypeDescriptor with per-instance mutable descriptors
        var custom1 = new MutableCustomTypeDescriptorTarget("first");
        var custom2 = new MutableCustomTypeDescriptorTarget(null);
        var customMerge = new MergePropertyDescriptor(MutableCustomTypeDescriptorTarget.DynamicPropName);

        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(customMerge, custom1, out PropertyDescriptor customDesc1, out object customOwner1));
        Assert.Same(custom1, customOwner1);
        Assert.Equal("first", customDesc1.GetValue(customOwner1));

        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(customMerge, custom2, out _, out _));

        custom2.DynamicValue = "second";
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(customMerge, custom2, out PropertyDescriptor customDesc2, out object customOwner2));
        Assert.Same(custom2, customOwner2);
        Assert.Equal("second", customDesc2.GetValue(customOwner2));
    }

    [Fact]
    public void TryResolvePropertyDescriptorForTarget_AssetMetadataRegistryVersionBump_InvalidatesCachedDescriptors()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.RegisterProviderForType(typeof(VersionedCacheTarget));

        var target = new VersionedCacheTarget { Value = 42 };
        var mergeProp = new MergePropertyDescriptor(nameof(VersionedCacheTarget.Value));

        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(mergeProp, target, out PropertyDescriptor before, out object ownerBefore));
        Assert.Same(target, ownerBefore);
        Assert.Equal(nameof(VersionedCacheTarget.Value), before.DisplayName);

        // Second lookup at same version hits cache
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(mergeProp, target, out PropertyDescriptor cachedHit, out _));
        Assert.Same(before, cachedHit);

        long versionBefore = AssetMetadataRegistry.Default.Version;
        AssetMetadataRegistry.Default.RegisterProperty(
            typeof(VersionedCacheTarget),
            nameof(VersionedCacheTarget.Value),
            new PropertyMetadataOverride { DisplayName = "Refreshed Value" });

        Assert.True(AssetMetadataRegistry.Default.Version > versionBefore);
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(mergeProp, target, out PropertyDescriptor after, out object ownerAfter));
        Assert.Same(target, ownerAfter);
        Assert.NotSame(before, after);
        Assert.Equal("Refreshed Value", after.DisplayName);
        Assert.Equal(42, after.GetValue(ownerAfter));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void TryResolvePropertyDescriptorForTarget_MergePropertyDescriptor_SteadyStateAllocationsRemainBounded()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const int targetCount = 2000;
        var directTargets = new ModelInfoAsset[targetCount];
        var ifaceTargets = new object[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            directTargets[i] = new ModelInfoAsset { Id = new AssetId((uint)(0x9B000000u + i)) };
            ifaceTargets[i] = new SurfaceAsset { Id = new AssetId((uint)(0x9C000000u + i)) }.Physical;
        }

        var directMerge = new MergePropertyDescriptor(nameof(ModelInfoAsset.Parameters));
        var ifaceMerge = new MergePropertyDescriptor(nameof(Physical.ISurfaceAsset.HitDecals));
        var missingMerge = new MergePropertyDescriptor("NonExistentProperty_AllocTest");

        // Warm up cache and JIT
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(directMerge, directTargets[0], out _, out _));
        Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(ifaceMerge, ifaceTargets[0], out _, out _));
        Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(missingMerge, directTargets[0], out _, out _));

        long allocBeforeDirect = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < targetCount; i++)
            Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(directMerge, directTargets[i], out _, out _));
        long directBytes = GC.GetAllocatedBytesForCurrentThread() - allocBeforeDirect;

        long allocBeforeIface = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < targetCount; i++)
            Assert.True(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(ifaceMerge, ifaceTargets[i], out _, out _));
        long ifaceBytes = GC.GetAllocatedBytesForCurrentThread() - allocBeforeIface;

        long allocBeforeMissing = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < targetCount; i++)
            Assert.False(MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(missingMerge, directTargets[i], out _, out _));
        long missingBytes = GC.GetAllocatedBytesForCurrentThread() - allocBeforeMissing;

        // Uncached lookups allocate >400 KB across 2,000 targets; cached steady-state lookups should stay near zero.
        Assert.InRange(directBytes, 0, 4096);
        Assert.InRange(ifaceBytes, 0, 4096);
        Assert.InRange(missingBytes, 0, 4096);
    }

    private sealed class MergePropertyDescriptor(string name) : PropertyDescriptor(name, null)
    {
        public override Type ComponentType => typeof(object);
        public override bool IsReadOnly => false;
        public override Type PropertyType => typeof(object);
        public override bool CanResetValue(object component) => false;
        public override object GetValue(object component) => null;
        public override void ResetValue(object component) { }
        public override void SetValue(object component, object value) { }
        public override bool ShouldSerializeValue(object component) => false;
    }

    private sealed class VersionedCacheTarget
    {
        public int Value { get; set; }
    }

    private sealed class DynamicPropertyTestContainer : GenericAssetDataContainer
    {
        public const string DynamicPropertyName = "DynamicValue";

        public bool ExposeDynamicProperty { get; set; }
        public string DynamicBackingValue { get; set; }
        public int StandardValue { get; set; }

        public override void Serialize(EndianWriter writer) { }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (ExposeDynamicProperty)
                dt.AddProperty(new DynamicBackingPropertyDescriptor());
        }

        public sealed class DynamicBackingPropertyDescriptor() : PropertyDescriptor(DynamicPropertyName, null)
        {
            public override Type ComponentType => typeof(DynamicPropertyTestContainer);
            public override bool IsReadOnly => false;
            public override Type PropertyType => typeof(string);
            public override bool CanResetValue(object component) => false;
            public override object GetValue(object component) => ((DynamicPropertyTestContainer)component).DynamicBackingValue;
            public override void ResetValue(object component) => ((DynamicPropertyTestContainer)component).DynamicBackingValue = null;
            public override void SetValue(object component, object value) => ((DynamicPropertyTestContainer)component).DynamicBackingValue = (string)value;
            public override bool ShouldSerializeValue(object component) => false;
        }
    }

    private sealed class MutableCustomTypeDescriptorTarget(string initialValue) : CustomTypeDescriptor
    {
        public const string DynamicPropName = "InstanceDynamicProp";

        public string DynamicValue { get; set; } = initialValue;

        public override PropertyDescriptorCollection GetProperties()
        {
            if (DynamicValue == null)
                return PropertyDescriptorCollection.Empty;

            return new PropertyDescriptorCollection([new InstancePropertyDescriptor()]);
        }

        public override PropertyDescriptorCollection GetProperties(Attribute[] attributes) => GetProperties();

        public override object GetPropertyOwner(PropertyDescriptor pd) => this;

        private sealed class InstancePropertyDescriptor() : PropertyDescriptor(DynamicPropName, null)
        {
            public override Type ComponentType => typeof(MutableCustomTypeDescriptorTarget);
            public override bool IsReadOnly => false;
            public override Type PropertyType => typeof(string);
            public override bool CanResetValue(object component) => false;
            public override object GetValue(object component) => ((MutableCustomTypeDescriptorTarget)component).DynamicValue;
            public override void ResetValue(object component) => ((MutableCustomTypeDescriptorTarget)component).DynamicValue = null;
            public override void SetValue(object component, object value) => ((MutableCustomTypeDescriptorTarget)component).DynamicValue = (string)value;
            public override bool ShouldSerializeValue(object component) => false;
        }
    }

    private sealed class MutableCollectionElement
    {
        public string Label { get; set; }
        public int Weight { get; set; }
        public byte[] Payload { get; set; }
    }

    private sealed class MutableImmutableArrayHolder(int? requiredLength)
    {
        private ImmutableArray<MutableCollectionElement> items = ImmutableArray<MutableCollectionElement>.Empty;
        public List<ImmutableArray<MutableCollectionElement>> ObservedWrites { get; } = [];

        public ImmutableArray<MutableCollectionElement> Items
        {
            get => items;
            set
            {
                if (requiredLength.HasValue && value.Length != requiredLength.Value)
                    throw new ArgumentException($"Expected exactly {requiredLength.Value} elements.");
                ObservedWrites.Add(value);
                items = value;
            }
        }
    }

    private sealed class MutableElementArrayHolder(int? requiredLength)
    {
        private MutableCollectionElement[] items = [];

        public MutableCollectionElement[] Items
        {
            get => items;
            set
            {
                if (requiredLength.HasValue && (value == null || value.Length != requiredLength.Value))
                    throw new ArgumentException($"Expected exactly {requiredLength.Value} elements.");
                items = value;
            }
        }
    }

    private sealed class ReadOnlyArrayHolder(MutableCollectionElement[] items)
    {
        public MutableCollectionElement[] Items { get; } = items;
    }

    private sealed class LegacyLinkHolder
    {
        public IpLink[] Links { get; set; }
    }

    private sealed class FixedLengthImmutableHolder(int? requiredLength)
    {
        private ImmutableArray<int> values = ImmutableArray<int>.Empty;

        public ImmutableArray<int> Values
        {
            get => values;
            set
            {
                if (requiredLength.HasValue && value.Length != requiredLength.Value)
                    throw new ArgumentException($"Expected exactly {requiredLength.Value} elements.");
                values = value;
            }
        }
    }

    private sealed class ColorTestHolder
    {
        public AssetColor LegacyColor { get; set; }
        public Rgba EvilRgba { get; set; }
        public Rgb EvilRgb { get; set; }
    }

    private sealed class RecordingChangeNotifier : IAssetPropertyChangeNotifier
    {
        public int NotificationCount { get; private set; }
        public void NotifyPropertyChanged() => NotificationCount++;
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

    private sealed class FakeLinkEditorService(Func<GameVersion, IpLink[], LinkType, uint, IpLink[]> callback) : ILinkEditorService
    {
        public IpLink[] EditLinks(GameVersion game, IpLink[] currentLinks, LinkType linkType, uint ownerAssetID) =>
            callback(game, currentLinks, linkType, ownerAssetID);
    }

    private sealed class FakeCollectionEditorService(Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> callback) : ICollectionEditorService
    {
        public Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options) =>
            callback(game, elementType, items, options);
    }
}
