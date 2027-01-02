using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopPhysicalExposureTests
{
    private static readonly Type[] ConcreteCameraTypes =
    [
        typeof(FollowCameraAsset),
        typeof(FollowWithOffsetCameraAsset),
        typeof(PathCameraAsset),
        typeof(ShoulderCameraAsset),
        typeof(StaticCameraAsset),
        typeof(StaticFollowCameraAsset),
    ];

    private static readonly HashSet<Type> ExpectedExposedNonEntityTypes =
    [
        typeof(AnimationAsset),
        typeof(AnimationListAsset),
        typeof(CameraCurveAsset),
        typeof(CreditsAsset),
        typeof(CutsceneManagerAsset),
        typeof(DashTrackAsset),
        typeof(DestructibleAsset),
        typeof(DuplicatorAsset),
        typeof(EnvironmentAsset),
        typeof(FogAsset),
        typeof(FollowCameraAsset),
        typeof(FollowWithOffsetCameraAsset),
        typeof(MorphTargetAsset),
        typeof(MovePointAsset),
        typeof(NavigationMeshAsset),
        typeof(PathCameraAsset),
        typeof(SceneSettingsAsset),
        typeof(ShoulderCameraAsset),
        typeof(SlidePropertyAsset),
        typeof(SoundEffectAsset),
        typeof(SoundFXAsset),
        typeof(SoundGroupAsset),
        typeof(SplinePathAsset),
        typeof(StaticCameraAsset),
        typeof(StaticFollowCameraAsset),
        typeof(SurfaceAsset),
        typeof(UIMotionAsset),
        typeof(VillainPropertiesAsset),
        typeof(VolumeAsset),
        typeof(ZipLineAsset),
    ];

    private static readonly HashSet<Type> ExpectedStructuralOnlyNonEntityTypes =
    [
        typeof(AnimationTableAsset),
        typeof(AttackTableAsset),
        typeof(CollisionTableAsset),
        typeof(CutsceneTableAsset),
        typeof(DiscoFloorAsset),
        typeof(GrassMeshAsset),
        typeof(GroupAsset),
        typeof(JawDataTableAsset),
        typeof(LightKitAsset),
        typeof(LODTableAsset),
        typeof(ModelInfoAsset),
        typeof(NPCSettingsAsset),
        typeof(OneLinerAsset),
        typeof(PickupTableAsset),
        typeof(PickupTypesAsset),
        typeof(PipeInfoTableAsset),
        typeof(ProgressScriptAsset),
        typeof(ProjectileAsset),
        typeof(ReactiveAnimationAsset),
        typeof(ScriptAsset),
        typeof(ShrapnelAsset),
        typeof(SimpleShadowTableAsset),
        typeof(SoundInfoAsset),
        typeof(SplineAsset),
        typeof(SubtitlesAsset),
        typeof(SurfaceMapperAsset),
        typeof(TextAsset),
        typeof(ThrowableTableAsset),
        typeof(WireframeAsset),
    ];

    private static readonly HashSet<Type> ExpectedHeaderOnlyNonEntityTypes =
    [
        typeof(ConditionalAsset),
        typeof(CounterAsset),
        typeof(DispatcherAsset),
        typeof(FlyAsset),
        typeof(GustAsset),
        typeof(LightAsset),
        typeof(LobMasterAsset),
        typeof(MarkerAsset),
        typeof(ParticleEmitterAsset),
        typeof(ParticleEmitterPropertyAsset),
        typeof(PortalAsset),
        typeof(TimerAsset),
    ];

    [Fact]
    public void ReflectionSweep_AllOptInNonEntityAssetTypes_Expose30ClassesWith97WritablePropertiesAndHideStructuralOrHeaderOnly()
    {
        AssetMetadataRegistration.EnsureRegistered();

        MethodInfo createAssetMethod = typeof(EvilHopStoragePolicy).GetMethod(
            "CreateDefaultAsset",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(createAssetMethod);
        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);

        var nonEntityInstances = new List<EvilAsset>();
        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            if (assetType == AssetType.Camera)
            {
                foreach (Type cameraType in ConcreteCameraTypes)
                    nonEntityInstances.Add((EvilAsset)Activator.CreateInstance(cameraType));
                continue;
            }

            var instance = (EvilAsset)createAssetMethod.Invoke(null, [assetType]);
            Assert.NotNull(instance);
            if (instance is EvilEntityAsset)
                continue;

            nonEntityInstances.Add(instance);
        }

        var exposedConventionTypes = new HashSet<Type>();
        var hiddenTypes = new HashSet<Type>();
        int totalExposedConventionProperties = 0;

        foreach (EvilAsset instance in nonEntityInstances)
        {
            Type assetClass = instance.GetType();
            if (assetClass == typeof(ParticleSystemAsset))
            {
                // Explicitly registered in AssetMetadataRegistration
                PropertyDescriptor parsPhysical = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(instance))[nameof(EvilAsset.Physical)];
                Assert.NotNull(parsPhysical);
                Assert.True(parsPhysical.IsBrowsable);
                Assert.Equal("Particle System", parsPhysical.Category);
                Assert.IsType<EvilHopPhysicalTypeConverter>(parsPhysical.Converter);
                continue;
            }

            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(assetClass)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(instance);
            PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];

            if (ExpectedExposedNonEntityTypes.Contains(assetClass))
            {
                Assert.True(typeLevelPhysical.IsBrowsable, $"{assetClass.Name}.Physical should be browsable.");
                Assert.IsType<EvilHopPhysicalTypeConverter>(typeLevelPhysical.Converter);
                Assert.NotNull(wrappedPhysical);
                Assert.IsType<EvilHopPhysicalTypeConverter>(wrappedPhysical.Converter);

                var context = new SimpleContext(wrapped, wrappedPhysical);
                PropertyDescriptorCollection subProps = wrappedPhysical.Converter.GetProperties(
                    context,
                    wrappedPhysical.GetValue(instance),
                    [BrowsableAttribute.Yes]);

                Assert.NotEmpty(subProps);
                foreach (PropertyDescriptor subProp in subProps)
                {
                    Assert.True(subProp.IsBrowsable, $"{assetClass.Name}.Physical.{subProp.Name} should be browsable.");
                    Assert.False(subProp.IsReadOnly, $"{assetClass.Name}.Physical.{subProp.Name} should be writable.");
                }

                exposedConventionTypes.Add(assetClass);
                totalExposedConventionProperties += subProps.Count;
            }
            else
            {
                Assert.False(typeLevelPhysical.IsBrowsable, $"{assetClass.Name}.Physical should remain hidden.");
                Assert.Null(wrappedPhysical);
                hiddenTypes.Add(assetClass);
            }
        }

        Assert.Equal(30, ExpectedExposedNonEntityTypes.Count);
        Assert.Equal(ExpectedExposedNonEntityTypes, exposedConventionTypes);
        Assert.Equal(97, totalExposedConventionProperties);

        Assert.Equal(29, ExpectedStructuralOnlyNonEntityTypes.Count);
        Assert.Equal(12, ExpectedHeaderOnlyNonEntityTypes.Count);
        var expectedAllHidden = new HashSet<Type>(ExpectedStructuralOnlyNonEntityTypes);
        expectedAllHidden.UnionWith(ExpectedHeaderOnlyNonEntityTypes);
        Assert.Equal(expectedAllHidden, hiddenTypes);
    }

    [Fact]
    public void ReflectionSweep_AllConcreteDynamicAssetTypes_AutoExposeTypedPhysicalUnderDynamicCategoryAndHideIDynamicAssetOnly()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Type[] concreteDynamicTypes = typeof(DynamicAsset).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(DynamicAsset).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(125, concreteDynamicTypes.Length);

        var exposedTypes = new List<Type>();
        var hiddenTypes = new List<Type>();

        foreach (Type dynamicType in concreteDynamicTypes)
        {
            DynamicAsset instance = dynamicType == typeof(GenericDynamicAsset)
                ? new GenericDynamicAsset(default)
                : (DynamicAsset)Activator.CreateInstance(dynamicType);
            Assert.NotNull(instance);

            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(dynamicType)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);

            bool expectExposed = EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(
                dynamicType,
                typeLevelPhysical.PropertyType,
                AssetMetadataRegistry.Default);

            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(instance);
            PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];

            if (expectExposed)
            {
                Assert.NotEqual(typeof(Physical.IDynamicAsset), typeLevelPhysical.PropertyType);
                Assert.True(typeLevelPhysical.IsBrowsable, $"{dynamicType.Name}.Physical should be auto-exposed.");
                Assert.Equal("Dynamic", typeLevelPhysical.Category);
                Assert.IsType<EvilHopPhysicalTypeConverter>(typeLevelPhysical.Converter);

                Assert.NotNull(wrappedPhysical);
                Assert.True(wrappedPhysical.IsBrowsable);
                Assert.Equal("Dynamic", wrappedPhysical.Category);
                Assert.IsType<EvilHopPhysicalTypeConverter>(wrappedPhysical.Converter);

                PropertyDescriptorCollection subProps = wrappedPhysical.Converter.GetProperties(
                    new SimpleContext(wrapped, wrappedPhysical),
                    wrappedPhysical.GetValue(instance),
                    [BrowsableAttribute.Yes]);

                Assert.NotEmpty(subProps);
                Assert.Null(subProps[nameof(Physical.IDynamicAsset.Kind)]);
                Assert.Null(subProps[nameof(Physical.IDynamicAsset.Version)]);
                Assert.Null(subProps[nameof(Physical.IDynamicAsset.Handle)]);

                foreach (PropertyDescriptor subProp in subProps)
                {
                    Assert.True(subProp.IsBrowsable, $"{dynamicType.Name}.Physical.{subProp.Name} should be browsable.");
                    Assert.False(subProp.IsReadOnly, $"{dynamicType.Name}.Physical.{subProp.Name} should be writable.");
                }

                exposedTypes.Add(dynamicType);
            }
            else
            {
                Assert.Equal(typeof(Physical.IDynamicAsset), typeLevelPhysical.PropertyType);
                Assert.False(typeLevelPhysical.IsBrowsable, $"{dynamicType.Name}.Physical should remain hidden.");
                Assert.Null(wrappedPhysical);
                hiddenTypes.Add(dynamicType);
            }
        }

        Assert.Equal(114, exposedTypes.Count);
        Assert.Equal(11, hiddenTypes.Count);
    }

    [Fact]
    public void RepresentativeNonEntityTypes_PhysicalPropertiesSupportGetValueAndSetValueRoundTrips()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. SurfaceAsset
        var surface = new SurfaceAsset();
        PropertyDescriptorCollection surfacePhysProps = GetPhysicalSubProperties(surface, out object surfacePhys);
        Assert.Null(surfacePhysProps[nameof(SurfaceAsset.StartsOn)]); // duplicate excluded
        SetAndVerify(surfacePhysProps, surfacePhys, nameof(Physical.ISurfaceAsset.SurfType), (byte)7);
        Assert.Equal((byte)7, surface.Physical.SurfType);
        SetAndVerify(surfacePhysProps, surfacePhys, nameof(Physical.ISurfaceAsset.GameSticky), (byte)1);
        Assert.Equal((byte)1, surface.Physical.GameSticky);
        SetAndVerify(surfacePhysProps, surfacePhys, nameof(Physical.ISurfaceAsset.ImpactSound), new AssetId(0x11223344u));
        Assert.Equal(new AssetId(0x11223344u), surface.Physical.ImpactSound);

        // 2. SceneSettingsAsset (previously blank UI)
        var sceneSettings = new SceneSettingsAsset();
        PropertyDescriptorCollection scenePhysProps = GetPhysicalSubProperties(sceneSettings, out object scenePhys);
        Assert.Equal(4, scenePhysProps.Count);
        SetAndVerify(scenePhysProps, scenePhys, nameof(Physical.ISceneSettingsAsset.Unknown1), (short)12);
        SetAndVerify(scenePhysProps, scenePhys, nameof(Physical.ISceneSettingsAsset.Unknown4), (short)-34);
        Assert.Equal((short)12, sceneSettings.Physical.Unknown1);
        Assert.Equal((short)-34, sceneSettings.Physical.Unknown4);

        // 3. SlidePropertyAsset (previously blank UI)
        var slide = new SlidePropertyAsset();
        PropertyDescriptorCollection slidePhysProps = GetPhysicalSubProperties(slide, out object slidePhys);
        Assert.Equal(11, slidePhysProps.Count);
        SetAndVerify(slidePhysProps, slidePhys, nameof(Physical.ISlidePropertyAsset.Unknown1), 2.5f);
        SetAndVerify(slidePhysProps, slidePhys, nameof(Physical.ISlidePropertyAsset.Unknown11), 9.75f);
        Assert.Equal(2.5f, slide.Physical.Unknown1);
        Assert.Equal(9.75f, slide.Physical.Unknown11);

        // 4. VillainPropertiesAsset (previously blank UI)
        var villainProps = new VillainPropertiesAsset();
        PropertyDescriptorCollection villainPhysProps = GetPhysicalSubProperties(villainProps, out object villainPhys);
        Assert.Equal(9, villainPhysProps.Count);
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IVillainPropertiesAsset.Unknown1), 0xABCDu);
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IVillainPropertiesAsset.Unknown8), 3.25f);
        Assert.Equal(0xABCDu, villainProps.Physical.Unknown1);
        Assert.Equal(3.25f, villainProps.Physical.Unknown8);

        // 5. FogAsset
        var fog = new FogAsset();
        PropertyDescriptorCollection fogPhysProps = GetPhysicalSubProperties(fog, out object fogPhys);
        Assert.Single(fogPhysProps);
        SetAndVerify(fogPhysProps, fogPhys, nameof(Physical.IFogAsset.FogType), (byte)3);
        Assert.Equal((byte)3, fog.Physical.FogType);

        // 6. EnvironmentAsset
        var env = new EnvironmentAsset();
        PropertyDescriptorCollection envPhysProps = GetPhysicalSubProperties(env, out object envPhys);
        Assert.Equal(2, envPhysProps.Count);
        SetAndVerify(envPhysProps, envPhys, nameof(Physical.IEnvironmentAsset.EnvironmentFlags), 0x10u);
        SetAndVerify(envPhysProps, envPhys, nameof(Physical.IEnvironmentAsset.LoldHeight), 42.5f);
        Assert.Equal(0x10u, env.Physical.EnvironmentFlags);
        Assert.Equal(42.5f, env.Physical.LoldHeight);

        // 7. SoundFXAsset (includes explicitly un-suppressed LoopCount)
        var sfx = new SoundFXAsset();
        PropertyDescriptorCollection sfxPhysProps = GetPhysicalSubProperties(sfx, out object sfxPhys);
        Assert.Equal(2, sfxPhysProps.Count);
        SetAndVerify(sfxPhysProps, sfxPhys, nameof(Physical.ISoundFXAsset.LoopCount), (byte)4);
        Assert.Equal((byte)4, sfx.Physical.LoopCount);

        // 8. DestructibleAsset (structural StateCount & Padding suppressed)
        var destructible = new DestructibleAsset();
        PropertyDescriptorCollection destPhysProps = GetPhysicalSubProperties(destructible, out object destPhys);
        Assert.Null(destPhysProps[nameof(Physical.IDestructibleAsset.StateCount)]);
        Assert.Null(destPhysProps[nameof(Physical.IDestructibleAsset.Padding)]);
        Assert.Equal(5, destPhysProps.Count);
        SetAndVerify(destPhysProps, destPhys, nameof(Physical.IDestructibleAsset.HitFilter), 0x55u);
        Assert.Equal(0x55u, destructible.Physical.HitFilter);

        // 9. SoundGroupAsset (structural EntryCount, InfoPad0, GroupNamePointer suppressed)
        var soundGroup = new SoundGroupAsset();
        PropertyDescriptorCollection sgPhysProps = GetPhysicalSubProperties(soundGroup, out object sgPhys);
        Assert.Null(sgPhysProps[nameof(Physical.ISoundGroupAsset.EntryCount)]);
        Assert.Null(sgPhysProps[nameof(Physical.ISoundGroupAsset.InfoPad0)]);
        Assert.Null(sgPhysProps[nameof(Physical.ISoundGroupAsset.GroupNamePointer)]);
        Assert.Equal(5, sgPhysProps.Count);
        SetAndVerify(sgPhysProps, sgPhys, nameof(Physical.ISoundGroupAsset.SoundCategory), (byte)2);
        Assert.Equal((byte)2, soundGroup.Physical.SoundCategory);

        // 10. Camera subclasses (Reserved & Unused suppressed; CameraFlags & ValidFlags editable)
        foreach (Type cameraType in ConcreteCameraTypes)
        {
            var cam = (CameraAsset)Activator.CreateInstance(cameraType);
            PropertyDescriptorCollection camPhysProps = GetPhysicalSubProperties(cam, out object camPhys);
            Assert.Null(camPhysProps["Reserved"]);
            Assert.Null(camPhysProps["Unused"]);
            Assert.Equal(2, camPhysProps.Count);
            SetAndVerify(camPhysProps, camPhys, nameof(Physical.ICameraAsset.CameraFlags), 0x0Fu);
            SetAndVerify(camPhysProps, camPhys, nameof(Physical.ICameraAsset.ValidFlags), 0xF0u);
            Assert.Equal(0x0Fu, cam.Physical.CameraFlags);
            Assert.Equal(0xF0u, cam.Physical.ValidFlags);
        }
    }

    [Fact]
    public void DuplicatePropertiesAndStructuralFields_AreExcludedAcrossInterfaces()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var converter = new EvilHopPhysicalTypeConverter();

        // ScriptAsset: Loop is duplicated on ScriptAsset; EventCount is structural -> 0 properties
        var script = new ScriptAsset();
        PropertyDescriptor scriptPhysProp = TypeDescriptor.GetProperties(typeof(ScriptAsset))[nameof(ScriptAsset.Physical)];
        PropertyDescriptorCollection scriptSubProps = converter.GetProperties(new SimpleContext(script, scriptPhysProp), script.Physical, [BrowsableAttribute.Yes]);
        Assert.Empty(scriptSubProps);

        // ProjectileAsset: DestructEnabled & Oriented are duplicated; Reserved is structural -> 0 properties
        var proj = new ProjectileAsset();
        PropertyDescriptor projPhysProp = TypeDescriptor.GetProperties(typeof(ProjectileAsset))[nameof(ProjectileAsset.Physical)];
        PropertyDescriptorCollection projSubProps = converter.GetProperties(new SimpleContext(proj, projPhysProp), proj.Physical, [BrowsableAttribute.Yes]);
        Assert.Empty(projSubProps);

        // SplinePathAsset: IsExclusive & HasHover duplicated; Pad0, ForwardCount, BackwardCount, pointers structural; Used exposed
        var splinePath = new SplinePathAsset();
        PropertyDescriptorCollection splinePathProps = GetPhysicalSubProperties(splinePath, out _);
        Assert.Single(splinePathProps);
        Assert.NotNull(splinePathProps[nameof(Physical.ISplinePathAsset.Used)]);
        Assert.Null(splinePathProps[nameof(SplinePathAsset.IsExclusive)]);
        Assert.Null(splinePathProps[nameof(SplinePathAsset.HasHover)]);
        Assert.Null(splinePathProps[nameof(Physical.ISplinePathAsset.Pad0)]);
        Assert.Null(splinePathProps[nameof(Physical.ISplinePathAsset.ForwardCount)]);
        Assert.Null(splinePathProps[nameof(Physical.ISplinePathAsset.ForwardIdsPointer)]);

        // DuplicatorAsset: TemplateBaseId & TemplateLinkCount suppressed; Avatar, TemplateBaseType, TemplateBaseFlags exposed
        var dup = new DuplicatorAsset();
        PropertyDescriptorCollection dupProps = GetPhysicalSubProperties(dup, out _);
        Assert.Null(dupProps[nameof(Physical.IDuplicatorAsset.TemplateBaseId)]);
        Assert.Null(dupProps[nameof(Physical.IDuplicatorAsset.TemplateLinkCount)]);
        Assert.NotNull(dupProps[nameof(Physical.IDuplicatorAsset.Avatar)]);
        Assert.NotNull(dupProps[nameof(Physical.IDuplicatorAsset.TemplateBaseType)]);
        Assert.NotNull(dupProps[nameof(Physical.IDuplicatorAsset.TemplateBaseFlags)]);
    }

    [Fact]
    public void ExplicitRegistrations_TakePrecedenceOverConventionAndKeepExactCategories()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // EvilEntityAsset keeps Entity References category
        PropertyDescriptor simpPhysical = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new SimpleObjectAsset()))[nameof(EvilEntityAsset.Physical)];
        Assert.NotNull(simpPhysical);
        Assert.Equal("\t\t\t\tEntity References", simpPhysical.Category);
        Assert.IsType<EvilHopPhysicalTypeConverter>(simpPhysical.Converter);

        // ParticleSystemAsset keeps Particle System category and suppresses CommandCount
        var pars = new ParticleSystemAsset();
        PropertyDescriptor parsPhysical = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(pars))[nameof(ParticleSystemAsset.Physical)];
        Assert.NotNull(parsPhysical);
        Assert.Equal("Particle System", parsPhysical.Category);
        Assert.IsType<EvilHopPhysicalTypeConverter>(parsPhysical.Converter);
        PropertyDescriptorCollection parsSubProps = GetPhysicalSubProperties(pars, out _);
        Assert.Null(parsSubProps[nameof(Physical.IParticleSystemAsset.CommandCount)]);
        Assert.NotNull(parsSubProps[nameof(Physical.IParticleSystemAsset.SystemType)]);
        Assert.NotNull(parsSubProps[nameof(Physical.IParticleSystemAsset.CommandData)]);

        // Seven explicit DynamicAsset subclasses keep Dynamic category
        EvilAsset[] explicitDynamics =
        [
            new BusStopDynamicAsset(),
            new RaceTimerDynamicAsset(),
            new RingControlDynamicAsset(),
            new RingDynamicAsset(),
            new TalkBoxDynamicAsset(),
            new TeleportDynamicAsset(),
            new EnemySBStandardDynamicAsset(),
        ];

        foreach (EvilAsset dynamicAsset in explicitDynamics)
        {
            PropertyDescriptor dynPhysical = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(dynamicAsset))[nameof(EvilBaseAsset.Physical)];
            Assert.NotNull(dynPhysical);
            Assert.True(dynPhysical.IsBrowsable);
            Assert.Equal("Dynamic", dynPhysical.Category);
            Assert.IsType<EvilHopPhysicalTypeConverter>(dynPhysical.Converter);
        }

        // RingControlDynamicAsset keeps NumNextRingsToShow (explicit override) and hides RingCount + duplicate Kind
        PropertyDescriptorCollection ringControlProps = GetPhysicalSubProperties(new RingControlDynamicAsset(), out _);
        Assert.NotNull(ringControlProps[nameof(Physical.IRingControlDynamicAsset.NumNextRingsToShow)]);
        Assert.Null(ringControlProps[nameof(Physical.IRingControlDynamicAsset.RingCount)]);
        Assert.Null(ringControlProps[nameof(DynamicAsset.Kind)]);
    }

    [Fact]
    public void IsolatedRegistry_ConcreteOverrideAndInterfaceOverrides_RespectVersionedCacheInvalidation()
    {
        var isolatedRegistry = new AssetMetadataRegistry();
        isolatedRegistry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });
        isolatedRegistry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        var provider = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(FogAsset)), isolatedRegistry);

        // Convention exposes FogAsset.Physical (IFogAsset.FogType is non-structural & writable)
        PropertyDescriptor fogPhysical1 = provider.GetTypeDescriptor(typeof(FogAsset)).GetProperties()[nameof(FogAsset.Physical)];
        Assert.NotNull(fogPhysical1);
        Assert.True(fogPhysical1.IsBrowsable);
        Assert.IsType<EvilHopPhysicalTypeConverter>(fogPhysical1.Converter);

        // Explicit concrete IsBrowsable = false on FogAsset wins over convention
        isolatedRegistry.RegisterProperty(typeof(FogAsset), nameof(FogAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });
        PropertyDescriptor fogPhysical2 = provider.GetTypeDescriptor(typeof(FogAsset)).GetProperties()[nameof(FogAsset.Physical)];
        Assert.NotNull(fogPhysical2);
        Assert.False(fogPhysical2.IsBrowsable);

        // Structural-only TextAsset stays hidden by default, then exposes if ITextAsset.Length is explicitly opted in
        var textProvider = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(TextAsset)), isolatedRegistry);
        PropertyDescriptor textPhysical1 = textProvider.GetTypeDescriptor(typeof(TextAsset)).GetProperties()[nameof(TextAsset.Physical)];
        Assert.NotNull(textPhysical1);
        Assert.False(textPhysical1.IsBrowsable);

        isolatedRegistry.RegisterProperty(
            typeof(Physical.ITextAsset),
            nameof(Physical.ITextAsset.Length),
            new PropertyMetadataOverride { IsBrowsable = true });

        PropertyDescriptor textPhysical2 = textProvider.GetTypeDescriptor(typeof(TextAsset)).GetProperties()[nameof(TextAsset.Physical)];
        Assert.NotNull(textPhysical2);
        Assert.True(textPhysical2.IsBrowsable);
        Assert.IsType<EvilHopPhysicalTypeConverter>(textPhysical2.Converter);
    }

    [Fact]
    public void EvilHopPhysicalTypeConverter_CacheKeyIncludesOwnerComponentType()
    {
        AssetMetadataRegistration.EnsureRegistered();
        EvilHopPhysicalTypeConverter.ClearCache();

        var converter = new EvilHopPhysicalTypeConverter();
        var backing = new SharedInterfaceBacking();

        PropertyDescriptor ownerWithoutDupProp = TypeDescriptor.GetProperties(typeof(OwnerWithoutDuplicate))[nameof(OwnerWithoutDuplicate.Physical)];
        PropertyDescriptor ownerWithDupProp = TypeDescriptor.GetProperties(typeof(OwnerWithDuplicate))[nameof(OwnerWithDuplicate.Physical)];

        var contextWithoutDup = new SimpleContext(new OwnerWithoutDuplicate(), ownerWithoutDupProp);
        var contextWithDup = new SimpleContext(new OwnerWithDuplicate(), ownerWithDupProp);

        PropertyDescriptorCollection propsWithoutDup1 = converter.GetProperties(contextWithoutDup, backing, [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection propsWithoutDup2 = converter.GetProperties(contextWithoutDup, backing, [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection propsWithDup1 = converter.GetProperties(contextWithDup, backing, [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection propsWithDup2 = converter.GetProperties(contextWithDup, backing, [BrowsableAttribute.Yes]);

        Assert.Same(propsWithoutDup1, propsWithoutDup2);
        Assert.Same(propsWithDup1, propsWithDup2);
        Assert.NotSame(propsWithoutDup1, propsWithDup1);

        Assert.NotNull(propsWithoutDup1[nameof(ISharedPhysicalSample.SharedFlag)]);
        Assert.NotNull(propsWithoutDup1[nameof(ISharedPhysicalSample.ExtraValue)]);
        Assert.Null(propsWithoutDup1[nameof(ISharedPhysicalSample.ItemCount)]); // structural suppressed

        Assert.Null(propsWithDup1[nameof(ISharedPhysicalSample.SharedFlag)]); // duplicate excluded for OwnerWithDuplicate
        Assert.NotNull(propsWithDup1[nameof(ISharedPhysicalSample.ExtraValue)]);
        Assert.Null(propsWithDup1[nameof(ISharedPhysicalSample.ItemCount)]);
    }

    [Fact]
    public void AssetReferenceStateCache_ResolvesAssetIdsInsideAutoExposedNonEntityPhysicalNodes()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint loadedId = 0x10000001u;
        const uint missingId = 0xDEAD0099u;
        var missingIds = new HashSet<uint> { missingId };

        var cache = new AssetReferenceStateCache((id, required) =>
        {
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return missingIds.Contains(id)
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        var surfaceLoaded = new SurfaceAsset();
        surfaceLoaded.Physical.ImpactSound = new AssetId(loadedId);
        surfaceLoaded.Physical.DashRampTarget = new AssetId(loadedId);

        var surfaceMissing = new SurfaceAsset();
        surfaceMissing.Physical.ImpactSound = new AssetId(missingId);
        surfaceMissing.Physical.DashRampTarget = new AssetId(missingId);

        PropertyDescriptorCollection surfacePhysProps = GetPhysicalSubProperties(surfaceMissing, out _);
        PropertyDescriptor impactSoundProp = surfacePhysProps[nameof(Physical.ISurfaceAsset.ImpactSound)];
        PropertyDescriptor dashRampTargetProp = surfacePhysProps[nameof(Physical.ISurfaceAsset.DashRampTarget)];
        Assert.NotNull(impactSoundProp);
        Assert.NotNull(dashRampTargetProp);

        // Single-value resolution
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolveSingleValue(impactSoundProp, [nameof(SurfaceAsset.Physical), nameof(Physical.ISurfaceAsset.ImpactSound)], surfaceMissing.Physical.ImpactSound));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolveSingleValue(impactSoundProp, [nameof(SurfaceAsset.Physical), nameof(Physical.ISurfaceAsset.ImpactSound)], surfaceLoaded.Physical.ImpactSound));

        // Multi-value resolution through DynamicTypeDescriptor and Physical path segments
        object[] selected =
        [
            DynamicTypeDescriptor.Create(surfaceLoaded),
            DynamicTypeDescriptor.Create(surfaceMissing),
        ];

        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolve(impactSoundProp, [nameof(SurfaceAsset.Physical), nameof(Physical.ISurfaceAsset.ImpactSound)], selected, out bool hit1));
        Assert.False(hit1);

        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolve(dashRampTargetProp, [nameof(SurfaceAsset.Physical), nameof(Physical.ISurfaceAsset.DashRampTarget)], selected, out bool hit2));
        Assert.False(hit2);
    }

    [Fact]
    public void GetOwnerPropertyNames_CachesImmutableSetAndPreservesNullAndInterfaceHandling()
    {
        Assert.Null(EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(null));
        Assert.Null(EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(typeof(Physical.ISurfaceAsset)));

        IReadOnlySet<string> first = EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(typeof(SurfaceAsset));
        IReadOnlySet<string> second = EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(typeof(SurfaceAsset));

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.DoesNotContain(nameof(EvilAsset.Physical), first);
        Assert.Contains(nameof(SurfaceAsset.StartsOn), first);
        Assert.DoesNotContain("startson", first);
    }

    [Fact]
    public void HasExposedPhysicalProperties_CachesResultsAndPreservesImmediateFalseEdgeCases()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(null, typeof(Physical.ISurfaceAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), null, AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(SurfaceAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.IAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.IBaseAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(GenericDynamicAsset), typeof(Physical.IDynamicAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.IAsset), null));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.IBaseAsset), null));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(GenericDynamicAsset), typeof(Physical.IDynamicAsset), null));

        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.ISurfaceAsset), AssetMetadataRegistry.Default));
        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.ISurfaceAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TimerAsset), typeof(Physical.IBaseAsset), AssetMetadataRegistry.Default));
    }

    [Fact]
    public void HasExposedPhysicalProperties_InvalidatesPerRegistryVersionWithoutAffectingOtherRegistries()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var isolatedA = new AssetMetadataRegistry();
        var isolatedB = new AssetMetadataRegistry();

        long versionBefore = isolatedA.Version;
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedA));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedB));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), null));

        // Opting in a structural property increments Version and swaps ProviderCache
        isolatedA.RegisterProperty(
            typeof(Physical.ITextAsset),
            nameof(Physical.ITextAsset.Length),
            new PropertyMetadataOverride { IsBrowsable = true });

        Assert.True(isolatedA.Version > versionBefore);
        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedA));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedB));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), AssetMetadataRegistry.Default));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), null));

        // Marking the opted-in property read-only increments Version and invalidates the cached true result
        isolatedA.RegisterProperty(
            typeof(Physical.ITextAsset),
            nameof(Physical.ITextAsset.Length),
            new PropertyMetadataOverride { IsBrowsable = true, IsReadOnly = true });

        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedA));

        // Restoring writability re-exposes the property
        isolatedA.RegisterProperty(
            typeof(Physical.ITextAsset),
            nameof(Physical.ITextAsset.Length),
            new PropertyMetadataOverride { IsBrowsable = true, IsReadOnly = false });

        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(TextAsset), typeof(Physical.ITextAsset), isolatedA));
    }

    [Fact]
    public void HasExposedPhysicalProperties_NullRegistryFallbackIgnoresRegistryOverrides()
    {
        var isolated = new AssetMetadataRegistry();
        isolated.RegisterProperty(
            typeof(IStructuralOnlyPhysicalSample),
            nameof(IStructuralOnlyPhysicalSample.ItemCount),
            new PropertyMetadataOverride { IsBrowsable = true });

        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(OwnerWithStructuralOnlyPhysical), typeof(IStructuralOnlyPhysicalSample), isolated));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(OwnerWithStructuralOnlyPhysical), typeof(IStructuralOnlyPhysicalSample), null));
        Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(OwnerWithStructuralOnlyPhysical), typeof(IStructuralOnlyPhysicalSample), null));

        // Null registry still exposes non-structural writable properties
        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.ISurfaceAsset), null));
        Assert.True(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(typeof(SurfaceAsset), typeof(Physical.ISurfaceAsset), null));
    }

    [Fact]
    public void ReflectionSweep_AllPublicNonAssetEvilHopTypesWithPhysical_ExpandWritableAndSuppressStructuralOnly()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Type[] nonAssetPhysicalTypes = typeof(EvilAsset).Assembly
            .GetExportedTypes()
            .Where(t => !t.IsInterface &&
                !t.IsEnum &&
                !typeof(EvilAsset).IsAssignableFrom(t) &&
                AssetTypeDescriptionProvider.IsEvilHopType(t))
            .Where(t =>
            {
                PropertyInfo phys = t.GetProperty(nameof(EvilAsset.Physical), BindingFlags.Public | BindingFlags.Instance);
                return phys != null && phys.PropertyType.IsInterface;
            })
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Type[] expectedAll =
        [
            typeof(AnimationTableAsset.File),
            typeof(AnimationTableAsset.State),
            typeof(CutsceneTableEntry),
            typeof(DuplicatorAsset.Villain),
        ];
        Assert.Equal(expectedAll, nonAssetPhysicalTypes);

        var expectedExposedCounts = new Dictionary<Type, int>
        {
            [typeof(DuplicatorAsset.Villain)] = 7,
            [typeof(CutsceneTableEntry)] = 3,
        };
        var expectedSuppressed = new HashSet<Type>
        {
            typeof(AnimationTableAsset.File),
            typeof(AnimationTableAsset.State),
        };

        var actualExposed = new Dictionary<Type, int>();
        var actualSuppressed = new HashSet<Type>();

        foreach (Type type in nonAssetPhysicalTypes)
        {
            Assert.True(
                AssetMetadataRegistration.IsProviderRegisteredForType(type),
                $"{type.FullName} should have AssetTypeDescriptionProvider registered at startup.");

            object instance = Activator.CreateInstance(type);
            Assert.NotNull(instance);

            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(type)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(instance);
            PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];

            if (expectedExposedCounts.TryGetValue(type, out int expectedCount))
            {
                Assert.True(typeLevelPhysical.IsBrowsable, $"{type.FullName}.Physical should be browsable.");
                Assert.IsType<EvilHopPhysicalTypeConverter>(typeLevelPhysical.Converter);
                Assert.NotNull(wrappedPhysical);
                Assert.True(wrappedPhysical.IsBrowsable);
                Assert.IsType<EvilHopPhysicalTypeConverter>(wrappedPhysical.Converter);

                object physicalValue = wrappedPhysical.GetValue(instance);
                Assert.NotNull(physicalValue);

                PropertyDescriptorCollection subProps = wrappedPhysical.Converter.GetProperties(
                    new SimpleContext(wrapped, wrappedPhysical),
                    physicalValue,
                    [BrowsableAttribute.Yes]);

                Assert.Equal(expectedCount, subProps.Count);
                foreach (PropertyDescriptor subProp in subProps)
                {
                    Assert.True(subProp.IsBrowsable, $"{type.FullName}.Physical.{subProp.Name} should be browsable.");
                    Assert.False(subProp.IsReadOnly, $"{type.FullName}.Physical.{subProp.Name} should be writable.");
                }

                actualExposed[type] = subProps.Count;
            }
            else
            {
                Assert.False(typeLevelPhysical.IsBrowsable, $"{type.FullName}.Physical should be suppressed.");
                Assert.Null(TypeDescriptor.GetProperties(type, [BrowsableAttribute.Yes])[nameof(EvilAsset.Physical)]);
                Assert.Null(wrappedPhysical);
                Assert.False(EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(
                    type,
                    typeLevelPhysical.PropertyType,
                    AssetMetadataRegistry.Default));
                actualSuppressed.Add(type);
            }
        }

        Assert.Equal(expectedExposedCounts, actualExposed);
        Assert.Equal(expectedSuppressed, actualSuppressed);
    }

    [Fact]
    public void NonAssetEvilHopTypes_PhysicalPropertiesSupportExpansionAndValueRoundTrips()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. DuplicatorAsset.Villain: 7 exposed IEntity fields
        var villain = new DuplicatorAsset.Villain();
        PropertyDescriptorCollection villainPhysProps = GetPhysicalSubPropertiesForObject(villain, out object villainPhys);
        Assert.Equal(7, villainPhysProps.Count);

        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.Subtype), (byte)5);
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.PFlags), (byte)0x1Au);
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.CollisionFlags), CollisionFlags.PreciseCollision);
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.SurfaceId), new AssetId(0x10203040u));
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.ModelId), new AssetId(0x50607080u));
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.AnimListId), new AssetId(0x90A0B0C0u));
        SetAndVerify(villainPhysProps, villainPhys, nameof(Physical.IEntity.SeeThroughSpeed), 2.75f);

        Assert.Equal((byte)5, villain.Physical.Subtype);
        Assert.Equal((byte)0x1Au, villain.Physical.PFlags);
        Assert.Equal(CollisionFlags.PreciseCollision, villain.Physical.CollisionFlags);
        Assert.Equal(new AssetId(0x10203040u), villain.Physical.SurfaceId);
        Assert.Equal(new AssetId(0x50607080u), villain.Physical.ModelId);
        Assert.Equal(new AssetId(0x90A0B0C0u), villain.Physical.AnimListId);
        Assert.Equal(2.75f, villain.Physical.SeeThroughSpeed);

        // Direct TypeDescriptor lookup (without DynamicTypeDescriptor wrapper) resolves the same 7 fields
        PropertyDescriptor directVillainPhysProp = TypeDescriptor.GetProperties(villain)[nameof(DuplicatorAsset.Villain.Physical)];
        Assert.NotNull(directVillainPhysProp);
        Assert.IsType<EvilHopPhysicalTypeConverter>(directVillainPhysProp.Converter);
        PropertyDescriptorCollection directVillainSubProps = directVillainPhysProp.Converter.GetProperties(
            new SimpleContext(villain, directVillainPhysProp),
            villain.Physical,
            [BrowsableAttribute.Yes]);
        Assert.Equal(7, directVillainSubProps.Count);

        // 2. CutsceneTableEntry: 3 exposed ICutsceneHeader fields; AssetId and structural counts/sizes suppressed
        var entry = new CutsceneTableEntry();
        PropertyDescriptorCollection entryPhysProps = GetPhysicalSubPropertiesForObject(entry, out object entryPhys);
        Assert.Equal(3, entryPhysProps.Count);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.AssetId)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.NumData)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.NumTime)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.HeaderSize)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.VisCount)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.VisSize)]);
        Assert.Null(entryPhysProps[nameof(Physical.ICutsceneHeader.BreakCount)]);

        SetAndVerify(entryPhysProps, entryPhys, nameof(Physical.ICutsceneHeader.MaxModel), 12u);
        SetAndVerify(entryPhysProps, entryPhys, nameof(Physical.ICutsceneHeader.MaxBufEven), 4096u);
        SetAndVerify(entryPhysProps, entryPhys, nameof(Physical.ICutsceneHeader.MaxBufOdd), 8192u);

        Assert.Equal(12u, entry.Physical.MaxModel);
        Assert.Equal(4096u, entry.Physical.MaxBufEven);
        Assert.Equal(8192u, entry.Physical.MaxBufOdd);

        // 3. AnimationTableAsset.File & State: structural-only offsets/counts hidden
        var animFile = new AnimationTableAsset.File();
        Assert.False(TypeDescriptor.GetProperties(typeof(AnimationTableAsset.File))[nameof(AnimationTableAsset.File.Physical)].IsBrowsable);
        Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(animFile))[nameof(AnimationTableAsset.File.Physical)]);

        var animState = new AnimationTableAsset.State();
        Assert.False(TypeDescriptor.GetProperties(typeof(AnimationTableAsset.State))[nameof(AnimationTableAsset.State.Physical)].IsBrowsable);
        Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(animState))[nameof(AnimationTableAsset.State.Physical)]);
    }

    [Fact]
    public void IsolatedRegistry_NonAssetExplicitConcretePhysicalOverride_IsPreservedOverConvention()
    {
        var isolatedRegistry = new AssetMetadataRegistry();
        EvilHopAssetMetadataRules.Register(isolatedRegistry);

        // Convention exposes DuplicatorAsset.Villain.Physical when no concrete override exists
        var villainProvider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(DuplicatorAsset.Villain)),
            isolatedRegistry);
        PropertyDescriptor villainPhys1 = villainProvider
            .GetTypeDescriptor(typeof(DuplicatorAsset.Villain))
            .GetProperties()[nameof(DuplicatorAsset.Villain.Physical)];
        Assert.NotNull(villainPhys1);
        Assert.True(villainPhys1.IsBrowsable);
        Assert.IsType<EvilHopPhysicalTypeConverter>(villainPhys1.Converter);

        // Explicit concrete IsBrowsable = false override on DuplicatorAsset.Villain is preserved
        isolatedRegistry.RegisterProperty(
            typeof(DuplicatorAsset.Villain),
            nameof(DuplicatorAsset.Villain.Physical),
            new PropertyMetadataOverride { IsBrowsable = false });
        PropertyDescriptor villainPhys2 = villainProvider
            .GetTypeDescriptor(typeof(DuplicatorAsset.Villain))
            .GetProperties()[nameof(DuplicatorAsset.Villain.Physical)];
        Assert.NotNull(villainPhys2);
        Assert.False(villainPhys2.IsBrowsable);

        // Convention hides AnimationTableAsset.File.Physical when RawDataOffset is hidden
        var animFileProvider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(AnimationTableAsset.File)),
            isolatedRegistry);
        PropertyDescriptor animFilePhys1 = animFileProvider
            .GetTypeDescriptor(typeof(AnimationTableAsset.File))
            .GetProperties()[nameof(AnimationTableAsset.File.Physical)];
        Assert.NotNull(animFilePhys1);
        Assert.False(animFilePhys1.IsBrowsable);

        // Explicit concrete Physical override on AnimationTableAsset.File is preserved
        isolatedRegistry.RegisterProperty(
            typeof(AnimationTableAsset.File),
            nameof(AnimationTableAsset.File.Physical),
            new PropertyMetadataOverride
            {
                Category = "Custom Animation",
                IsBrowsable = true,
                TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
            });
        PropertyDescriptor animFilePhys2 = animFileProvider
            .GetTypeDescriptor(typeof(AnimationTableAsset.File))
            .GetProperties()[nameof(AnimationTableAsset.File.Physical)];
        Assert.NotNull(animFilePhys2);
        Assert.True(animFilePhys2.IsBrowsable);
        Assert.Equal("Custom Animation", animFilePhys2.Category);
        Assert.IsType<EvilHopPhysicalTypeConverter>(animFilePhys2.Converter);

        // Without a concrete override, opting IAnimationTableState.EffectOffset back in re-exposes State.Physical
        var animStateProvider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(AnimationTableAsset.State)),
            isolatedRegistry);
        PropertyDescriptor animStatePhys1 = animStateProvider
            .GetTypeDescriptor(typeof(AnimationTableAsset.State))
            .GetProperties()[nameof(AnimationTableAsset.State.Physical)];
        Assert.NotNull(animStatePhys1);
        Assert.False(animStatePhys1.IsBrowsable);

        isolatedRegistry.RegisterProperty(
            typeof(Physical.IAnimationTableState),
            nameof(Physical.IAnimationTableState.EffectOffset),
            new PropertyMetadataOverride { IsBrowsable = true });
        PropertyDescriptor animStatePhys2 = animStateProvider
            .GetTypeDescriptor(typeof(AnimationTableAsset.State))
            .GetProperties()[nameof(AnimationTableAsset.State.Physical)];
        Assert.NotNull(animStatePhys2);
        Assert.True(animStatePhys2.IsBrowsable);
        Assert.IsType<EvilHopPhysicalTypeConverter>(animStatePhys2.Converter);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void PolicyCaches_SteadyStateQueriesAllocateZeroManagedBytes()
    {
        AssetMetadataRegistration.EnsureRegistered();
        var isolated = new AssetMetadataRegistry();

        AllocationAssert.ZeroBytes(() =>
        {
            IReadOnlySet<string> names = EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(typeof(SurfaceAsset));
            Assert.NotNull(names);
        });

        AllocationAssert.ZeroBytes(() =>
        {
            bool exposed = EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(
                typeof(SurfaceAsset),
                typeof(Physical.ISurfaceAsset),
                AssetMetadataRegistry.Default);
            Assert.True(exposed);
        });

        AllocationAssert.ZeroBytes(() =>
        {
            bool exposed = EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(
                typeof(TextAsset),
                typeof(Physical.ITextAsset),
                isolated);
            Assert.False(exposed);
        });

        AllocationAssert.ZeroBytes(() =>
        {
            bool exposed = EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(
                typeof(SurfaceAsset),
                typeof(Physical.ISurfaceAsset),
                null);
            Assert.True(exposed);
        });
    }

    private interface IStructuralOnlyPhysicalSample
    {
        uint ItemCount { get; set; }
    }

    private sealed class OwnerWithStructuralOnlyPhysical
    {
        public IStructuralOnlyPhysicalSample Physical => null;
    }

    private static PropertyDescriptorCollection GetPhysicalSubProperties(EvilAsset asset, out object physicalValue) =>
        GetPhysicalSubPropertiesForObject(asset, out physicalValue);

    private static PropertyDescriptorCollection GetPhysicalSubPropertiesForObject(object component, out object physicalValue)
    {
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(component);
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
        Assert.NotNull(physicalProp);
        Assert.True(physicalProp.IsBrowsable);
        Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);
        physicalValue = physicalProp.GetValue(component);
        Assert.NotNull(physicalValue);
        return physicalProp.Converter.GetProperties(new SimpleContext(wrapped, physicalProp), physicalValue, [BrowsableAttribute.Yes]);
    }

    private static void SetAndVerify<T>(PropertyDescriptorCollection props, object target, string propName, T newValue)
    {
        PropertyDescriptor prop = props[propName];
        Assert.NotNull(prop);
        Assert.False(prop.IsReadOnly);
        prop.SetValue(target, newValue);
        Assert.Equal(newValue, prop.GetValue(target));
    }

    private interface ISharedPhysicalSample
    {
        byte SharedFlag { get; set; }
        int ExtraValue { get; set; }
        uint ItemCount { get; set; }
    }

    private sealed class SharedInterfaceBacking : ISharedPhysicalSample
    {
        public byte SharedFlag { get; set; }
        public int ExtraValue { get; set; }
        public uint ItemCount { get; set; }
    }

    private sealed class OwnerWithoutDuplicate
    {
        public ISharedPhysicalSample Physical { get; } = new SharedInterfaceBacking();
    }

    private sealed class OwnerWithDuplicate
    {
        public byte SharedFlag { get; set; }
        public ISharedPhysicalSample Physical { get; } = new SharedInterfaceBacking();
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
}
