using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopHostEditingHistoryVerificationTests
{
    [Fact]
    public void EvilHopMetadata_DynamicTypeDescriptorAndTypeDescriptor_ProvideCategoriesReadOnlyAndLinkListEditor()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var trigger = new TriggerAsset
        {
            Id = new AssetId(0x11223344u),
            Name = "EVIL_TRIG",
            FileName = "evil_trig.hip",
            IsEnabled = true,
            IsPersistent = false
        };

        // Direct TypeDescriptor lookup on EvilHop.Assets hierarchy
        var directProps = TypeDescriptor.GetProperties(trigger);

        var idProp = directProps[nameof(EvilAsset.Id)];
        Assert.NotNull(idProp);
        Assert.Equal("\t\t\t\t\t\tAsset", idProp.Category);
        Assert.True(idProp.IsReadOnly);

        var typeProp = directProps[nameof(EvilAsset.Type)];
        Assert.NotNull(typeProp);
        Assert.Equal("\t\t\t\t\t\tAsset", typeProp.Category);
        Assert.True(typeProp.IsReadOnly);

        var nameProp = directProps[nameof(EvilAsset.Name)];
        Assert.NotNull(nameProp);
        Assert.Equal("\t\t\t\t\t\tAsset", nameProp.Category);
        Assert.True(nameProp.IsReadOnly);

        var supportProp = directProps[nameof(EvilAsset.Support)];
        Assert.NotNull(supportProp);
        Assert.Equal("\t\t\t\t\t\tAsset", supportProp.Category);
        Assert.True(supportProp.IsReadOnly);

        var layerProp = directProps[nameof(EvilAsset.Layer)];
        Assert.NotNull(layerProp);
        Assert.False(layerProp.IsBrowsable);

        var physicalProp = directProps[nameof(EvilEntityAsset.Physical)];
        Assert.NotNull(physicalProp);
        Assert.True(physicalProp.IsBrowsable);
        Assert.IsAssignableFrom<ExpandableObjectConverter>(physicalProp.Converter);

        // DynamicTypeDescriptor flow (used by InternalAssetEditor / InternalMultiAssetEditor)
        var descriptor = DynamicTypeDescriptor.Create(trigger);
        var browsableProps = TypeDescriptor.GetProperties(descriptor);

        Assert.Null(browsableProps[nameof(EvilAsset.Layer)]);
        Assert.NotNull(browsableProps[nameof(EvilEntityAsset.Physical)]);

        // Header-only Physical remains hidden on non-entity EvilBaseAsset
        var timerProps = TypeDescriptor.GetProperties(new TimerAsset());
        var timerPhysical = timerProps[nameof(EvilBaseAsset.Physical)];
        Assert.NotNull(timerPhysical);
        Assert.False(timerPhysical.IsBrowsable);
        Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new TimerAsset()))[nameof(EvilBaseAsset.Physical)]);

        // EvilHop.Assets.BaseAsset metadata
        var isEnabledProp = browsableProps[nameof(EvilBaseAsset.IsEnabled)];
        Assert.NotNull(isEnabledProp);
        Assert.Equal("\t\t\t\t\tBase", isEnabledProp.Category);
        Assert.Equal("Enabled On Start", isEnabledProp.DisplayName);

        var isPersistentProp = browsableProps[nameof(EvilBaseAsset.IsPersistent)];
        Assert.NotNull(isPersistentProp);
        Assert.Equal("\t\t\t\t\tBase", isPersistentProp.Category);
        Assert.Equal("Persistent", isPersistentProp.DisplayName);

        var linksProp = browsableProps[nameof(EvilBaseAsset.Links)];
        Assert.NotNull(linksProp);
        Assert.Equal("\t\t\t\t\tBase", linksProp.Category);
        Assert.IsType<LinkListEditor>(linksProp.GetEditor(typeof(UITypeEditor)));

        // EvilHop.Assets.EntityAsset metadata
        var entityFlagsProp = browsableProps[nameof(EvilEntityAsset.EntityFlags)];
        Assert.NotNull(entityFlagsProp);
        Assert.Equal("\t\t\tEntity Flags", entityFlagsProp.Category);

        var positionProp = browsableProps[nameof(EvilEntityAsset.Position)];
        Assert.NotNull(positionProp);
        Assert.Equal("\t\tEntity Placement", positionProp.Category);

        var angleProp = browsableProps[nameof(EvilEntityAsset.Angle)];
        Assert.NotNull(angleProp);
        Assert.Equal("\t\tEntity Placement", angleProp.Category);

        var scaleProp = browsableProps[nameof(EvilEntityAsset.Scale)];
        Assert.NotNull(scaleProp);
        Assert.Equal("\t\tEntity Placement", scaleProp.Category);
        Assert.Contains("Bake Scale", scaleProp.Description);

        var colorProp = browsableProps[nameof(EvilEntityAsset.ColorMultiplier)];
        Assert.NotNull(colorProp);
        Assert.Equal("\tEntity Color", colorProp.Category);
    }

    [Fact]
    public void AssetMetadataRegistration_CoversAssetColorAndCutsceneDataData_WithoutDirectModelEditorAttributes()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // AssetColor has no direct [Editor] attribute on the model, but TypeDescriptor supplies AssetColorEditor
        Assert.Empty(typeof(AssetColor).GetCustomAttributes(typeof(EditorAttribute), inherit: false));
        Assert.IsType<AssetColorEditor>(TypeDescriptor.GetEditor(typeof(AssetColor), typeof(UITypeEditor)));
        Assert.IsType<AssetColorTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetColor)));

        // CutsceneDataData has no direct [Editor] attributes on ExportData / ImportData, but TypeDescriptor supplies ByteArrayEditor
        var exportPropInfo = typeof(CutsceneDataData).GetProperty(nameof(CutsceneDataData.ExportData));
        var importPropInfo = typeof(CutsceneDataData).GetProperty(nameof(CutsceneDataData.ImportData));
        Assert.NotNull(exportPropInfo);
        Assert.NotNull(importPropInfo);
        Assert.Empty(exportPropInfo.GetCustomAttributes(typeof(EditorAttribute), inherit: false));
        Assert.Empty(importPropInfo.GetCustomAttributes(typeof(EditorAttribute), inherit: false));

        using var reader = EndianIO.CreateReader(new byte[] { 1, 2, 3, 4 }, Endianness.Little);
        var cutsceneData = new CutsceneDataGeneric(reader, 4);
        var descriptor = DynamicTypeDescriptor.Create(cutsceneData);
        var props = TypeDescriptor.GetProperties(descriptor);

        var exportProp = props[nameof(CutsceneDataData.ExportData)];
        var importProp = props[nameof(CutsceneDataData.ImportData)];
        Assert.NotNull(exportProp);
        Assert.NotNull(importProp);
        Assert.IsType<ByteArrayEditor>(exportProp.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<ByteArrayEditor>(importProp.GetEditor(typeof(UITypeEditor)));
    }

    [Fact]
    public void LinkListEditor_RoundTripsEvilHopLinksAndResolvesHostAndBaseAssetContexts()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var portal = new PortalAsset
        {
            Id = new AssetId(0x60010001u),
            Name = "EVIL_PORTAL"
        };
        portal.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Enable,
            DestinationAssetId = new AssetId(0x60010002u),
            ParamWidgetAssetId = new AssetId(0x60010003u),
            CheckAssetId = new AssetId(0x60010004u),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(1.5f),
                new IntParameter(42),
                new AssetIdParameter(new AssetId(0xCAFEBABEu)),
                new RawParameter([0x11, 0x22, 0x33, 0x44]))
        });

        var host = AssetHost.FromEvilHop(portal, GameVersion.TSSM, Platform.PlayStation2);

        // ResolveLinkContext with AssetHost uses host.Game and host.AssetID
        var hostContext = LinkListEditor.ResolveLinkContext(new SimpleTypeDescriptorContext(host), null);
        Assert.Equal(GameVersion.TSSM, hostContext.Game);
        Assert.Equal(LinkType.Normal, hostContext.LinkType);
        Assert.Equal(0x60010001u, hostContext.OwnerAssetID);

        // ResolveLinkContext with DynamicTypeDescriptor-wrapped EvilHop BaseAsset resolves owner ID
        var wrappedPortal = DynamicTypeDescriptor.Create(portal);
        var linksProp = TypeDescriptor.GetProperties(wrappedPortal)[nameof(EvilBaseAsset.Links)];
        var baseContext = LinkListEditor.ResolveLinkContext(new SimpleTypeDescriptorContext(wrappedPortal, linksProp), null);
        Assert.Equal(GameVersion.BFBB, baseContext.Game);
        Assert.Equal(LinkType.Normal, baseContext.LinkType);
        Assert.Equal(0x60010001u, baseContext.OwnerAssetID);

        // Round-trip via mocked ILinkEditorService (modifying link 0 and appending link 1)
        var fakeLinkService = new RecordingLinkEditorService((game, inputLinks, linkType, ownerId) =>
        {
            Assert.Equal(GameVersion.TSSM, game);
            Assert.Equal(LinkType.Normal, linkType);
            Assert.Equal(0x60010001u, ownerId);
            Assert.Single(inputLinks);

            var first = inputLinks[0];
            Assert.Equal((ushort)BFBBEvent.SceneBegin, first.EventReceiveID);
            Assert.Equal((ushort)BFBBEvent.Enable, first.EventSendID);
            Assert.Equal((AssetID)0x60010002u, first.TargetAsset);
            Assert.Equal((AssetID)0x60010003u, first.ArgumentAsset);
            Assert.Equal((AssetID)0x60010004u, first.SourceCheckAsset);
            Assert.Equal(1.5f, first.FloatParameter1);
            Assert.Equal((AssetID)42u, first.Parameter2);
            Assert.Equal((AssetID)0xCAFEBABEu, first.Parameter3);
            Assert.Equal((AssetID)0x44332211u, first.Parameter4);

            // Modify first link and append a second link
            first.EventSendID = (ushort)TSSMEvent.Disable;
            first.FloatParameter1 = -3.25f;

            var second = new IpLink(game)
            {
                LinkType = linkType,
                EventReceiveID = (ushort)TSSMEvent.EnterPlayer,
                EventSendID = (ushort)TSSMEvent.Reset,
                TargetAsset = 0x70000001u,
                Parameter1 = 0x00000007u,
                FloatParameter2 = 2.5f,
                Parameter3 = 0x00000009u,
                Parameter4 = 0x0000000Au,
                ArgumentAsset = 0x70000002u,
                SourceCheckAsset = 0x70000003u
            };

            return [first, second];
        });

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(GameVersion.TSSM, LinkType.Normal, host.AssetID)));

        var editor = new LinkListEditor();
        object editedResult = editor.EditValue(new SimpleTypeDescriptorContext(wrappedPortal, linksProp), provider, portal.Links);

        // Mutated Collection<EvilHop.Assets.Link> in place
        Assert.Same(portal.Links, editedResult);
        Assert.Equal(2, portal.Links.Count);

        var updated0 = portal.Links[0];
        Assert.Equal((short)BFBBEvent.SceneBegin, updated0.SourceEvent);
        Assert.Equal((short)TSSMEvent.Disable, updated0.DestinationEvent);
        Assert.Equal(new AssetId(0x60010002u), updated0.DestinationAssetId);
        Assert.Equal(new AssetId(0x60010003u), updated0.ParamWidgetAssetId);
        Assert.Equal(new AssetId(0x60010004u), updated0.CheckAssetId);
        Assert.Equal(4, updated0.Params.Length);
        Assert.Equal(-3.25f, Assert.IsType<FloatParameter>(updated0.Params[0]).Value);
        Assert.Equal(42, Assert.IsType<IntParameter>(updated0.Params[1]).Value);
        Assert.Equal(new AssetId(0xCAFEBABEu), Assert.IsType<AssetIdParameter>(updated0.Params[2]).Value);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, Assert.IsType<RawParameter>(updated0.Params[3]).Bytes.ToArray());

        var added1 = portal.Links[1];
        Assert.Equal((short)TSSMEvent.EnterPlayer, added1.SourceEvent);
        Assert.Equal((short)TSSMEvent.Reset, added1.DestinationEvent);
        Assert.Equal(new AssetId(0x70000001u), added1.DestinationAssetId);
        Assert.Equal(new AssetId(0x70000002u), added1.ParamWidgetAssetId);
        Assert.Equal(new AssetId(0x70000003u), added1.CheckAssetId);
        Assert.Equal(4, added1.Params.Length);
        Assert.Equal(7, Assert.IsType<IntParameter>(added1.Params[0]).Value);
        Assert.Equal(BitConverter.SingleToInt32Bits(2.5f), Assert.IsType<IntParameter>(added1.Params[1]).Value);
        Assert.Equal(9, Assert.IsType<IntParameter>(added1.Params[2]).Value);
        Assert.Equal(10, Assert.IsType<IntParameter>(added1.Params[3]).Value);
    }

    [Fact]
    public void AssetHistoryManager_SnapshotsFlushesAndUndoesEvilHopAssetHostChanges()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slide.IsEnabled = true;
        var host = AssetHost.FromEvilHop(slide, GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.GetOrCreateLayerOfType(LayerType.Default);
        archive.AddNewAssetHost(host, layer);

        var undoBuffer = new UndoBuffer();
        using var historyManager = new AssetHistoryManager(archive, undoBuffer);

        historyManager.AddAsset(host);

        // No-op flush produces no undo action
        historyManager.FlushChangesToUndoBuffer(null, host, hard: true);
        Assert.False(undoBuffer.CanUndo);

        // Mutate EvilHop asset and flush to undo buffer
        slide.IsEnabled = false;
        historyManager.FlushChangesToUndoBuffer(null, host, hard: true);
        Assert.True(undoBuffer.CanUndo);

        // Undo restores prior serialized state
        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(host.AssetID, out var undoneHost));
        Assert.True(undoneHost.IsEvilHopBacked);
        var undoneSlide = Assert.IsType<SlidePropertyAsset>(undoneHost.EvilHopAsset);
        Assert.True(undoneSlide.IsEnabled);

        // Redo reapplies updated serialized state
        undoBuffer.Redo();
        Assert.True(archive.TryGetHost(host.AssetID, out var redoneHost));
        var redoneSlide = Assert.IsType<SlidePropertyAsset>(redoneHost.EvilHopAsset);
        Assert.False(redoneSlide.IsEnabled);
    }

    [Fact]
    public void ArchiveTransformer_VerifyArchive_VerifiesMixedEvilHopAndLegacyAssetHosts()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        const uint existingTargetId = 0x80000001u;
        const uint missingEvilRefId = 0x8000DEADu;

        const uint missingLegacyRefId = 0x8000BEEFu;

        int layer = archive.GetOrCreateLayerOfType(LayerType.Default);

        // Legacy asset (also acts as existing target for the EvilHop portal's CameraId)
        var legacyCounter = new DynaEnemyIN2Rat("LEGACY_CNTR", SharpDX.Vector3.Zero)
        {
            assetID = existingTargetId,
            Links = [new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = missingLegacyRefId }]
        };
        legacyCounter.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacyCounter, archive.Platform), layer);

        // EvilHop-backed asset referencing one existing asset and one missing asset
        var evilPortal = new PortalAsset
        {
            Id = new AssetId(0x80000002u),
            Name = "EVIL_PORTAL",
            CameraId = new AssetId(existingTargetId),
            MarkerId = new AssetId(missingEvilRefId),
            SceneId = "HB01"
        };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPortal, GameVersion.BFBB, Platform.GameCube), layer);

        string report = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);

        // EvilHop asset missing reference is reported; existing reference is not
        Assert.Contains("EVIL_PORTAL", report);
        Assert.Contains($"0x{missingEvilRefId:X8}", report);
        Assert.DoesNotContain($"0x{existingTargetId:X8}", report);

        // Legacy asset verification still runs alongside EvilHop verification
        Assert.Contains("LEGACY_CNTR", report);
        Assert.Contains($"0x{missingLegacyRefId:X8}", report);
    }

    private sealed class SimpleTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor = null) : ITypeDescriptorContext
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

        public object GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out var service) ? service : null;
    }

    private sealed class StaticLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) => context;
    }

    private sealed class RecordingLinkEditorService(Func<GameVersion, IpLink[], LinkType, uint, IpLink[]> handler) : ILinkEditorService
    {
        public IpLink[] EditLinks(GameVersion game, IpLink[] links, LinkType linkType, uint ownerAssetID) =>
            handler(game, links, linkType, ownerAssetID);
    }
}
