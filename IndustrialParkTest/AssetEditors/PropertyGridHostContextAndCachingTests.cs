using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public sealed class PropertyGridHostContextAndCachingTests
{
    [Fact]
    public void LinkListEditor_GameCubeEvilHopHost_PreservesBigEndianRawParametersViaLinkContextProvider()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var portal = new PortalAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "GC_PORTAL"
        };
        portal.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Enable,
            DestinationAssetId = new AssetId(0x61000002u),
            ParamWidgetAssetId = new AssetId(0x61000003u),
            CheckAssetId = new AssetId(0x61000004u),
            Params = ImmutableArray.Create<Parameter>(
                new RawParameter([0x11, 0x22, 0x33, 0x44]),
                new IntParameter(7),
                new FloatParameter(2.5f),
                new RawParameter([0xDE, 0xAD, 0xBE, 0xEF]))
        });

        var host = AssetHost.FromEvilHop(portal, GameVersion.Incredibles, Platform.GameCube);
        ILinkContextProvider hostProvider = InternalAssetEditor.CreateLinkContextProvider(host);

        var wrappedPortal = DynamicTypeDescriptor.Create(portal);
        var linksProp = TypeDescriptor.GetProperties(wrappedPortal)[nameof(EvilBaseAsset.Links)];

        // Verify LinkListEditor.ResolveLinkContext propagates GameVersion, OwnerAssetID, and IsBigEndian
        var serviceProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(hostProvider);

        LinkEditContext resolved = LinkListEditor.ResolveLinkContext(
            new SimpleTypeDescriptorContext(wrappedPortal, linksProp),
            serviceProvider);
        Assert.Equal(GameVersion.Incredibles, resolved.Game);
        Assert.Equal(LinkType.Normal, resolved.LinkType);
        Assert.Equal(0x61000001u, resolved.OwnerAssetID);
        Assert.True(resolved.IsBigEndian);

        // Also verify direct AssetHost context populates IsBigEndian without ILinkContextProvider
        LinkEditContext directHostContext = LinkListEditor.ResolveLinkContext(
            new SimpleTypeDescriptorContext(host, linksProp),
            null);
        Assert.True(directHostContext.IsBigEndian);
        Assert.Equal(GameVersion.Incredibles, directHostContext.Game);

        // Verify EditValue decodes and re-encodes RawParameter bytes in big-endian order
        var fakeLinkService = new RecordingLinkEditorService((game, inputLinks, linkType, ownerId) =>
        {
            Assert.Equal(GameVersion.Incredibles, game);
            Assert.Equal(LinkType.Normal, linkType);
            Assert.Equal(0x61000001u, ownerId);
            Assert.Single(inputLinks);

            // Big-endian decoding: [0x11, 0x22, 0x33, 0x44] -> 0x11223344
            Assert.Equal((AssetID)0x11223344u, inputLinks[0].Parameter1);
            Assert.Equal((AssetID)0xDEADBEEFu, inputLinks[0].Parameter4);

            // Mutate Parameter4 to verify big-endian re-encoding on write-back
            inputLinks[0].Parameter4 = 0x01020304u;
            return inputLinks;
        });

        serviceProvider.Register<ILinkEditorService>(fakeLinkService);

        var editor = new LinkListEditor();
        object edited = editor.EditValue(
            new SimpleTypeDescriptorContext(wrappedPortal, linksProp),
            serviceProvider,
            portal.Links);

        Assert.Same(portal.Links, edited);
        Assert.Single(portal.Links);
        Assert.Equal(
            new byte[] { 0x11, 0x22, 0x33, 0x44 },
            Assert.IsType<RawParameter>(portal.Links[0].Params[0]).Bytes.ToArray());
        Assert.Equal(
            new byte[] { 0x01, 0x02, 0x03, 0x04 },
            Assert.IsType<RawParameter>(portal.Links[0].Params[3]).Bytes.ToArray());
    }

    [Fact]
    public void InternalMultiAssetEditor_CreateLinkContextProvider_ResolvesNonBfbbGameVersionAndEndianness()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var portal1 = new PortalAsset
        {
            Id = new AssetId(0x62000001u),
            Name = "MULTI_GC_1"
        };
        portal1.Links.Add(new EvilLink
        {
            SourceEvent = (short)TSSMEvent.SceneBegin,
            DestinationEvent = (short)TSSMEvent.Enable,
            DestinationAssetId = new AssetId(0x62000099u),
            Params = ImmutableArray.Create<Parameter>(
                new RawParameter([0xAA, 0xBB, 0xCC, 0xDD]),
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0))
        });

        var portal2 = new PortalAsset
        {
            Id = new AssetId(0x62000002u),
            Name = "MULTI_GC_2"
        };

        var gcHosts = new[]
        {
            AssetHost.FromEvilHop(portal1, GameVersion.TSSM, Platform.GameCube),
            AssetHost.FromEvilHop(portal2, GameVersion.TSSM, Platform.GameCube)
        };

        ILinkContextProvider multiGcProvider = InternalMultiAssetEditor.CreateLinkContextProvider(gcHosts);
        LinkEditContext gcContext = multiGcProvider.GetLinkEditContext(nameof(EvilBaseAsset.Links));
        Assert.Equal(GameVersion.TSSM, gcContext.Game);
        Assert.Equal(LinkType.Normal, gcContext.LinkType);
        Assert.Equal(0x62000001u, gcContext.OwnerAssetID);
        Assert.True(gcContext.IsBigEndian);

        // Multi-edit selection (object[] of DynamicTypeDescriptors) round-trips big-endian via LinkListEditor
        var descriptors = new object[]
        {
            DynamicTypeDescriptor.Create(portal1),
            DynamicTypeDescriptor.Create(portal2)
        };
        var linksProp = TypeDescriptor.GetProperties(descriptors[0])[nameof(EvilBaseAsset.Links)];

        var fakeLinkService = new RecordingLinkEditorService((game, inputLinks, linkType, ownerId) =>
        {
            Assert.Equal(GameVersion.TSSM, game);
            Assert.Single(inputLinks);
            Assert.Equal((AssetID)0xAABBCCDDu, inputLinks[0].Parameter1);
            return inputLinks;
        });

        var serviceProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(multiGcProvider)
            .Register<ILinkEditorService>(fakeLinkService);

        var editor = new LinkListEditor();
        editor.EditValue(new SimpleTypeDescriptorContext(descriptors, linksProp), serviceProvider, portal1.Links);
        Assert.Equal(
            new byte[] { 0xAA, 0xBB, 0xCC, 0xDD },
            Assert.IsType<RawParameter>(portal1.Links[0].Params[0]).Bytes.ToArray());

        // Little-endian PS2 hosts set IsBigEndian = false
        var ps2Hosts = new[]
        {
            AssetHost.FromEvilHop(portal2, GameVersion.Incredibles, Platform.PlayStation2)
        };
        LinkEditContext ps2Context = InternalMultiAssetEditor.CreateLinkContextProvider(ps2Hosts).GetLinkEditContext(nameof(EvilBaseAsset.Links));
        Assert.Equal(GameVersion.Incredibles, ps2Context.Game);
        Assert.False(ps2Context.IsBigEndian);

        // Empty host array falls back safely
        LinkEditContext emptyContext = InternalMultiAssetEditor.CreateLinkContextProvider([]).GetLinkEditContext(nameof(EvilBaseAsset.Links));
        Assert.Equal(GameVersion.BFBB, emptyContext.Game);
        Assert.False(emptyContext.IsBigEndian);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_ResolveGameVersion_ResolvesFromAssetHostLegacyAndServiceProvider()
    {
        var portal = new PortalAsset { Id = new AssetId(0x63000001u), Name = "EVIL_COL" };
        var host = AssetHost.FromEvilHop(portal, GameVersion.TSSM, Platform.GameCube);
        var wrappedPortal = DynamicTypeDescriptor.Create(portal);

        // Direct AssetHost
        Assert.Equal(GameVersion.TSSM, AssetPropertyCollectionEditor.ResolveGameVersion(host));

        // Unwrapped EvilHop POCO + IServiceProvider supplying ILinkContextProvider
        var serviceProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(host));
        Assert.Equal(GameVersion.TSSM, AssetPropertyCollectionEditor.ResolveGameVersion(wrappedPortal, serviceProvider));
        Assert.Equal(GameVersion.TSSM, AssetPropertyCollectionEditor.ResolveGameVersion(portal, serviceProvider));

        // Multi-edit object[] of DynamicTypeDescriptor-wrapped EvilHop POCOs with service provider
        Assert.Equal(
            GameVersion.TSSM,
            AssetPropertyCollectionEditor.ResolveGameVersion(new object[] { wrappedPortal }, serviceProvider));

        // Legacy GenericAssetDataContainer still resolves directly even without service provider
        var legacy = new DynaEnemyIN2Rat("legacy_cntr", SharpDX.Vector3.Zero);
        legacy.SetGame(GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, AssetPropertyCollectionEditor.ResolveGameVersion(legacy));
        Assert.Equal(GameVersion.Incredibles, AssetPropertyCollectionEditor.ResolveGameVersion(DynamicTypeDescriptor.Create(legacy)));

        // Without AssetHost, GenericAssetDataContainer, or ILinkContextProvider, returns default
        Assert.Equal(default(GameVersion), AssetPropertyCollectionEditor.ResolveGameVersion(wrappedPortal, null));
        Assert.Equal(default(GameVersion), AssetPropertyCollectionEditor.ResolveGameVersion(null, null));
    }

    [Fact]
    public void AssetTypeDescriptionProvider_CachesConvertersEditorsAndDescriptorsAndInvalidatesOnRegistryMutation()
    {
        var registry = new AssetMetadataRegistry();
        registry.RegisterType(typeof(CachedValueType), typeof(FirstSampleConverter), typeof(FirstSampleEditor), typeof(UITypeEditor));
        registry.RegisterProperty(typeof(CachedComponentType), nameof(CachedComponentType.TaggedValue), new PropertyMetadataOverride
        {
            Category = "Initial",
            EditorType = typeof(FirstSampleEditor),
            EditorBaseType = typeof(UITypeEditor),
            TypeConverterType = typeof(FirstSampleConverter)
        });

        var valueProvider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(CachedValueType)),
            registry);
        var componentProvider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(CachedComponentType)),
            registry);

        // Repeated GetConverter / GetEditor on type descriptor return cached instances
        TypeConverter converter1 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetConverter();
        TypeConverter converter2 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetConverter();
        Assert.IsType<FirstSampleConverter>(converter1);
        Assert.Same(converter1, converter2);

        object editor1 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetEditor(typeof(UITypeEditor));
        object editor2 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetEditor(typeof(UITypeEditor));
        Assert.IsType<FirstSampleEditor>(editor1);
        Assert.Same(editor1, editor2);

        // Repeated GetProperties return cached PropertyDescriptorCollection instances, cached descriptors, and cached editors/converters
        PropertyDescriptorCollection props1 = componentProvider.GetTypeDescriptor(typeof(CachedComponentType)).GetProperties();
        PropertyDescriptorCollection props2 = componentProvider.GetTypeDescriptor(typeof(CachedComponentType)).GetProperties();
        Assert.Same(props1, props2);
        Assert.Same(props1, componentProvider.GetTypeDescriptor(typeof(CachedComponentType)).GetProperties([]));

        // Repeated GetAttributes on types with overrides return the exact same cached AttributeCollection instance
        AttributeCollection attrs1 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetAttributes();
        AttributeCollection attrs2 = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetAttributes();
        Assert.Same(attrs1, attrs2);
        Assert.Equal(typeof(FirstSampleConverter).AssemblyQualifiedName, ((TypeConverterAttribute)attrs1[typeof(TypeConverterAttribute)]).ConverterTypeName);

        PropertyDescriptor tagged1 = props1[nameof(CachedComponentType.TaggedValue)];
        PropertyDescriptor tagged2 = props2[nameof(CachedComponentType.TaggedValue)];
        Assert.NotNull(tagged1);
        Assert.Same(tagged1, tagged2);
        Assert.Equal("Initial", tagged1.Category);
        Assert.Same(tagged1.Converter, tagged2.Converter);
        Assert.Same(tagged1.GetEditor(typeof(UITypeEditor)), tagged2.GetEditor(typeof(UITypeEditor)));

        // Filtered GetProperties caches PropertyDescriptorCollection for BrowsableAttribute.Yes and custom filters
        PropertyDescriptorCollection browsableProps1 = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties([BrowsableAttribute.Yes]);
        PropertyDescriptorCollection browsableProps2 = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties([new BrowsableAttribute(true)]);
        Assert.Same(browsableProps1, browsableProps2);
        Assert.Same(tagged1, browsableProps1[nameof(CachedComponentType.TaggedValue)]);
        Assert.Null(browsableProps1[nameof(CachedComponentType.HiddenValue)]);

        PropertyDescriptorCollection nonBrowsableProps1 = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties([BrowsableAttribute.No]);
        PropertyDescriptorCollection nonBrowsableProps2 = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties([BrowsableAttribute.No]);
        Assert.Same(nonBrowsableProps1, nonBrowsableProps2);
        Assert.NotNull(nonBrowsableProps1[nameof(CachedComponentType.HiddenValue)]);
        Assert.Null(nonBrowsableProps1[nameof(CachedComponentType.TaggedValue)]);

        // Mutating registry via RegisterType invalidates cached type converter, editor, and AttributeCollection
        registry.RegisterType(typeof(CachedValueType), typeof(SecondSampleConverter), typeof(SecondSampleEditor), typeof(UITypeEditor));
        TypeConverter updatedConverter = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetConverter();
        object updatedEditor = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetEditor(typeof(UITypeEditor));
        AttributeCollection updatedAttrs = valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetAttributes();
        Assert.IsType<SecondSampleConverter>(updatedConverter);
        Assert.IsType<SecondSampleEditor>(updatedEditor);
        Assert.NotSame(attrs1, updatedAttrs);
        Assert.Same(updatedAttrs, valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetAttributes());
        Assert.Equal(typeof(SecondSampleConverter).AssemblyQualifiedName, ((TypeConverterAttribute)updatedAttrs[typeof(TypeConverterAttribute)]).ConverterTypeName);
        Assert.Same(updatedConverter, valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetConverter());
        Assert.Same(updatedEditor, valueProvider.GetTypeDescriptor(typeof(CachedValueType)).GetEditor(typeof(UITypeEditor)));

        // Mutating registry via RegisterProperty invalidates cached unfiltered and filtered PropertyDescriptorCollections
        registry.RegisterProperty(typeof(CachedComponentType), nameof(CachedComponentType.TaggedValue), new PropertyMetadataOverride
        {
            Category = "Updated",
            EditorType = typeof(SecondSampleEditor),
            EditorBaseType = typeof(UITypeEditor),
            TypeConverterType = typeof(SecondSampleConverter)
        });
        PropertyDescriptorCollection updatedProps = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties();
        PropertyDescriptorCollection updatedBrowsableProps = componentProvider
            .GetTypeDescriptor(typeof(CachedComponentType))
            .GetProperties([BrowsableAttribute.Yes]);
        Assert.NotSame(props1, updatedProps);
        Assert.NotSame(browsableProps1, updatedBrowsableProps);
        Assert.Same(updatedBrowsableProps, componentProvider.GetTypeDescriptor(typeof(CachedComponentType)).GetProperties([BrowsableAttribute.Yes]));
        PropertyDescriptor updatedTagged = updatedProps[nameof(CachedComponentType.TaggedValue)];
        Assert.NotSame(tagged1, updatedTagged);
        Assert.Equal("Updated", updatedTagged.Category);
        Assert.IsType<SecondSampleConverter>(updatedTagged.Converter);
        Assert.IsType<SecondSampleEditor>(updatedTagged.GetEditor(typeof(UITypeEditor)));
    }

    [Fact]
    public void EvilHopPhysicalTypeConverter_CachesInterfacePropertiesAndInvalidatesOnRegistryMutation()
    {
        AssetMetadataRegistration.EnsureRegistered();
        EvilHopPhysicalTypeConverter.ClearCache();

        var simp = new SimpleObjectAsset();
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(SimpleObjectAsset.Physical)];
        Assert.NotNull(physicalProp);

        var converter = new EvilHopPhysicalTypeConverter();
        var context = new SimpleTypeDescriptorContext(simp, physicalProp);

        PropertyDescriptorCollection unfiltered1 = converter.GetProperties(context, simp.Physical, null);
        PropertyDescriptorCollection unfiltered2 = converter.GetProperties(context, simp.Physical, []);
        Assert.Same(unfiltered1, unfiltered2);
        Assert.NotNull(unfiltered1[nameof(EvilHop.Assets.Physical.IEntityAsset.ModelId)]);

        PropertyDescriptorCollection browsable1 = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection browsable2 = converter.GetProperties(context, simp.Physical, [new BrowsableAttribute(true)]);
        Assert.Same(browsable1, browsable2);
        Assert.NotNull(browsable1[nameof(EvilHop.Assets.Physical.IEntityAsset.ModelId)]);

        // Properties declared only on IAsset / IBaseAsset remain excluded
        Assert.Null(unfiltered1[nameof(EvilHop.Assets.Physical.IBaseAsset.BaseFlags)]);

        // Explicit cache clear forces fresh collection
        EvilHopPhysicalTypeConverter.ClearCache();
        PropertyDescriptorCollection afterClear = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        Assert.NotSame(browsable1, afterClear);
        Assert.Same(afterClear, converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]));

        // Mutating AssetMetadataRegistry.Default invalidates converter cache
        AssetMetadataRegistry.Default.RegisterProperty(
            typeof(IsolatedRegistryInvalidationMarker),
            nameof(IsolatedRegistryInvalidationMarker.Value),
            new PropertyMetadataOverride { Category = "CacheInvalidationTest" });

        PropertyDescriptorCollection afterRegistryMutation = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        Assert.NotSame(afterClear, afterRegistryMutation);
        Assert.Same(afterRegistryMutation, converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]));
    }

    [Fact]
    public void ByteArrayEditor_HeadlessImportExportWithCutsceneDataData_HasNoStaticFieldsAndZeroGetterMutations()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // Static IsImport and Data fields must not exist on ByteArrayEditor
        Assert.Null(typeof(ByteArrayEditor).GetField("IsImport", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
        Assert.Null(typeof(ByteArrayEditor).GetField("Data", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));

        byte[] initialBytes = [0x10, 0x20, 0x30, 0x40];
        using var reader = EndianIO.CreateReader(initialBytes, Endianness.Little);
        var cutsceneData = new CutsceneDataGeneric(reader, initialBytes.Length);

        // Reading ExportData and ImportData performs zero state mutation
        Assert.Equal("Click here ->", cutsceneData.ExportData);
        Assert.Equal("Click here ->", cutsceneData.ImportData);
        Assert.Equal(initialBytes, cutsceneData.Data);

        var wrapped = DynamicTypeDescriptor.Create(cutsceneData);
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(wrapped);
        PropertyDescriptor exportProp = props[nameof(CutsceneDataData.ExportData)];
        PropertyDescriptor importProp = props[nameof(CutsceneDataData.ImportData)];
        Assert.NotNull(exportProp);
        Assert.NotNull(importProp);

        string tempDir = Path.Combine(Path.GetTempPath(), "IndustrialParkByteArrayEditorTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string exportPath = Path.Combine(tempDir, "exported.bin");
            string importPath = Path.Combine(tempDir, "imported.bin");
            byte[] replacementBytes = [0xDE, 0xAD, 0xBE, 0xEF, 0x55];
            File.WriteAllBytes(importPath, replacementBytes);

            // Export via injectable dialog service
            var dialogService = new FakeByteArrayFileDialogService(
                importFilePath: importPath,
                exportFilePath: exportPath,
                confirmImport: true,
                confirmExport: true);
            var editor = new ByteArrayEditor(dialogService);

            object exportResult = editor.EditValue(
                new SimpleTypeDescriptorContext(wrapped, exportProp),
                null,
                cutsceneData.ExportData);
            Assert.Equal("Click here ->", exportResult);
            Assert.Equal(1, dialogService.ExportCalls);
            Assert.Equal(0, dialogService.ImportCalls);
            Assert.Equal(initialBytes, File.ReadAllBytes(exportPath));

            // Import via IServiceProvider-injected dialog service
            var provider = new DictionaryServiceProvider()
                .Register<IByteArrayFileDialogService>(dialogService);
            var defaultEditor = new ByteArrayEditor();
            object importResult = defaultEditor.EditValue(
                new SimpleTypeDescriptorContext(wrapped, importProp),
                provider,
                cutsceneData.ImportData);
            Assert.NotEqual("Click here ->", importResult);
            Assert.Equal(1, dialogService.ImportCalls);
            Assert.Equal(replacementBytes, cutsceneData.Data);

            // Cancelled import leaves CutsceneDataGeneric.Data untouched
            var cancelledDialog = new FakeByteArrayFileDialogService(
                importFilePath: exportPath,
                exportFilePath: exportPath,
                confirmImport: false,
                confirmExport: false);
            var cancelEditor = new ByteArrayEditor(cancelledDialog);
            object cancelResult = cancelEditor.EditValue(
                new SimpleTypeDescriptorContext(cutsceneData, importProp),
                null,
                cutsceneData.ImportData);
            Assert.Equal("Click here ->", cancelResult);
            Assert.Equal(replacementBytes, cutsceneData.Data);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ByteArrayEditor_CatchesIoAndUnauthorizedAccessExceptions_ReportsErrorsAndReturnsOriginalValue()
    {
        AssetMetadataRegistration.EnsureRegistered();

        byte[] initialBytes = [0x10, 0x20, 0x30, 0x40];
        using var reader = EndianIO.CreateReader(initialBytes, Endianness.Little);
        var cutsceneData = new CutsceneDataGeneric(reader, initialBytes.Length);
        var wrapped = DynamicTypeDescriptor.Create(cutsceneData);
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(wrapped);
        PropertyDescriptor exportProp = props[nameof(CutsceneDataData.ExportData)];
        PropertyDescriptor importProp = props[nameof(CutsceneDataData.ImportData)];

        var dialogService = new FakeByteArrayFileDialogService(
            importFilePath: "locked_import.bin",
            exportFilePath: "readonly_export.bin",
            confirmImport: true,
            confirmExport: true);

        // 1. Constructor-injected IByteArrayFileIoService throwing IOException on import
        var ioErrorReporter = new RecordingByteArrayErrorReporter();
        var failingImportIo = new FakeByteArrayFileIoService(
            readHandler: _ => throw new IOException("Disk read failure"),
            writeHandler: (_, _) => throw new UnauthorizedAccessException("Access denied on write"));
        var ctorEditor = new ByteArrayEditor(dialogService, failingImportIo, ioErrorReporter);

        object importFailureResult = ctorEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, importProp),
            null,
            cutsceneData.ImportData);
        Assert.Equal("Click here ->", importFailureResult);
        Assert.Equal(initialBytes, cutsceneData.Data);
        Assert.Single(ioErrorReporter.Reports);
        Assert.IsType<IOException>(ioErrorReporter.Reports[0].Exception);
        Assert.Contains("locked_import.bin", ioErrorReporter.Reports[0].Message);

        // 2. Constructor-injected IByteArrayFileIoService throwing UnauthorizedAccessException on export
        object exportFailureResult = ctorEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, exportProp),
            null,
            cutsceneData.ExportData);
        Assert.Equal("Click here ->", exportFailureResult);
        Assert.Equal(2, ioErrorReporter.Reports.Count);
        Assert.IsType<UnauthorizedAccessException>(ioErrorReporter.Reports[1].Exception);
        Assert.Contains("readonly_export.bin", ioErrorReporter.Reports[1].Message);

        // 3. IServiceProvider-injected IByteArrayFileIoService & IByteArrayErrorReporter on UnauthorizedAccessException import
        var providerReporter = new RecordingByteArrayErrorReporter();
        var providerIo = new FakeByteArrayFileIoService(
            readHandler: _ => throw new UnauthorizedAccessException("Import access denied"),
            writeHandler: (_, _) => throw new IOException("Export disk full"));
        var serviceProvider = new DictionaryServiceProvider()
            .Register<IByteArrayFileDialogService>(dialogService)
            .Register<IByteArrayFileIoService>(providerIo)
            .Register<IByteArrayErrorReporter>(providerReporter);

        var defaultEditor = new ByteArrayEditor();
        object providerImportResult = defaultEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, importProp),
            serviceProvider,
            cutsceneData.ImportData);
        Assert.Equal("Click here ->", providerImportResult);
        Assert.Equal(initialBytes, cutsceneData.Data);
        Assert.Single(providerReporter.Reports);
        Assert.IsType<UnauthorizedAccessException>(providerReporter.Reports[0].Exception);

        object providerExportResult = defaultEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, exportProp),
            serviceProvider,
            cutsceneData.ExportData);
        Assert.Equal("Click here ->", providerExportResult);
        Assert.Equal(2, providerReporter.Reports.Count);
        Assert.IsType<IOException>(providerReporter.Reports[1].Exception);

        // 4. Successful in-memory import/export through IByteArrayFileIoService without touching disk
        byte[] writtenBytes = null;
        byte[] replacement = [0xAA, 0xBB, 0xCC];
        var memoryReporter = new RecordingByteArrayErrorReporter();
        var memoryIo = new FakeByteArrayFileIoService(
            readHandler: _ => replacement,
            writeHandler: (_, data) => writtenBytes = data);
        var memoryEditor = new ByteArrayEditor(dialogService, memoryIo, memoryReporter);

        object memoryExportResult = memoryEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, exportProp),
            null,
            cutsceneData.ExportData);
        Assert.Equal("Click here ->", memoryExportResult);
        Assert.Equal(initialBytes, writtenBytes);
        Assert.Empty(memoryReporter.Reports);

        object memoryImportResult = memoryEditor.EditValue(
            new SimpleTypeDescriptorContext(wrapped, importProp),
            null,
            cutsceneData.ImportData);
        Assert.Equal("imported", memoryImportResult);
        Assert.Equal(replacement, cutsceneData.Data);
        Assert.Empty(memoryReporter.Reports);
    }

    private sealed class CachedValueType { }

    private sealed class CachedComponentType
    {
        public CachedValueType TaggedValue { get; set; }

        [Browsable(false)]
        public int HiddenValue { get; set; }
    }

    private sealed class IsolatedRegistryInvalidationMarker
    {
        public int Value { get; set; }
    }

    private sealed class FirstSampleConverter : TypeConverter { }
    private sealed class SecondSampleConverter : TypeConverter { }
    private sealed class FirstSampleEditor : UITypeEditor { }
    private sealed class SecondSampleEditor : UITypeEditor { }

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

    private sealed class RecordingLinkEditorService(Func<GameVersion, IpLink[], LinkType, uint, IpLink[]> handler) : ILinkEditorService
    {
        public IpLink[] EditLinks(GameVersion game, IpLink[] links, LinkType linkType, uint ownerAssetID) =>
            handler(game, links, linkType, ownerAssetID);
    }

    private sealed class FakeByteArrayFileDialogService(
        string importFilePath,
        string exportFilePath,
        bool confirmImport,
        bool confirmExport) : IByteArrayFileDialogService
    {
        public int ImportCalls { get; private set; }
        public int ExportCalls { get; private set; }

        public bool TryPickImportFile(out string filePath)
        {
            ImportCalls++;
            filePath = confirmImport ? importFilePath : null;
            return confirmImport;
        }

        public bool TryPickExportFile(out string filePath)
        {
            ExportCalls++;
            filePath = confirmExport ? exportFilePath : null;
            return confirmExport;
        }
    }

    private sealed class FakeByteArrayFileIoService(
        Func<string, byte[]> readHandler,
        Action<string, byte[]> writeHandler) : IByteArrayFileIoService
    {
        public byte[] ReadAllBytes(string filePath) => readHandler(filePath);
        public void WriteAllBytes(string filePath, byte[] data) => writeHandler(filePath, data);
    }

    private sealed class RecordingByteArrayErrorReporter : IByteArrayErrorReporter
    {
        public List<(string Title, string Message, Exception Exception)> Reports { get; } = new();

        public void ReportError(string title, string message, Exception exception)
        {
            Reports.Add((title, message, exception));
        }
    }
}
