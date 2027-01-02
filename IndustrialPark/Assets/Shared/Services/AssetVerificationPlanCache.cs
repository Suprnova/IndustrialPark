using EvilHop.Common;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

internal static class AssetVerificationPlanCache
{
    internal enum EventValidationKind : byte
    {
        None = 0,
        EvilHopLink = 1,
        ScriptEvent = 2,
        ProgressEvent = 3,
    }

    internal enum PropertyStepKind : byte
    {
        UInt32Reference = 0,
        NullableUInt32Reference = 1,
        GenericAssetDataContainer = 2,
        LegacyAssetIDArray = 3,
        LegacyAssetIDList = 4,
        LegacyAssetIDImmutableArray = 5,
        LegacyAssetIDEnumerable = 6,
        EvilHopAssetIdArray = 7,
        EvilHopAssetIdList = 8,
        EvilHopAssetIdImmutableArray = 9,
        EvilHopAssetIdEnumerable = 10,
        TypedEnumerableHandler = 11,
        GeneralEnumerable = 12,
        NestedObject = 13,
    }

    internal delegate void EnumerablePropertyVerifier(
        DefaultAssetVerificationService service,
        object instance,
        string propName,
        bool required,
        List<string> result,
        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited);

    internal readonly struct PropertyVerificationStep
    {
        public PropertyVerificationStep(
            string name,
            PropertyStepKind kind,
            bool required,
            bool requireFirstOnly,
            bool skipWhenRootVisited,
            bool canBeDefaultImmutableArray,
            Type nestedViewType,
            Delegate accessor)
        {
            Name = name;
            Kind = kind;
            Required = required;
            RequireFirstOnly = requireFirstOnly;
            SkipWhenRootVisited = skipWhenRootVisited;
            CanBeDefaultImmutableArray = canBeDefaultImmutableArray;
            NestedViewType = nestedViewType;
            Accessor = accessor;
        }

        public string Name { get; }
        public PropertyStepKind Kind { get; }
        public bool Required { get; }
        public bool RequireFirstOnly { get; }
        public bool SkipWhenRootVisited { get; }
        public bool CanBeDefaultImmutableArray { get; }
        public Type NestedViewType { get; }
        public Delegate Accessor { get; }
    }

    internal sealed class TypeVerificationPlan
    {
        public TypeVerificationPlan(
            bool isIgnoredType,
            bool isValueType,
            EventValidationKind eventValidationKind,
            bool isAnimationAsset,
            bool isParticleSystemAsset,
            bool isTextAsset,
            bool isCameraAsset,
            bool isVillainAsset,
            bool verifyModel,
            bool modelRequired,
            bool verifySurface,
            bool surfaceRequired,
            bool verifyAnimList,
            bool animListRequired,
            bool hasConditionalRootSkipProperties,
            PropertyVerificationStep[] properties)
        {
            IsIgnoredType = isIgnoredType;
            IsValueType = isValueType;
            EventValidationKind = eventValidationKind;
            IsAnimationAsset = isAnimationAsset;
            IsParticleSystemAsset = isParticleSystemAsset;
            IsTextAsset = isTextAsset;
            IsCameraAsset = isCameraAsset;
            IsVillainAsset = isVillainAsset;
            VerifyModel = verifyModel;
            ModelRequired = modelRequired;
            VerifySurface = verifySurface;
            SurfaceRequired = surfaceRequired;
            VerifyAnimList = verifyAnimList;
            AnimListRequired = animListRequired;
            HasRootChecks = eventValidationKind != EventValidationKind.None
                || isAnimationAsset
                || isParticleSystemAsset
                || isTextAsset
                || isCameraAsset
                || isVillainAsset
                || verifyModel
                || verifySurface
                || verifyAnimList;
            HasConditionalRootSkipProperties = hasConditionalRootSkipProperties;
            Properties = properties;
        }

