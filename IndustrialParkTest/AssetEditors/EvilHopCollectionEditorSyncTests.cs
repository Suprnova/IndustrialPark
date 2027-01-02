using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Reflection;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.AssetEditors;

public sealed class EvilHopCollectionEditorSyncTests
{
    [Fact]
    public void LinkListEditor_EvilHopInPlaceLists_NotifyOnConfirmAndNotOnCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. BaseAsset.Links
        var portal = new PortalAsset { Id = new AssetId(0x10000001u) };
        var linksProp = TypeDescriptor.GetProperties(typeof(PortalAsset))[nameof(EvilBaseAsset.Links)];
        Assert.NotNull(linksProp);
        VerifyLinkListInPlaceNotification(
            portal,
            linksProp,
            portal.Links,
            LinkType.Normal,
            () => [new IpLink(GameVersion.BFBB) { LinkType = LinkType.Normal, TargetAsset = 0x20000001u }],
            () => portal.Links.Count);

        // 2. ScriptAsset.Events
        var script = new ScriptAsset { Id = new AssetId(0x10000002u) };
        var scriptEventsProp = TypeDescriptor.GetProperties(typeof(ScriptAsset))[nameof(ScriptAsset.Events)];
        Assert.NotNull(scriptEventsProp);
        VerifyLinkListInPlaceNotification(
            script,
            scriptEventsProp,
            script.Events,
            LinkType.Timed,
            () => [new IpLink(GameVersion.BFBB) { LinkType = LinkType.Timed, Time = 1.5f, TargetAsset = 0x20000002u }],
            () => script.Events.Count);

