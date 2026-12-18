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
using Endianness = IndustrialPark.Endianness;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest;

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

        // 2. Heterogeneous multi-target where target 0 accepts new length and target 1 rejects it -> target 0 rolled back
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

        bool valid = AssetPropertyCollectionEditor.TryValidateImmutableArrayCommit(
            heteroContext,
            options: null,
            originalValue: null,
            candidateValue: ImmutableArray.Create(10, 20),
            out string errorMessage);

        Assert.False(valid);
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