        public bool IsIgnoredType { get; }
        public bool IsValueType { get; }
        public EventValidationKind EventValidationKind { get; }
        public bool IsAnimationAsset { get; }
        public bool IsParticleSystemAsset { get; }
        public bool IsTextAsset { get; }
        public bool IsCameraAsset { get; }
        public bool IsVillainAsset { get; }
        public bool VerifyModel { get; }
        public bool ModelRequired { get; }
        public bool VerifySurface { get; }
        public bool SurfaceRequired { get; }
        public bool VerifyAnimList { get; }
        public bool AnimListRequired { get; }
        public bool HasRootChecks { get; }
        public bool HasConditionalRootSkipProperties { get; }
        public PropertyVerificationStep[] Properties { get; }

        public bool IsNoOp => IsIgnoredType || (!HasRootChecks && Properties.Length == 0);
    }

    private sealed class PlanCacheSnapshot(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type InstanceType, Type ViewType), TypeVerificationPlan> Plans { get; } = new();
    }

    private static PlanCacheSnapshot currentSnapshot;

    // Compiled accessors depend only on PropertyInfo / Type (never on metadata overrides),
    // so they survive AssetMetadataRegistry.Default.Version invalidations without recompilation.
    private static readonly ConcurrentDictionary<Type, Type> EnumerableElementTypeCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, uint>> UInt32GetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, uint?>> NullableUInt32GetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, GenericAssetDataContainer>> GadcGetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, object>> ObjectGetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Delegate> TypedCollectionGetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, EnumerablePropertyVerifier> TypedEnumerableVerifierCache = new();

    private static readonly MethodInfo VerifyImmutableArrayMethod =
        typeof(AssetVerificationPlanCache).GetMethod(nameof(CreateImmutableArrayVerifier), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo VerifyListMethod =
        typeof(AssetVerificationPlanCache).GetMethod(nameof(CreateListVerifier), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo VerifyArrayMethod =
        typeof(AssetVerificationPlanCache).GetMethod(nameof(CreateArrayVerifier), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static TypeVerificationPlan GetPlan(Type instanceType, Type viewType)
    {
        PlanCacheSnapshot snapshot = GetCurrentSnapshot();
        return snapshot.Plans.GetOrAdd(
            (instanceType, viewType),
            static (key, snap) => BuildTypePlan(key.InstanceType, key.ViewType, snap),
            snapshot);
    }

    private static PlanCacheSnapshot GetCurrentSnapshot()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        PlanCacheSnapshot snapshot = Volatile.Read(ref currentSnapshot);
        if (snapshot != null && snapshot.Version == currentVersion)
            return snapshot;

        var updated = new PlanCacheSnapshot(currentVersion);
        PlanCacheSnapshot previous = Interlocked.CompareExchange(ref currentSnapshot, updated, snapshot);
        if (previous == snapshot)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    private static TypeVerificationPlan BuildTypePlan(Type instanceType, Type viewType, PlanCacheSnapshot snapshot)
    {
        if (IsPrimitiveOrIgnoredType(instanceType))
        {
            return new TypeVerificationPlan(
                isIgnoredType: true,
                isValueType: instanceType.IsValueType,
                eventValidationKind: EventValidationKind.None,
                isAnimationAsset: false,
                isParticleSystemAsset: false,
                isTextAsset: false,
                isCameraAsset: false,
                isVillainAsset: false,
                verifyModel: false,
                modelRequired: false,
                verifySurface: false,
                surfaceRequired: false,
                verifyAnimList: false,
                animListRequired: false,
                hasConditionalRootSkipProperties: false,
                properties: Array.Empty<PropertyVerificationStep>());
        }

        bool isHasModel = typeof(EvilHop.Assets.IHasModel).IsAssignableFrom(instanceType);
        bool isHasSurface = typeof(EvilHop.Assets.IHasSurface).IsAssignableFrom(instanceType);
        bool isHasAnimList = typeof(EvilHop.Assets.IHasAnimList).IsAssignableFrom(instanceType);

        EventValidationKind eventKind = EventValidationKind.None;
        bool isAnimationAsset = false;
        bool isParticleSystemAsset = false;
        bool isTextAsset = false;
        bool isCameraAsset = false;
        bool isVillainAsset = false;
        bool verifyModel = false;
        bool modelRequired = false;
        bool verifySurface = false;
        bool surfaceRequired = false;
        bool verifyAnimList = false;
        bool animListRequired = false;

        if (viewType == null)
        {
            if (typeof(EvilHop.Assets.Link).IsAssignableFrom(instanceType))
                eventKind = EventValidationKind.EvilHopLink;
            else if (typeof(EvilHop.Assets.ScriptAsset.ScriptEvent).IsAssignableFrom(instanceType))
                eventKind = EventValidationKind.ScriptEvent;
            else if (typeof(EvilHop.Assets.ProgressScriptAsset.ProgressEvent).IsAssignableFrom(instanceType))
                eventKind = EventValidationKind.ProgressEvent;

            isAnimationAsset = typeof(EvilHop.Assets.AnimationAsset).IsAssignableFrom(instanceType);
            isParticleSystemAsset = typeof(EvilHop.Assets.ParticleSystemAsset).IsAssignableFrom(instanceType);
            isTextAsset = typeof(EvilHop.Assets.TextAsset).IsAssignableFrom(instanceType);
            isCameraAsset = typeof(EvilHop.Assets.CameraAsset).IsAssignableFrom(instanceType);
            isVillainAsset = typeof(EvilHop.Assets.VillainAsset).IsAssignableFrom(instanceType);

            if (isHasModel)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags modelFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(instanceType, typeof(EvilHop.Assets.IHasModel), nameof(EvilHop.Assets.IHasModel.ModelId));
                if (!modelFlags.IgnoreVerification)
                {
                    verifyModel = true;
                    modelRequired = modelFlags.IsValidReferenceRequired;
                }
            }

            if (isHasSurface)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags surfaceFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(instanceType, typeof(EvilHop.Assets.IHasSurface), nameof(EvilHop.Assets.IHasSurface.SurfaceId));
                if (!surfaceFlags.IgnoreVerification)
                {
                    verifySurface = true;
                    surfaceRequired = surfaceFlags.IsValidReferenceRequired;
                }
            }

            if (isHasAnimList)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags animListFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(instanceType, typeof(EvilHop.Assets.IHasAnimList), nameof(EvilHop.Assets.IHasAnimList.AnimListId));
                if (!animListFlags.IgnoreVerification)
                {
                    verifyAnimList = true;
                    animListRequired = animListFlags.IsValidReferenceRequired;
                }
            }
        }

        bool isEvilAsset = typeof(EvilHop.Assets.Asset).IsAssignableFrom(instanceType);
        bool isPhysicalAsset = typeof(EvilHop.Assets.Physical.IAsset).IsAssignableFrom(instanceType);
        bool isCutsceneHeader = typeof(EvilHop.Assets.Physical.ICutsceneHeader).IsAssignableFrom(instanceType);
        bool isShrapnelAsset = typeof(EvilHop.Assets.Physical.IShrapnelAsset).IsAssignableFrom(instanceType);
        bool isRingControl = typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset).IsAssignableFrom(instanceType)
            || viewType == typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset);

        Archives.EvilHopReferenceTraversal.PropertyPlan[] rawPlans =
            Archives.EvilHopReferenceTraversal.GetPropertyPlansForView(viewType ?? instanceType);

        var steps = new List<PropertyVerificationStep>(rawPlans.Length);
        bool hasConditionalRootSkip = false;

        for (int i = 0; i < rawPlans.Length; i++)
        {
            ref readonly Archives.EvilHopReferenceTraversal.PropertyPlan plan = ref rawPlans[i];

            if (ShouldSkipForInstanceType(plan.SkipFlags, isEvilAsset, isPhysicalAsset, isCutsceneHeader, isShrapnelAsset))
                continue;

            PropertyInfo prop = plan.Property;
            AssetMetadataRegistry.ResolvedEffectiveReferenceFlags flags =
                AssetReferenceMetadataResolver.ResolveEffectiveFlags(instanceType, viewType, prop);
            if (flags.IgnoreVerification)
                continue;

            bool isRootInterfaceDuplicate = (plan.IsModelIdProperty && isHasModel)
                || (plan.IsSurfaceIdProperty && isHasSurface)
                || (plan.IsAnimListIdProperty && isHasAnimList);

            if (isRootInterfaceDuplicate && viewType == null)
                continue;

            if (isRootInterfaceDuplicate)
                hasConditionalRootSkip = true;

            Type propType = plan.PropertyType;
            Type unwrappedType = plan.UnwrappedPropertyType;
            bool required = flags.IsValidReferenceRequired;

            if (plan.IsLegacyAssetID)
            {
                bool isNullable = propType != unwrappedType;
                steps.Add(new PropertyVerificationStep(
                    plan.Name,
                    isNullable ? PropertyStepKind.NullableUInt32Reference : PropertyStepKind.UInt32Reference,
                    required,
                    requireFirstOnly: false,
                    skipWhenRootVisited: isRootInterfaceDuplicate,
                    canBeDefaultImmutableArray: false,
                    nestedViewType: null,
                    accessor: isNullable ? GetOrCompileNullableUInt32Getter(prop) : GetOrCompileUInt32Getter(prop)));
                continue;
            }

            if (plan.IsAssetId)
            {
                bool isNullable = propType != unwrappedType;
                steps.Add(new PropertyVerificationStep(
                    plan.Name,
                    isNullable ? PropertyStepKind.NullableUInt32Reference : PropertyStepKind.UInt32Reference,
                    required,
                    requireFirstOnly: false,
                    skipWhenRootVisited: isRootInterfaceDuplicate,
                    canBeDefaultImmutableArray: false,
                    nestedViewType: null,
                    accessor: isNullable ? GetOrCompileNullableUInt32Getter(prop) : GetOrCompileUInt32Getter(prop)));
                continue;
            }

            if (plan.IsUInt32)
            {
                if (flags.IsAssetReference)
                {
                    bool isNullable = propType != unwrappedType;
                    steps.Add(new PropertyVerificationStep(
                        plan.Name,
                        isNullable ? PropertyStepKind.NullableUInt32Reference : PropertyStepKind.UInt32Reference,
                        required,
                        requireFirstOnly: false,
                        skipWhenRootVisited: isRootInterfaceDuplicate,
                        canBeDefaultImmutableArray: false,
                        nestedViewType: null,
                        accessor: isNullable ? GetOrCompileNullableUInt32Getter(prop) : GetOrCompileUInt32Getter(prop)));
                }
                continue;
            }

            if (plan.IsGenericAssetDataContainer)
            {
                steps.Add(new PropertyVerificationStep(
                    plan.Name,
                    PropertyStepKind.GenericAssetDataContainer,
                    required,
                    requireFirstOnly: false,
                    skipWhenRootVisited: isRootInterfaceDuplicate,
                    canBeDefaultImmutableArray: false,
                    nestedViewType: null,
                    accessor: GetOrCompileGadcGetter(prop)));
                continue;
            }

            if (plan.IsString)
                continue;

            if (TryGetEnumerableElementType(propType, out Type elementType))
            {
                Type unwrappedElementType = Nullable.GetUnderlyingType(elementType) ?? elementType;
                if (unwrappedElementType == typeof(AssetID))
                {
                    // Preserve exact behavior: IEnumerable<AssetID?> did not match `raw is IEnumerable<AssetID>`.
                    if (elementType != typeof(AssetID))
                        continue;

                    if (propType == typeof(AssetID[]))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.LegacyAssetIDArray, required, false, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<AssetID[]>(prop)));
                    }
                    else if (propType == typeof(List<AssetID>))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.LegacyAssetIDList, required, false, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<List<AssetID>>(prop)));
                    }
                    else if (propType == typeof(ImmutableArray<AssetID>))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.LegacyAssetIDImmutableArray, required, false, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<ImmutableArray<AssetID>>(prop)));
                    }
                    else
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.LegacyAssetIDEnumerable, required, false, isRootInterfaceDuplicate,
                            canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                            nestedViewType: null,
                            accessor: GetOrCompileObjectGetter(prop)));
                    }
                    continue;
                }

                if (unwrappedElementType == typeof(AssetId))
                {
                    if (elementType != typeof(AssetId))
                        continue;

                    bool requireFirstOnly = plan.IsRingControlSoundsName && isRingControl;

                    if (propType == typeof(ImmutableArray<AssetId>))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.EvilHopAssetIdImmutableArray, required, requireFirstOnly, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<ImmutableArray<AssetId>>(prop)));
                    }
                    else if (propType == typeof(AssetId[]))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.EvilHopAssetIdArray, required, requireFirstOnly, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<AssetId[]>(prop)));
                    }
                    else if (propType == typeof(List<AssetId>))
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.EvilHopAssetIdList, required, requireFirstOnly, isRootInterfaceDuplicate, false, null,
                            GetOrCompileTypedGetter<List<AssetId>>(prop)));
                    }
                    else
                    {
                        steps.Add(new PropertyVerificationStep(
                            plan.Name, PropertyStepKind.EvilHopAssetIdEnumerable, required, requireFirstOnly, isRootInterfaceDuplicate,
                            canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                            nestedViewType: null,
                            accessor: GetOrCompileObjectGetter(prop)));
                    }
                    continue;
                }

                if (unwrappedElementType != typeof(object) && IsPrimitiveOrIgnoredType(unwrappedElementType))
                    continue;

                // Value types (structs) are sealed; if the struct element type is a pure no-op, skip the collection.
                if (unwrappedElementType.IsValueType && IsNoOpValueType(unwrappedElementType, snapshot))
                    continue;

                EnumerablePropertyVerifier typedVerifier = TryGetOrCompileTypedEnumerableVerifier(prop, propType, elementType);
                if (typedVerifier != null)
                {
                    steps.Add(new PropertyVerificationStep(
                        plan.Name, PropertyStepKind.TypedEnumerableHandler, required, false, isRootInterfaceDuplicate, false, null,
                        typedVerifier));
                }
                else
                {
                    steps.Add(new PropertyVerificationStep(
                        plan.Name, PropertyStepKind.GeneralEnumerable, required, false, isRootInterfaceDuplicate,
                        canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                        nestedViewType: null,
                        accessor: GetOrCompileObjectGetter(prop)));
                }
                continue;
            }

            if (plan.IsEnumerable)
            {
                steps.Add(new PropertyVerificationStep(
                    plan.Name, PropertyStepKind.GeneralEnumerable, required, false, isRootInterfaceDuplicate,
                    canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                    nestedViewType: null,
                    accessor: GetOrCompileObjectGetter(prop)));
                continue;
            }

            if (IsPrimitiveOrIgnoredType(unwrappedType))
                continue;

            // Sealed value types (like EvilHop.Primitives.Rgba) with no verifiable properties are pure no-ops;
            // skipping them avoids boxing on every asset visit.
            if (unwrappedType.IsValueType && plan.NestedViewType == null && IsNoOpValueType(unwrappedType, snapshot))
                continue;

            steps.Add(new PropertyVerificationStep(
                plan.Name,
                PropertyStepKind.NestedObject,
                required,
                requireFirstOnly: false,
                skipWhenRootVisited: isRootInterfaceDuplicate,
                canBeDefaultImmutableArray: false,
                nestedViewType: plan.NestedViewType,
                accessor: GetOrCompileObjectGetter(prop)));
        }

        return new TypeVerificationPlan(
            isIgnoredType: false,
            isValueType: instanceType.IsValueType,
            eventValidationKind: eventKind,
            isAnimationAsset: isAnimationAsset,
            isParticleSystemAsset: isParticleSystemAsset,
            isTextAsset: isTextAsset,
            isCameraAsset: isCameraAsset,
            isVillainAsset: isVillainAsset,
            verifyModel: verifyModel,
            modelRequired: modelRequired,
            verifySurface: verifySurface,
            surfaceRequired: surfaceRequired,
            verifyAnimList: verifyAnimList,
            animListRequired: animListRequired,
            hasConditionalRootSkipProperties: hasConditionalRootSkip,
            properties: steps.Count == 0 ? Array.Empty<PropertyVerificationStep>() : steps.ToArray());
    }

    private static bool IsNoOpValueType(Type valueType, PlanCacheSnapshot snapshot)
    {
        if (IsPrimitiveOrIgnoredType(valueType))
            return true;

        TypeVerificationPlan plan = snapshot.Plans.GetOrAdd(
            (valueType, null),
            static (key, snap) => BuildTypePlan(key.InstanceType, key.ViewType, snap),
            snapshot);
        return plan.IsNoOp;
    }

    private static bool ShouldSkipForInstanceType(
        Archives.EvilHopReferenceTraversal.PropertySkipFlags flags,
        bool isEvilAsset,
        bool isPhysicalAsset,
        bool isCutsceneHeader,
        bool isShrapnelAsset)
    {
        if (flags == Archives.EvilHopReferenceTraversal.PropertySkipFlags.None)
            return false;

        if ((flags & Archives.EvilHopReferenceTraversal.PropertySkipFlags.SkipIfEvilAsset) != 0 && isEvilAsset)
            return true;
        if ((flags & Archives.EvilHopReferenceTraversal.PropertySkipFlags.SkipIfPhysicalAsset) != 0 && isPhysicalAsset)
            return true;
        if ((flags & Archives.EvilHopReferenceTraversal.PropertySkipFlags.SkipIfCutsceneHeader) != 0 && isCutsceneHeader)
            return true;
        if ((flags & Archives.EvilHopReferenceTraversal.PropertySkipFlags.SkipIfShrapnelAsset) != 0 && isShrapnelAsset)
            return true;

        return false;
    }

    private static Func<object, uint> GetOrCompileUInt32Getter(PropertyInfo prop) =>
        UInt32GetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);

            Expression uintExpr;
            if (p.PropertyType == typeof(uint))
                uintExpr = propAccess;
            else if (p.PropertyType == typeof(AssetID))
                uintExpr = Expression.Convert(propAccess, typeof(uint));
            else if (p.PropertyType == typeof(AssetId))
                uintExpr = Expression.Property(propAccess, nameof(AssetId.Value));
            else
                throw new InvalidOperationException($"Unsupported non-nullable UInt32 reference property type: {p.PropertyType}");

            return Expression.Lambda<Func<object, uint>>(uintExpr, instanceParam).Compile();
        });

    private static Func<object, uint?> GetOrCompileNullableUInt32Getter(PropertyInfo prop) =>
        NullableUInt32GetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);

            Expression body;
            if (p.PropertyType == typeof(uint?))
            {
                body = propAccess;
            }
            else if (p.PropertyType == typeof(AssetID?))
            {
                body = Expression.Convert(propAccess, typeof(uint?));
            }
            else if (p.PropertyType == typeof(AssetId?))
            {
                ParameterExpression temp = Expression.Variable(typeof(AssetId?), "v");
                Expression assign = Expression.Assign(temp, propAccess);
                Expression hasValue = Expression.Property(temp, nameof(Nullable<AssetId>.HasValue));
                Expression value = Expression.Property(Expression.Property(temp, nameof(Nullable<AssetId>.Value)), nameof(AssetId.Value));
                Expression condition = Expression.Condition(
                    hasValue,
                    Expression.Convert(value, typeof(uint?)),
                    Expression.Constant(null, typeof(uint?)));
                body = Expression.Block(new[] { temp }, assign, condition);
            }
            else
            {
                throw new InvalidOperationException($"Unsupported nullable UInt32 reference property type: {p.PropertyType}");
            }

            return Expression.Lambda<Func<object, uint?>>(body, instanceParam).Compile();
        });

    private static Func<object, GenericAssetDataContainer> GetOrCompileGadcGetter(PropertyInfo prop) =>
        GadcGetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);
            Expression converted = p.PropertyType == typeof(GenericAssetDataContainer)
                ? propAccess
                : Expression.Convert(propAccess, typeof(GenericAssetDataContainer));
            return Expression.Lambda<Func<object, GenericAssetDataContainer>>(converted, instanceParam).Compile();
        });

    private static Func<object, object> GetOrCompileObjectGetter(PropertyInfo prop) =>
        ObjectGetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);
            Expression converted = p.PropertyType == typeof(object)
                ? propAccess
                : Expression.Convert(propAccess, typeof(object));
            return Expression.Lambda<Func<object, object>>(converted, instanceParam).Compile();
        });

    private static Func<object, T> GetOrCompileTypedGetter<T>(PropertyInfo prop) =>
        (Func<object, T>)TypedCollectionGetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);
            Expression converted = p.PropertyType == typeof(T)
                ? propAccess
                : Expression.Convert(propAccess, typeof(T));
            return Expression.Lambda<Func<object, T>>(converted, instanceParam).Compile();
        });

    private static EnumerablePropertyVerifier TryGetOrCompileTypedEnumerableVerifier(
        PropertyInfo prop,
        Type propType,
        Type elementType)
    {
        if (propType.IsGenericType)
        {
            Type genericDef = propType.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>))
            {
                return TypedEnumerableVerifierCache.GetOrAdd(prop, p =>
                    (EnumerablePropertyVerifier)VerifyImmutableArrayMethod.MakeGenericMethod(elementType).Invoke(null, new object[] { p })!);
            }

            if (genericDef == typeof(List<>))
            {
                return TypedEnumerableVerifierCache.GetOrAdd(prop, p =>
                    (EnumerablePropertyVerifier)VerifyListMethod.MakeGenericMethod(elementType).Invoke(null, new object[] { p })!);
            }
        }

        if (propType.IsArray && propType.GetArrayRank() == 1)
        {
            return TypedEnumerableVerifierCache.GetOrAdd(prop, p =>
                (EnumerablePropertyVerifier)VerifyArrayMethod.MakeGenericMethod(elementType).Invoke(null, new object[] { p })!);
        }

        return null;
    }

    private static EnumerablePropertyVerifier CreateImmutableArrayVerifier<T>(PropertyInfo prop)
    {
        Func<object, ImmutableArray<T>> getter = GetOrCompileTypedGetter<ImmutableArray<T>>(prop);
        return (service, instance, propName, required, result, visited) =>
        {
            ImmutableArray<T> array = getter(instance);
            if (array.IsDefault)
                return;

            for (int i = 0; i < array.Length; i++)
                service.VerifyEnumerableItem(array[i], propName, required, result, visited);
        };
    }

    private static EnumerablePropertyVerifier CreateListVerifier<T>(PropertyInfo prop)
    {
        Func<object, List<T>> getter = GetOrCompileTypedGetter<List<T>>(prop);
        return (service, instance, propName, required, result, visited) =>
        {
            List<T> list = getter(instance);
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
                service.VerifyEnumerableItem(list[i], propName, required, result, visited);
        };
    }

    private static EnumerablePropertyVerifier CreateArrayVerifier<T>(PropertyInfo prop)
    {
        Func<object, T[]> getter = GetOrCompileTypedGetter<T[]>(prop);
        return (service, instance, propName, required, result, visited) =>
        {
            T[] array = getter(instance);
            if (array == null)
                return;

            for (int i = 0; i < array.Length; i++)
                service.VerifyEnumerableItem(array[i], propName, required, result, visited);
        };
    }

    private static bool TryGetEnumerableElementType(Type type, out Type elementType)
    {
        if (type == null)
        {
            elementType = null;
            return false;
        }

        elementType = EnumerableElementTypeCache.GetOrAdd(type, ComputeEnumerableElementType);
        return elementType != null;
    }

    private static Type ComputeEnumerableElementType(Type type)
    {
        if (type.IsArray)
            return type.GetElementType();

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            return type.GenericTypeArguments[0];

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                return iface.GenericTypeArguments[0];
        }

        return null;
    }

    internal static bool IsPrimitiveOrIgnoredType(Type type)
    {
        if (type == null)
            return true;

        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid)
            || type == typeof(AssetSingle) || type == typeof(AssetByte))
            return true;

        if (typeof(Delegate).IsAssignableFrom(type) || typeof(MemberInfo).IsAssignableFrom(type) || typeof(Stream).IsAssignableFrom(type))
            return true;

        string ns = type.Namespace;
        if (ns != null && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)
            || ns == "SharpDX" || ns.StartsWith("SharpDX.", StringComparison.Ordinal)))
            return true;

        return false;
    }
}