        // 3. ProgressScriptAsset.Events
        var progress = new ProgressScriptAsset { Id = new AssetId(0x10000003u) };
        var progressEventsProp = TypeDescriptor.GetProperties(typeof(ProgressScriptAsset))[nameof(ProgressScriptAsset.Events)];
        Assert.NotNull(progressEventsProp);
        VerifyLinkListInPlaceNotification(
            progress,
            progressEventsProp,
            progress.Events,
            LinkType.Progress,
            () => [new IpLink(GameVersion.BFBB) { LinkType = LinkType.Progress, Time = 0.5f, TargetAsset = 0x20000003u }],
            () => progress.Events.Count);
    }

    private static void VerifyLinkListInPlaceNotification(
        EvilAsset asset,
        PropertyDescriptor prop,
        object listValue,
        LinkType linkType,
        Func<IpLink[]> makeEditedLinks,
        Func<int> getCount)
    {
        var notifier = new RecordingChangeNotifier();
        var context = new SimpleContext(DynamicTypeDescriptor.Create(asset), prop);
        var editor = new LinkListEditor();

        // Cancel -> 0 notifications, list untouched
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, _, _, _) => null))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, linkType, asset.Id.Value)))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        object cancelResult = editor.EditValue(context, cancelProvider, listValue);
        Assert.Same(listValue, cancelResult);
        Assert.Equal(0, getCount());
        Assert.Equal(0, notifier.NotificationCount);

        // Confirm -> same list reference mutated in place, exactly 1 notification
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, _, _, _) => makeEditedLinks()))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, linkType, asset.Id.Value)))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        object confirmResult = editor.EditValue(context, confirmProvider, listValue);
        Assert.Same(listValue, confirmResult);
        Assert.Equal(1, getCount());
        Assert.Equal(1, notifier.NotificationCount);
    }

    [Fact]
    public void LinkListEditor_ReplacementArrays_DoNotTriggerInPlaceNotifier()
    {
        var notifier = new RecordingChangeNotifier();
        var editor = new LinkListEditor();
        var context = new SimpleContext(null, null);

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((game, _, linkType, _) =>
                [new IpLink(game) { LinkType = linkType, TargetAsset = 0x30000001u }]))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0x10u)))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        // Legacy Link[] returns a new array -> PropertyValueChanged handles sync, so notifier must not fire
        IpLink[] originalLegacy = [];
        object editedLegacy = editor.EditValue(context, provider, originalLegacy);
        Assert.NotSame(originalLegacy, editedLegacy);
        var updatedLegacy = Assert.IsType<IpLink[]>(editedLegacy);
        Assert.Single(updatedLegacy);
        Assert.Equal(0, notifier.NotificationCount);

        // Fixed-size EvilLink[] returns a new array -> notifier must not fire
        EvilLink[] originalEvil = [];
        object editedEvil = editor.EditValue(context, provider, originalEvil);
        Assert.NotSame(originalEvil, editedEvil);
        var updatedEvil = Assert.IsType<EvilLink[]>(editedEvil);
        Assert.Single(updatedEvil);
        Assert.Equal(0, notifier.NotificationCount);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_InPlaceIList_NotifiesOnConfirmAndNotOnCancel()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var lightKit = new LightKitAsset();
        var lightsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(lightKit))[nameof(LightKitAsset.Lights)];
        Assert.NotNull(lightsProp);

        var notifier = new RecordingChangeNotifier();
        var editor = new AssetPropertyCollectionEditor();
        var context = new SimpleContext(DynamicTypeDescriptor.Create(lightKit), lightsProp);

        // Cancel -> 0 notifications, list untouched
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => null))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        object cancelResult = editor.EditValue(context, cancelProvider, lightKit.Lights);
        Assert.Same(lightKit.Lights, cancelResult);
        Assert.Empty(lightKit.Lights);
        Assert.Equal(0, notifier.NotificationCount);

        // Confirm -> mutates in place, exactly 1 notification
        var newLight = new LightKitAsset.Light();
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, _, _) =>
            {
                Assert.Equal(typeof(LightKitAsset.Light), elementType);
                return new[] { newLight };
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        object confirmResult = editor.EditValue(context, confirmProvider, lightKit.Lights);
        Assert.Same(lightKit.Lights, confirmResult);
        Assert.Single(lightKit.Lights);
        Assert.Same(newLight, lightKit.Lights[0]);
        Assert.Equal(1, notifier.NotificationCount);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_ReplacementArrayAndImmutableArray_DoNotTriggerInPlaceNotifier()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var notifier = new RecordingChangeNotifier();
        var editor = new AssetPropertyCollectionEditor();
        var context = new SimpleContext(null, null);

        // Plain array -> replacement returned, 0 notifier calls
        var arrayProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => new[] { 10, 20 }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        int[] originalArray = [1];
        object editedArray = editor.EditValue(context, arrayProvider, originalArray);
        Assert.NotSame(originalArray, editedArray);
        Assert.Equal([10, 20], Assert.IsType<int[]>(editedArray));
        Assert.Equal(0, notifier.NotificationCount);

        // ImmutableArray<AssetId> -> replacement returned, 0 notifier calls
        var immProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, _, _) =>
            {
                Assert.Equal(typeof(AssetIdWrapper), elementType);
                return new[] { new AssetIdWrapper(0x11111111u), new AssetIdWrapper(0x22222222u) };
            }))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        ImmutableArray<AssetId> originalImmutable = ImmutableArray.Create(new AssetId(0x00000001u));
        object editedImmutable = editor.EditValue(context, immProvider, originalImmutable);
        var updatedImmutable = Assert.IsType<ImmutableArray<AssetId>>(editedImmutable);
        Assert.Equal([new AssetId(0x11111111u), new AssetId(0x22222222u)], updatedImmutable.ToArray());
        Assert.Equal(0, notifier.NotificationCount);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_ImmutableArray_RoundTripsAndHandlesDefaultWithoutThrowing()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. default(ImmutableArray<AssetId>) and default(ImmutableArray<float>) do not throw
        ImmutableArray<AssetId> defaultIds = default;
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(defaultIds, out Type idElemType));
        Assert.Equal(typeof(AssetId), idElemType);

        Array copiedDefaultIds = AssetPropertyCollectionEditor.CopyToTypedArray(defaultIds, idElemType);
        Assert.Empty(Assert.IsType<AssetId[]>(copiedDefaultIds));

        ImmutableArray<float> defaultFloats = default;
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(defaultFloats, out Type floatElemType));
        Assert.Equal(typeof(float), floatElemType);
        Assert.Empty(Assert.IsType<float[]>(AssetPropertyCollectionEditor.CopyToTypedArray(defaultFloats, floatElemType)));

        object appliedEmpty = AssetPropertyCollectionEditor.ApplyEditedResult(
            Array.Empty<AssetIdWrapper>(),
            typeof(AssetId),
            defaultIds,
            out bool mutatedEmpty);
        Assert.False(mutatedEmpty);
        var emptyResult = Assert.IsType<ImmutableArray<AssetId>>(appliedEmpty);
        Assert.False(emptyResult.IsDefault);
        Assert.Empty(emptyResult);

        // 2. TaskBoxDynamicAsset.Stages round-trip via PropertyDescriptor.SetValue (fixed 6 elements in EvilHop)
        var taskBox = new TaskBoxDynamicAsset();
        DynamicTypeDescriptor wrappedTaskBox = DynamicTypeDescriptor.Create(taskBox);
        PropertyDescriptor stagesProp = TypeDescriptor.GetProperties(wrappedTaskBox)[nameof(TaskBoxDynamicAsset.Stages)];
        Assert.NotNull(stagesProp);
        Assert.IsType<AssetPropertyCollectionEditor>(stagesProp.GetEditor(typeof(UITypeEditor)));

        AssetId[] expectedStages =
        [
            new AssetId(0xAAAA0001u),
            new AssetId(0xAAAA0002u),
            new AssetId(0xAAAA0003u),
            new AssetId(0xAAAA0004u),
            new AssetId(0xAAAA0005u),
            new AssetId(0xAAAA0006u)
        ];

        var editor = new AssetPropertyCollectionEditor();
        var stagesService = new FakeCollectionEditorService((_, elementType, items, _) =>
        {
            Assert.Equal(typeof(AssetIdWrapper), elementType);
            Assert.Equal(6, items.Length);
            return expectedStages.Select(id => new AssetIdWrapper(id.Value)).ToArray();
        });
        var stagesProvider = new DictionaryServiceProvider().Register<ICollectionEditorService>(stagesService);

        object editedStages = editor.EditValue(
            new SimpleContext(wrappedTaskBox, stagesProp),
            stagesProvider,
            stagesProp.GetValue(taskBox));
        Assert.IsType<ImmutableArray<AssetId>>(editedStages);

        stagesProp.SetValue(taskBox, editedStages);
        Assert.Equal(expectedStages, taskBox.Stages.ToArray());

        // 3. RingControlDynamicAsset.Physical.Sounds round-trip via EvilHopPhysicalTypeConverter + PropertyDescriptor.SetValue
        var ringControl = new RingControlDynamicAsset();

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(ringControl))[nameof(RingControlDynamicAsset.Physical)];
        Assert.NotNull(physicalProp);
        PropertyDescriptorCollection physicalChildren = physicalProp.Converter.GetProperties(
            new SimpleContext(ringControl, physicalProp),
            ringControl.Physical,
            [BrowsableAttribute.Yes]);
        PropertyDescriptor soundsProp = physicalChildren[nameof(Physical.IRingControlDynamicAsset.Sounds)];
        Assert.NotNull(soundsProp);
        Assert.IsType<AssetPropertyCollectionEditor>(soundsProp.GetEditor(typeof(UITypeEditor)));

        AssetId[] expectedSounds = null;
        var soundsService = new FakeCollectionEditorService((_, elementType, items, _) =>
        {
            Assert.Equal(typeof(AssetIdWrapper), elementType);
            int count = items.Length > 0 ? items.Length : 4;
            expectedSounds = Enumerable.Range(1, count).Select(i => new AssetId(0xBBBB0000u + (uint)i)).ToArray();
            return expectedSounds.Select(id => new AssetIdWrapper(id.Value)).ToArray();
        });
        var soundsProvider = new DictionaryServiceProvider().Register<ICollectionEditorService>(soundsService);

        object editedSounds = editor.EditValue(
            new SimpleContext(ringControl.Physical, soundsProp),
            soundsProvider,
            soundsProp.GetValue(ringControl.Physical));
        Assert.IsType<ImmutableArray<AssetId>>(editedSounds);

        soundsProp.SetValue(ringControl.Physical, editedSounds);
        Assert.NotNull(expectedSounds);
        Assert.Equal(expectedSounds, ringControl.Physical.Sounds.ToArray());
    }

    [Fact]
    public void AssetReferencePropertyGrid_ExposesPropertyChangeNotifierViaSite()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var grid = new AssetReferencePropertyGrid();
        Assert.NotNull(grid.Site);
        Assert.Null(grid.Site.GetService(typeof(IAssetPropertyChangeNotifier)));

        var notifier = new RecordingChangeNotifier();
        grid.PropertyChangeNotifier = notifier;

        Assert.Same(notifier, grid.Site.GetService(typeof(IAssetPropertyChangeNotifier)));
    }

    [Fact]
    public void SingleAndMultiAssetEditor_PropertyChangeNotifiers_SyncHostsScopesGizmoCacheAndGridRefresh()
    {
        // Single-edit EvilHop host
        var evilHost = AssetHost.FromEvilHop(new LightKitAsset { Id = new AssetId(0x50000001u) }, GameVersion.BFBB, Platform.GameCube);
        var singleEvents = new List<bool>();
        evilHost.AssetPropertyChanged += hard => singleEvents.Add(hard);

        int gizmoInvalidations = 0;
        int gridRefreshes = 0;
        IAssetPropertyChangeNotifier singleNotifier = InternalAssetEditor.CreatePropertyChangeNotifier(
            () => evilHost,
            () => gizmoInvalidations++,
            () => gridRefreshes++);

        singleNotifier.NotifyPropertyChanged();

        Assert.Equal([true], singleEvents);
        Assert.Equal(1, gizmoInvalidations);
        Assert.Equal(1, gridRefreshes);

        // Multi-edit EvilHop hosts grouped into one transaction scope
        var host1 = AssetHost.FromEvilHop(new LightKitAsset { Id = new AssetId(0x50000002u) }, GameVersion.BFBB, Platform.GameCube);
        var host2 = AssetHost.FromEvilHop(new LightKitAsset { Id = new AssetId(0x50000003u) }, GameVersion.BFBB, Platform.GameCube);
        var log = new List<string>();
        host1.AssetPropertyChanged += hard => log.Add($"host1:{hard}");
        host2.AssetPropertyChanged += hard => log.Add($"host2:{hard}");

        var fakeArchive = new object();
        IAssetPropertyChangeNotifier multiNotifier = InternalMultiAssetEditor.CreatePropertyChangeNotifier(
            [host1, host2],
            _ => fakeArchive,
            _ => new CallbackDisposable(
                () => log.Add("scope:enter"),
                () => log.Add("scope:exit")),
            () => log.Add("gizmo:invalidate"),
            () => log.Add("grid:refresh"));

        multiNotifier.NotifyPropertyChanged();

        Assert.Equal(
            ["scope:enter", "host1:False", "host2:False", "scope:exit", "gizmo:invalidate", "grid:refresh"],
            log);
    }

    [Fact]
    public void ReflectionSweep_AllOptInEvilHopAssetsDynamicKindsPhysicalInterfacesAndNestedTypes_BindCollectionEditors()
    {
        AssetMetadataRegistration.EnsureRegistered();

        MethodInfo createAssetMethod = typeof(EvilHopStoragePolicy).GetMethod(
            "CreateDefaultAsset",
            BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo createDynamicMethod = typeof(EvilHopStoragePolicy).GetMethod(
            "CreateDefaultDynamicAsset",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(createAssetMethod);
        Assert.NotNull(createDynamicMethod);

        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        var visitedTypes = new HashSet<Type>();
        int collectionPropsChecked = 0;
        int linkPropsChecked = 0;
        int byteArrayPropsChecked = 0;
        int stringPropsChecked = 0;

        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            var instance = (EvilAsset)createAssetMethod.Invoke(null, [assetType]);
            Assert.NotNull(instance);
            VerifyTypeRecursive(
                instance.GetType(),
                instance,
                visitedTypes,
                ref collectionPropsChecked,
                ref linkPropsChecked,
                ref byteArrayPropsChecked,
                ref stringPropsChecked);
        }

        foreach (DynamicKind dynamicKind in EvilHopStoragePolicy.OptInDynamicKinds)
        {
            var instance = (EvilAsset)createDynamicMethod.Invoke(null, [dynamicKind]);
            Assert.NotNull(instance);
            VerifyTypeRecursive(
                instance.GetType(),
                instance,
                visitedTypes,
                ref collectionPropsChecked,
                ref linkPropsChecked,
                ref byteArrayPropsChecked,
                ref stringPropsChecked);
        }

        // Also explicitly verify direct TypeDescriptor lookup on nested collection-bearing types and Physical interfaces
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(DestructibleAsset.State))[nameof(DestructibleAsset.State.AnimationIds)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(CreditsAsset.Section))[nameof(CreditsAsset.Section.Presets)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(CreditsAsset.Section))[nameof(CreditsAsset.Section.Hunks)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(CreditsAsset.Preset))[nameof(CreditsAsset.Preset.Textboxes)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(CreditsAsset.Preset))[nameof(CreditsAsset.Preset.Textures)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(Physical.IRingControlDynamicAsset))[nameof(Physical.IRingControlDynamicAsset.Sounds)]?.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(
            TypeDescriptor.GetProperties(typeof(TaskBoxDynamicAsset))[nameof(TaskBoxDynamicAsset.Stages)]?.GetEditor(typeof(UITypeEditor)));

        // Verify explicit registrations preserve custom categories, display names, and AssetPropertyCollectionOptionsAttribute
        PropertyDescriptor shrapnelFrags = TypeDescriptor.GetProperties(typeof(ShrapnelAsset))[nameof(ShrapnelAsset.Frags)];
        Assert.Equal("Shrapnel", shrapnelFrags.Category);
        var shrapnelOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(shrapnelFrags.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.True(shrapnelOpts.AllowCopy);

        PropertyDescriptor pipeEntries = TypeDescriptor.GetProperties(typeof(PipeInfoTableAsset))[nameof(PipeInfoTableAsset.Entries)];
        Assert.Equal("Pipe Info Table", pipeEntries.Category);
        var pipeOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(pipeEntries.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.True(pipeOpts.AllowSearch);

        PropertyDescriptor particleCmds = TypeDescriptor.GetProperties(typeof(Physical.IParticleSystemAsset))[nameof(Physical.IParticleSystemAsset.CommandData)];
        Assert.Equal("Commands", particleCmds.DisplayName);
        Assert.Equal("Particle System", particleCmds.Category);
        Assert.IsType<AssetPropertyCollectionEditor>(particleCmds.GetEditor(typeof(UITypeEditor)));

        // Verify non-EvilHop types are NOT auto-bound by AssetTypeDescriptionProvider
        var nonEvilProps = TypeDescriptor.GetProperties(typeof(NonEvilHopSample));
        Assert.IsNotType<AssetPropertyCollectionEditor>(nonEvilProps[nameof(NonEvilHopSample.Numbers)].GetEditor(typeof(UITypeEditor)));
        Assert.IsNotType<AssetPropertyCollectionEditor>(nonEvilProps[nameof(NonEvilHopSample.ImmutableNumbers)].GetEditor(typeof(UITypeEditor)));

        Assert.True(collectionPropsChecked >= 40, $"Expected broad EvilHop collection coverage, checked {collectionPropsChecked}.");
        Assert.True(linkPropsChecked > 0);
        Assert.True(stringPropsChecked > 0);
    }

    private static void VerifyTypeRecursive(
        Type type,
        object instance,
        HashSet<Type> visitedTypes,
        ref int collectionPropsChecked,
        ref int linkPropsChecked,
        ref int byteArrayPropsChecked,
        ref int stringPropsChecked)
    {
        if (type == null || !visitedTypes.Add(type))
            return;

        PropertyDescriptorCollection props = instance is EvilAsset
            ? TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(instance))
            : TypeDescriptor.GetProperties(type);

        foreach (PropertyDescriptor prop in props)
        {
            if (!prop.IsBrowsable)
                continue;

            Type propType = prop.PropertyType;
            object editor = prop.GetEditor(typeof(UITypeEditor));

            if (propType == typeof(string))
            {
                Assert.IsNotType<AssetPropertyCollectionEditor>(editor);
                stringPropsChecked++;
                continue;
            }

            if (propType == typeof(byte[]))
            {
                bool isExplicitParticleCommandData =
                    type == typeof(Physical.IParticleSystemAsset) &&
                    prop.Name == nameof(Physical.IParticleSystemAsset.CommandData);
                if (isExplicitParticleCommandData)
                    Assert.IsType<AssetPropertyCollectionEditor>(editor);
                else
                    Assert.IsNotType<AssetPropertyCollectionEditor>(editor);
                byteArrayPropsChecked++;
                continue;
            }

            if (prop.Name == "Physical" && propType.IsInterface && AssetTypeDescriptionProvider.IsEvilHopType(propType))
            {
                var ifaces = new List<Type> { propType };
                ifaces.AddRange(propType.GetInterfaces());
                foreach (Type iface in ifaces)
                {
                    if (iface == typeof(Physical.IAsset) || iface == typeof(Physical.IBaseAsset))
                        continue;

                    VerifyTypeRecursive(
                        iface,
                        null,
                        visitedTypes,
                        ref collectionPropsChecked,
                        ref linkPropsChecked,
                        ref byteArrayPropsChecked,
                        ref stringPropsChecked);
                }
                continue;
            }

            if (AssetTypeDescriptionProvider.IsConventionEvilHopCollectionType(propType))
            {
                bool isLinkProperty =
                    (typeof(EvilBaseAsset).IsAssignableFrom(type) && prop.Name == nameof(EvilBaseAsset.Links)) ||
                    (typeof(ScriptAsset).IsAssignableFrom(type) && prop.Name == nameof(ScriptAsset.Events)) ||
                    (typeof(ProgressScriptAsset).IsAssignableFrom(type) && prop.Name == nameof(ProgressScriptAsset.Events));

                if (isLinkProperty)
                {
                    Assert.IsType<LinkListEditor>(editor);
                    linkPropsChecked++;
                }
                else
                {
                    Assert.IsType<AssetPropertyCollectionEditor>(editor);
                    collectionPropsChecked++;
                }

                if (TryGetCollectionElementType(propType, out Type elemType) &&
                    AssetTypeDescriptionProvider.IsEvilHopType(elemType) &&
                    !elemType.IsEnum &&
                    !elemType.IsPrimitive)
                {
                    VerifyTypeRecursive(
                        elemType,
                        null,
                        visitedTypes,
                        ref collectionPropsChecked,
                        ref linkPropsChecked,
                        ref byteArrayPropsChecked,
                        ref stringPropsChecked);
                }
                continue;
            }

            if (AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(propType))
            {
                VerifyTypeRecursive(
                    propType,
                    null,
                    visitedTypes,
                    ref collectionPropsChecked,
                    ref linkPropsChecked,
                    ref byteArrayPropsChecked,
                    ref stringPropsChecked);
            }
        }
    }

    private static bool TryGetCollectionElementType(Type type, out Type elementType)
    {
        if (type.IsArray)
        {
            elementType = type.GetElementType();
            return elementType != null;
        }

        if (type.IsGenericType)
        {
            Type genericDef = type.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) || genericDef == typeof(IList<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }
        }

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
            {
                elementType = iface.GetGenericArguments()[0];
                return true;
            }
        }

        elementType = null;
        return false;
    }

    [Fact]
    public void LinkListEditor_NullValues_FallbackToPropertyDescriptorTypeAndHandleCancelAndMissingDescriptor()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var editor = new LinkListEditor();
        var holderProps = TypeDescriptor.GetProperties(typeof(NullEditorTestHolder));

        // 1. null Link[]
        VerifyNullLinkEdit<IpLink[]>(
            editor,
            holderProps[nameof(NullEditorTestHolder.LegacyLinks)],
            new NullEditorTestHolder(),
            LinkType.Normal,
            result =>
            {
                Assert.Single(result);
                Assert.Equal(0x40000001u, (uint)result[0].TargetAsset);
                Assert.Equal(LinkType.Normal, result[0].LinkType);
            });

        // 2. null List<EvilLink> and EvilHop PortalAsset.Links (Collection<EvilLink>)
        VerifyNullLinkEdit<List<EvilLink>>(
            editor,
            holderProps[nameof(NullEditorTestHolder.EvilLinkList)],
            new NullEditorTestHolder(),
            LinkType.Normal,
            result =>
            {
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].DestinationAssetId);
            });

        var portal = new PortalAsset { Id = new AssetId(0x10000010u) };
        PropertyDescriptor portalLinksProp = TypeDescriptor.GetProperties(typeof(PortalAsset))[nameof(EvilBaseAsset.Links)];
        Assert.NotNull(portalLinksProp);
        VerifyNullLinkEdit<Collection<EvilLink>>(
            editor,
            portalLinksProp,
            DynamicTypeDescriptor.Create(portal),
            LinkType.Normal,
            result =>
            {
                Assert.True(portalLinksProp.PropertyType.IsInstanceOfType(result));
                Assert.Same(portal.Links, result);
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].DestinationAssetId);
            },
            expectedNotifications: 1);

        // 3. null EvilLink[]
        VerifyNullLinkEdit<EvilLink[]>(
            editor,
            holderProps[nameof(NullEditorTestHolder.EvilLinkArray)],
            new NullEditorTestHolder(),
            LinkType.Normal,
            result =>
            {
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].DestinationAssetId);
            });

        // 4. null List<ScriptAsset.ScriptEvent> and EvilHop ScriptAsset.Events (Collection<ScriptEvent>)
        VerifyNullLinkEdit<List<ScriptAsset.ScriptEvent>>(
            editor,
            holderProps[nameof(NullEditorTestHolder.ScriptEventList)],
            new NullEditorTestHolder(),
            LinkType.Timed,
            result =>
            {
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].WidgetId);
            });

        var script = new ScriptAsset { Id = new AssetId(0x10000011u) };
        PropertyDescriptor scriptEventsProp = TypeDescriptor.GetProperties(typeof(ScriptAsset))[nameof(ScriptAsset.Events)];
        Assert.NotNull(scriptEventsProp);
        VerifyNullLinkEdit<Collection<ScriptAsset.ScriptEvent>>(
            editor,
            scriptEventsProp,
            DynamicTypeDescriptor.Create(script),
            LinkType.Timed,
            result =>
            {
                Assert.True(scriptEventsProp.PropertyType.IsInstanceOfType(result));
                Assert.Same(script.Events, result);
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].WidgetId);
            },
            expectedNotifications: 1);

        // 5. null List<ProgressScriptAsset.ProgressEvent> and EvilHop ProgressScriptAsset.Events (Collection<ProgressEvent>)
        VerifyNullLinkEdit<List<ProgressScriptAsset.ProgressEvent>>(
            editor,
            holderProps[nameof(NullEditorTestHolder.ProgressEventList)],
            new NullEditorTestHolder(),
            LinkType.Progress,
            result =>
            {
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].WidgetId);
            });

        var progress = new ProgressScriptAsset { Id = new AssetId(0x10000012u) };
        PropertyDescriptor progressEventsProp = TypeDescriptor.GetProperties(typeof(ProgressScriptAsset))[nameof(ProgressScriptAsset.Events)];
        Assert.NotNull(progressEventsProp);
        VerifyNullLinkEdit<Collection<ProgressScriptAsset.ProgressEvent>>(
            editor,
            progressEventsProp,
            DynamicTypeDescriptor.Create(progress),
            LinkType.Progress,
            result =>
            {
                Assert.True(progressEventsProp.PropertyType.IsInstanceOfType(result));
                Assert.Same(progress.Events, result);
                Assert.Single(result);
                Assert.Equal(new AssetId(0x40000001u), result[0].WidgetId);
            },
            expectedNotifications: 1);

        // 6. Both value and PropertyDescriptor are null -> safe no-op without invoking editor or throwing
        int calls = 0;
        var notifier = new RecordingChangeNotifier();
        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, _, _, _) => { calls++; return []; }))
            .Register<IAssetPropertyChangeNotifier>(notifier);
        Assert.Null(editor.EditValue(new SimpleContext(null, null), provider, null));
        Assert.Equal(0, calls);
        Assert.Equal(0, notifier.NotificationCount);
    }

    private static void VerifyNullLinkEdit<TExpected>(
        LinkListEditor editor,
        PropertyDescriptor prop,
        object instance,
        LinkType expectedLinkType,
        Action<TExpected> assertResult,
        int expectedNotifications = 0)
    {
        Assert.NotNull(prop);
        var context = new SimpleContext(instance, prop);
        var notifier = new RecordingChangeNotifier();

        // Cancel -> returns null without notifying
        int cancelCalls = 0;
        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, linkType, _) =>
            {
                cancelCalls++;
                Assert.Empty(currentLinks);
                Assert.Equal(expectedLinkType, linkType);
                return null;
            }))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, expectedLinkType, 0x100u)))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        Assert.Null(editor.EditValue(context, cancelProvider, null));
        Assert.Equal(1, cancelCalls);
        Assert.Equal(0, notifier.NotificationCount);

        // Confirm -> receives empty Link[], returns expected type with expected notification count
        int confirmCalls = 0;
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((game, currentLinks, linkType, _) =>
            {
                confirmCalls++;
                Assert.Empty(currentLinks);
                Assert.Equal(expectedLinkType, linkType);
                return [new IpLink(game) { LinkType = linkType, TargetAsset = 0x40000001u }];
            }))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, expectedLinkType, 0x100u)))
            .Register<IAssetPropertyChangeNotifier>(notifier);

        object edited = editor.EditValue(context, confirmProvider, null);
        Assert.Equal(1, confirmCalls);
        Assert.Equal(expectedNotifications, notifier.NotificationCount);
        var typed = Assert.IsType<TExpected>(edited);
        assertResult(typed);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_NullAndReadOnlyValues_ResolveFromPropertyDescriptorAndReturnAssignableTypes()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // TryResolveCollectionElementType fallback checks
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, typeof(ImmutableArray<AssetId>), out Type immElem));
        Assert.Equal(typeof(AssetId), immElem);
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, typeof(List<int>), out Type listElem));
        Assert.Equal(typeof(int), listElem);
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, typeof(int[]), out Type arrElem));
        Assert.Equal(typeof(int), arrElem);
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, typeof(IList<string>), out Type ifaceElem));
        Assert.Equal(typeof(string), ifaceElem);
        Assert.True(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, typeof(IList), out Type nonGenericElem));
        Assert.Equal(typeof(object), nonGenericElem);
        Assert.False(AssetPropertyCollectionEditor.TryResolveCollectionElementType(null, null, out Type missingElem));
        Assert.Null(missingElem);

        var editor = new AssetPropertyCollectionEditor();
        var holder = new NullEditorTestHolder();
        var holderProps = TypeDescriptor.GetProperties(typeof(NullEditorTestHolder));

        // 1. null ImmutableArray<AssetId>
        {
            PropertyDescriptor prop = holderProps[nameof(NullEditorTestHolder.AssetIds)];
            var notifier = new RecordingChangeNotifier();
            var context = new SimpleContext(holder, prop);

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(AssetIdWrapper), elementType);
                    Assert.Empty(items);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(AssetIdWrapper), elementType);
                    Assert.Empty(items);
                    return new[] { new AssetIdWrapper(0x12345678u) };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<ImmutableArray<AssetId>>(edited);
            Assert.Equal([new AssetId(0x12345678u)], updated.ToArray());
            Assert.True(prop.PropertyType.IsInstanceOfType(edited));
            Assert.Equal(0, notifier.NotificationCount);
        }

        // 2. null List<int>
        {
            PropertyDescriptor prop = holderProps[nameof(NullEditorTestHolder.IntList)];
            var notifier = new RecordingChangeNotifier();
            var context = new SimpleContext(holder, prop);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(PrimitiveValueWrapper<int>), elementType);
                    Assert.Empty(items);
                    return new[] { new PrimitiveValueWrapper<int>(7), new PrimitiveValueWrapper<int>(9) };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<List<int>>(edited);
            Assert.Equal([7, 9], updated);
            Assert.True(prop.PropertyType.IsInstanceOfType(edited));
            Assert.Equal(0, notifier.NotificationCount);
        }

        // 3. null int[]
        {
            PropertyDescriptor prop = holderProps[nameof(NullEditorTestHolder.IntArray)];
            var notifier = new RecordingChangeNotifier();
            var context = new SimpleContext(holder, prop);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(PrimitiveValueWrapper<int>), elementType);
                    Assert.Empty(items);
                    return new[] { new PrimitiveValueWrapper<int>(42) };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<int[]>(edited);
            Assert.Equal([42], updated);
            Assert.True(prop.PropertyType.IsInstanceOfType(edited));
            Assert.Equal(0, notifier.NotificationCount);
        }

        // 4. null concrete IList subclass with default constructor
        {
            PropertyDescriptor prop = holderProps[nameof(NullEditorTestHolder.CustomCollection)];
            var notifier = new RecordingChangeNotifier();
            var context = new SimpleContext(holder, prop);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(PrimitiveValueWrapper<int>), elementType);
                    Assert.Empty(items);
                    return new[] { new PrimitiveValueWrapper<int>(3), new PrimitiveValueWrapper<int>(4) };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<CustomIntCollection>(edited);
            Assert.Equal([3, 4], updated);
            Assert.True(prop.PropertyType.IsInstanceOfType(edited));
            Assert.Equal(0, notifier.NotificationCount);
        }

        // 5. Read-only IList<int> -> returns assignable List<int> without mutating original or firing in-place notifier
        {
            PropertyDescriptor prop = holderProps[nameof(NullEditorTestHolder.IntIList)];
            IList<int> readOnlyOriginal = new ReadOnlyCollection<int>([1, 2]);
            var notifier = new RecordingChangeNotifier();
            var context = new SimpleContext(holder, prop);

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => null))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Same(readOnlyOriginal, editor.EditValue(context, cancelProvider, readOnlyOriginal));
            Assert.Equal(0, notifier.NotificationCount);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(PrimitiveValueWrapper<int>), elementType);
                    Assert.Equal(2, items.Length);
                    return new[] { new PrimitiveValueWrapper<int>(10), new PrimitiveValueWrapper<int>(20), new PrimitiveValueWrapper<int>(30) };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            object edited = editor.EditValue(context, confirmProvider, readOnlyOriginal);
            var updated = Assert.IsType<List<int>>(edited);
            Assert.Equal([10, 20, 30], updated);
            Assert.True(prop.PropertyType.IsInstanceOfType(edited));
            Assert.Equal([1, 2], readOnlyOriginal);
            Assert.Equal(0, notifier.NotificationCount);
        }

        // 6. Both value and PropertyDescriptor are null -> safe no-op without throwing
        {
            int calls = 0;
            var notifier = new RecordingChangeNotifier();
            var provider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => { calls++; return Array.Empty<object>(); }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Null(editor.EditValue(new SimpleContext(null, null), provider, null));
            Assert.Equal(0, calls);
            Assert.Equal(0, notifier.NotificationCount);
        }
    }

    [Fact]
    public void MultiSelectedObjectArrayContext_NullMergedValues_OpenEditorsPreserveCancelAndReturnAssignableTypes()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Multi-selected PortalAssets with null merged Links in LinkListEditor
        {
            var portal1 = new PortalAsset { Id = new AssetId(0x60000001u) };
            var portal2 = new PortalAsset { Id = new AssetId(0x60000002u) };
            object[] multiSelection = [DynamicTypeDescriptor.Create(portal1), DynamicTypeDescriptor.Create(portal2)];
            PropertyDescriptor linksProp = TypeDescriptor.GetProperties(typeof(PortalAsset))[nameof(EvilBaseAsset.Links)];
            Assert.NotNull(linksProp);

            var context = new SimpleContext(multiSelection, linksProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new LinkListEditor();

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ILinkEditorService>(new FakeLinkEditorService((_, currentLinks, _, _) =>
                {
                    Assert.Empty(currentLinks);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);

            var confirmProvider = new DictionaryServiceProvider()
                .Register<ILinkEditorService>(new FakeLinkEditorService((game, currentLinks, linkType, ownerId) =>
                {
                    Assert.Empty(currentLinks);
                    Assert.Equal(LinkType.Normal, linkType);
                    Assert.Equal(portal1.Id.Value, ownerId);
                    return [new IpLink(game) { LinkType = linkType, TargetAsset = 0x70000001u }];
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<Collection<EvilLink>>(edited);
            Assert.True(linksProp.PropertyType.IsInstanceOfType(edited));
            Assert.Single(updated);
            Assert.Equal(new AssetId(0x70000001u), updated[0].DestinationAssetId);
            Assert.Single(portal1.Links);
            Assert.Single(portal2.Links);
            Assert.NotSame(portal1.Links[0], portal2.Links[0]);
            Assert.Equal(new AssetId(0x70000001u), portal2.Links[0].DestinationAssetId);
            Assert.Equal(1, notifier.NotificationCount);
        }

        // 2. Multi-selected LightKitAssets with null merged Lights (Collection<Light>) in AssetPropertyCollectionEditor
        {
            var kit1 = new LightKitAsset { Id = new AssetId(0x60000010u) };
            var kit2 = new LightKitAsset { Id = new AssetId(0x60000011u) };
            object[] multiSelection = [DynamicTypeDescriptor.Create(kit1), DynamicTypeDescriptor.Create(kit2)];
            PropertyDescriptor lightsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(kit1))[nameof(LightKitAsset.Lights)];
            Assert.NotNull(lightsProp);

            var context = new SimpleContext(multiSelection, lightsProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(LightKitAsset.Light), elementType);
                    Assert.Empty(items);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);

            var editedLight = new LightKitAsset.Light();
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(LightKitAsset.Light), elementType);
                    Assert.Empty(items);
                    return new[] { editedLight };
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            object edited = editor.EditValue(context, confirmProvider, null);
            var updated = Assert.IsType<Collection<LightKitAsset.Light>>(edited);
            Assert.True(lightsProp.PropertyType.IsInstanceOfType(edited));
            Assert.Single(updated);
            Assert.Single(kit1.Lights);
            Assert.Single(kit2.Lights);
            Assert.NotSame(kit1.Lights[0], kit2.Lights[0]);
            Assert.Equal(1, notifier.NotificationCount);
        }

        // 3. Multi-selected TaskBoxDynamicAssets with null merged Stages (ImmutableArray<AssetId>) in AssetPropertyCollectionEditor
        {
            var box1 = new TaskBoxDynamicAsset { Id = new AssetId(0x60000020u) };
            var box2 = new TaskBoxDynamicAsset { Id = new AssetId(0x60000021u) };
            object[] multiSelection = [DynamicTypeDescriptor.Create(box1), DynamicTypeDescriptor.Create(box2)];
            PropertyDescriptor stagesProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(box1))[nameof(TaskBoxDynamicAsset.Stages)];
            Assert.NotNull(stagesProp);

            var context = new SimpleContext(multiSelection, stagesProp);
            var notifier = new RecordingChangeNotifier();
            var editor = new AssetPropertyCollectionEditor();

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(AssetIdWrapper), elementType);
                    Assert.Equal(6, items.Length);
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);
            Assert.Null(editor.EditValue(context, cancelProvider, null));
            Assert.Equal(0, notifier.NotificationCount);

            AssetId[] expectedStages =
            [
                new AssetId(0x88880001u),
                new AssetId(0x88880002u),
                new AssetId(0x88880003u),
                new AssetId(0x88880004u),
                new AssetId(0x88880005u),
                new AssetId(0x88880006u)
            ];
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(AssetIdWrapper), elementType);
                    Assert.Equal(6, items.Length);
                    return expectedStages.Select(id => new AssetIdWrapper(id.Value)).ToArray();
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            object edited = editor.EditValue(context, confirmProvider, null);
            Assert.Null(edited);
            Assert.Equal(expectedStages, box1.Stages.ToArray());
            Assert.Equal(expectedStages, box2.Stages.ToArray());
            Assert.Equal(1, notifier.NotificationCount);
        }
    }

    [Fact]
    public void AssetPropertyCollectionEditor_CancelLeavesLiveEvilHopAndGenericAssetDataContainerElementsUnchanged()
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        // 1. EvilHop IList<ShrapnelAsset.Fragment> with mutable reference element and nested byte[]
        {
            var shrapnel = new ShrapnelAsset { Id = new AssetId(0x61000001u) };
            var liveFrag = new ShrapnelAsset.Fragment
            {
                Kind = ShrapnelAsset.FragmentKind.Particle,
                Data = [1, 2, 3]
            };
            shrapnel.Frags.Add(liveFrag);

            PropertyDescriptor fragsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(shrapnel))[nameof(ShrapnelAsset.Frags)];
            Assert.NotNull(fragsProp);
            var context = new SimpleContext(DynamicTypeDescriptor.Create(shrapnel), fragsProp);
            var notifier = new RecordingChangeNotifier();

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(ShrapnelAsset.Fragment), elementType);
                    var workingCopy = Assert.Single(items.Cast<ShrapnelAsset.Fragment>());
                    Assert.NotSame(liveFrag, workingCopy);
                    Assert.NotSame(liveFrag.Data, workingCopy.Data);

                    // Mutate working copy heavily, then Cancel (return null)
                    workingCopy.Kind = ShrapnelAsset.FragmentKind.Explosion;
                    workingCopy.Data[0] = 0xFF;
                    return null;
                }))
                .Register<IAssetPropertyChangeNotifier>(notifier);

            object cancelResult = editor.EditValue(context, cancelProvider, shrapnel.Frags);
            Assert.Same(shrapnel.Frags, cancelResult);
            Assert.Equal(0, notifier.NotificationCount);
            Assert.Same(liveFrag, Assert.Single(shrapnel.Frags));
            Assert.Equal(ShrapnelAsset.FragmentKind.Particle, liveFrag.Kind);
            Assert.Equal(new byte[] { 1, 2, 3 }, liveFrag.Data);
        }

        // 2. EvilHop ImmutableArray<SurfaceAsset.UVEffect> with mutable class elements
        {
            var surface = new SurfaceAsset { Id = new AssetId(0x61000002u) };
            surface.Uvfxs[0].IsEnabled = false;
            surface.Uvfxs[0].RotationSpeed = 12.5f;

            PropertyDescriptor uvfxsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(surface))[nameof(SurfaceAsset.Uvfxs)];
            Assert.NotNull(uvfxsProp);
            var context = new SimpleContext(DynamicTypeDescriptor.Create(surface), uvfxsProp);

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(SurfaceAsset.UVEffect), elementType);
                    var workingCopies = items.Cast<SurfaceAsset.UVEffect>().ToArray();
                    Assert.NotSame(surface.Uvfxs[0], workingCopies[0]);

                    workingCopies[0].IsEnabled = true;
                    workingCopies[0].RotationSpeed = 999f;
                    return null;
                }));

            object original = surface.Uvfxs;
            object cancelResult = editor.EditValue(context, cancelProvider, original);
            Assert.Equal(original, cancelResult);
            Assert.False(surface.Uvfxs[0].IsEnabled);
            Assert.Equal(12.5f, surface.Uvfxs[0].RotationSpeed);
        }

        // 3. Legacy GenericAssetDataContainer[] (PipeInfo[])
        {
            var livePipe = PipeInfo.Create(GameVersion.BFBB);
            livePipe.Model = 0x11111111u;
            livePipe.SubObjectBits.FlagValueInt = 0x00000005u;

            var holder = new GenericDataArrayHolder { Entries = [livePipe] };
            PropertyDescriptor entriesProp = TypeDescriptor.GetProperties(holder)[nameof(GenericDataArrayHolder.Entries)];
            Assert.NotNull(entriesProp);
            var context = new SimpleContext(holder, entriesProp);

            var cancelProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, elementType, items, _) =>
                {
                    Assert.Equal(typeof(PipeInfo), elementType);
                    var workingCopy = Assert.Single(items.Cast<PipeInfo>());
                    Assert.NotSame(livePipe, workingCopy);
                    Assert.NotSame(livePipe.SubObjectBits, workingCopy.SubObjectBits);

                    workingCopy.Model = 0xDEADBEEFu;
                    workingCopy.SubObjectBits.FlagValueInt = 0xFFFFFFFFu;
                    return null;
                }));

            object cancelResult = editor.EditValue(context, cancelProvider, holder.Entries);
            Assert.Same(holder.Entries, cancelResult);
            Assert.Same(livePipe, Assert.Single(holder.Entries));
            Assert.Equal((AssetID)0x11111111u, livePipe.Model);
            Assert.Equal(0x00000005u, livePipe.SubObjectBits.FlagValueInt);

            // Confirm commits the mutated working copy
            var confirmProvider = new DictionaryServiceProvider()
                .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, items, _) =>
                {
                    var workingCopy = Assert.Single(items.Cast<PipeInfo>());
                    workingCopy.Model = 0x22222222u;
                    return items;
                }));

            var committed = Assert.IsType<PipeInfo[]>(editor.EditValue(context, confirmProvider, holder.Entries));
            Assert.Equal((AssetID)0x22222222u, Assert.Single(committed).Model);
            // Live element still untouched until caller assigns the returned array
            Assert.Equal((AssetID)0x11111111u, livePipe.Model);
        }
    }

    [Fact]
    public void TryValidateImmutableArrayCommit_PerformsZeroWritesOnSuccessAndFailure_AndSingleTargetEditValueReturnsValidatedValue()
    {
        // 1. Successful validation performs zero writes on the live target
        var target = new ProbeRecordingImmutableHolder(requiredLength: null)
        {
            Values = ImmutableArray.Create(1, 2)
        };
        target.ObservedWrites.Clear();

        PropertyDescriptor valuesProp = TypeDescriptor.GetProperties(target)[nameof(ProbeRecordingImmutableHolder.Values)];
        Assert.NotNull(valuesProp);
        var context = new SimpleContext(target, valuesProp);

        bool valid = AssetPropertyCollectionEditor.TryValidateImmutableArrayCommit(
            context,
            options: null,
            originalValue: target.Values,
            candidateValue: ImmutableArray.Create(10, 20, 30),
            out string errorMessage);

        Assert.True(valid);
        Assert.Null(errorMessage);
        Assert.Equal([1, 2], target.Values.ToArray());
        Assert.Empty(target.ObservedWrites);

        // 2. Failing fixed-length metadata validation rejects without any live-target writes
        var flexible = new ProbeRecordingImmutableHolder(requiredLength: null) { Values = ImmutableArray.Create(1, 2) };
        var strict = new ProbeRecordingImmutableHolder(requiredLength: 2) { Values = ImmutableArray.Create(3, 4) };
        flexible.ObservedWrites.Clear();
        strict.ObservedWrites.Clear();

        var fixedOptions = new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowRemove: false, allowCopy: false);
        var multiContext = new SimpleContext(new object[] { flexible, strict }, valuesProp);
        bool failedValid = AssetPropertyCollectionEditor.TryValidateImmutableArrayCommit(
            multiContext,
            options: fixedOptions,
            originalValue: null,
            candidateValue: ImmutableArray.Create(9, 8, 7),
            out string failError);

        Assert.False(failedValid);
        Assert.False(string.IsNullOrEmpty(failError));
        Assert.Empty(flexible.ObservedWrites);
        Assert.Empty(strict.ObservedWrites);
        Assert.Equal([1, 2], flexible.Values.ToArray());
        Assert.Equal([3, 4], strict.Values.ToArray());

        // 3. Single-target EditValue returns validated value with zero writes before caller's single final commit
        target.ObservedWrites.Clear();
        var editor = new AssetPropertyCollectionEditor();
        var confirmProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[]
                {
                    new PrimitiveValueWrapper<int>(100),
                    new PrimitiveValueWrapper<int>(200),
                    new PrimitiveValueWrapper<int>(300)
                }));

        object edited = editor.EditValue(context, confirmProvider, target.Values);
        var validated = Assert.IsType<ImmutableArray<int>>(edited);
        Assert.Equal([100, 200, 300], validated.ToArray());
        Assert.Empty(target.ObservedWrites);
        Assert.Equal([1, 2], target.Values.ToArray());

        // Caller / PropertyGrid performs the single final commit
        valuesProp.SetValue(target, validated);
        Assert.Single(target.ObservedWrites);
        Assert.Equal([100, 200, 300], target.Values.ToArray());
    }

    [Fact]
    public void CollectionEditor_PropertyChangeNotifier_InvokedByNestedAssetPropertyCollectionEditorAndLinkListEditor()
    {
        AssetMetadataRegistration.EnsureRegistered();

        int itemRefreshes = 0;
        int gridRefreshes = 0;
        IAssetPropertyChangeNotifier notifier = CollectionEditorCoordinator.CreatePropertyChangeNotifier(
            () => itemRefreshes++,
            () => gridRefreshes++);

        // 1. Nested AssetPropertyCollectionEditor editing an in-place IList on a collection item (CreditsAsset.Section.Presets)
        var section = new CreditsAsset.Section();
        PropertyDescriptor presetsProp = TypeDescriptor.GetProperties(section)[nameof(CreditsAsset.Section.Presets)];
        Assert.NotNull(presetsProp);
        var collectionEditor = new AssetPropertyCollectionEditor();
        var sectionContext = new SimpleContext(section, presetsProp);

        // Cancel -> 0 refreshes
        var cancelCollectionProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => null))
            .Register<IAssetPropertyChangeNotifier>(notifier);
        collectionEditor.EditValue(sectionContext, cancelCollectionProvider, section.Presets);
        Assert.Equal(0, itemRefreshes);
        Assert.Equal(0, gridRefreshes);

        // Confirm -> 1 item refresh + 1 grid refresh
        var confirmCollectionProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[] { new CreditsAsset.Preset() }))
            .Register<IAssetPropertyChangeNotifier>(notifier);
        collectionEditor.EditValue(sectionContext, confirmCollectionProvider, section.Presets);
        Assert.Single(section.Presets);
        Assert.Equal(1, itemRefreshes);
        Assert.Equal(1, gridRefreshes);

        // 2. Nested LinkListEditor editing an in-place IList<EvilLink>
        var portal = new PortalAsset { Id = new AssetId(0x62000001u) };
        PropertyDescriptor linksProp = TypeDescriptor.GetProperties(typeof(PortalAsset))[nameof(EvilBaseAsset.Links)];
        Assert.NotNull(linksProp);
        var linkEditor = new LinkListEditor();
        var portalContext = new SimpleContext(DynamicTypeDescriptor.Create(portal), linksProp);

        // Cancel -> no additional refreshes
        var cancelLinkProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((_, _, _, _) => null))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, portal.Id.Value)))
            .Register<IAssetPropertyChangeNotifier>(notifier);
        linkEditor.EditValue(portalContext, cancelLinkProvider, portal.Links);
        Assert.Equal(1, itemRefreshes);
        Assert.Equal(1, gridRefreshes);

        // Confirm -> increments both item refresh and grid refresh
        var confirmLinkProvider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(new FakeLinkEditorService((game, _, linkType, _) =>
                [new IpLink(game) { LinkType = linkType, TargetAsset = 0x62000099u }]))
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, portal.Id.Value)))
            .Register<IAssetPropertyChangeNotifier>(notifier);
        linkEditor.EditValue(portalContext, confirmLinkProvider, portal.Links);
        Assert.Single(portal.Links);
        Assert.Equal(2, itemRefreshes);
        Assert.Equal(2, gridRefreshes);

        // 3. On Windows, verify CollectionEditor wires propertyGridItem.PropertyChangeNotifier on construction
        if (OperatingSystem.IsWindows())
        {
            ConstructorInfo ctor = typeof(CollectionEditor).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                [typeof(GameVersion), typeof(Platform?), typeof(Type), typeof(Array), typeof(AssetPropertyCollectionOptionsAttribute), typeof(FormatProfile)],
                null);
            Assert.NotNull(ctor);
            using var dialog = (CollectionEditor)ctor.Invoke([GameVersion.BFBB, null, typeof(CreditsAsset.Section), new[] { section }, null, null]);
            FieldInfo gridField = typeof(CollectionEditor).GetField("propertyGridItem", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(gridField);
            var refGrid = Assert.IsType<AssetReferencePropertyGrid>(gridField.GetValue(dialog));
            Assert.NotNull(refGrid.PropertyChangeNotifier);
            Assert.Same(refGrid.PropertyChangeNotifier, refGrid.Site?.GetService(typeof(IAssetPropertyChangeNotifier)));
        }
    }

    private sealed class GenericDataArrayHolder
    {
        public PipeInfo[] Entries { get; set; }
    }

    private sealed class ProbeRecordingImmutableHolder(int? requiredLength)
    {
        private ImmutableArray<int> values = ImmutableArray<int>.Empty;
        public List<ImmutableArray<int>> ObservedWrites { get; } = [];

        public ImmutableArray<int> Values
        {
            get => values;
            set
            {
                if (requiredLength.HasValue && value.Length != requiredLength.Value)
                    throw new ArgumentException($"Expected exactly {requiredLength.Value} elements.");
                ObservedWrites.Add(value);
                values = value;
            }
        }
    }

    private sealed class CustomIntCollection : Collection<int>
    {
    }

    private sealed class NullEditorTestHolder
    {
        public IpLink[] LegacyLinks { get; set; }
        public List<EvilLink> EvilLinkList { get; set; }
        public EvilLink[] EvilLinkArray { get; set; }
        public List<ScriptAsset.ScriptEvent> ScriptEventList { get; set; }
        public List<ProgressScriptAsset.ProgressEvent> ProgressEventList { get; set; }
        public ImmutableArray<AssetId> AssetIds { get; set; }
        public List<int> IntList { get; set; }
        public int[] IntArray { get; set; }
        public IList<int> IntIList { get; set; }
        public CustomIntCollection CustomCollection { get; set; }
    }

    private sealed class NonEvilHopSample
    {
        public List<int> Numbers { get; } = [];
        public ImmutableArray<int> ImmutableNumbers { get; set; } = ImmutableArray<int>.Empty;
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

    private sealed class StaticLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) => context;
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

    private sealed class CallbackDisposable : IDisposable
    {
        private readonly Action onDispose;
        public CallbackDisposable(Action onEnter, Action onDispose)
        {
            onEnter();
            this.onDispose = onDispose;
        }
        public void Dispose() => onDispose();
    }
}
