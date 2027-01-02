using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class CollectionEditorHelpersAndValidationTests
{
    [Fact]
    public void TryValidateImmutableArrayCommit_ZeroWritesAndZeroDynamicTypeDescriptorNotifications_OnValidAndInvalidInputs()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Real EvilHop fixed-length property wrapped in DynamicTypeDescriptor (TaskBoxDynamicAsset.Stages)
        var taskBox = new TaskBoxDynamicAsset
        {
            Stages = ImmutableArray.Create(
                new AssetId(1), new AssetId(2), new AssetId(3),
                new AssetId(4), new AssetId(5), new AssetId(6))
        };
        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(taskBox);
        PropertyDescriptor stagesProp = descriptor.Properties[nameof(TaskBoxDynamicAsset.Stages)];
        Assert.NotNull(stagesProp);
        var dynamicProp = Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(stagesProp);

        int descriptorNotifications = 0;
        int propertyNotifications = 0;
        descriptor.PropertyChanged += (_, _) => descriptorNotifications++;
        dynamicProp.PropertyChanged += (_, _) => propertyNotifications++;

        var context = new SimpleContext(descriptor, stagesProp);
        var options = stagesProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] as AssetPropertyCollectionOptionsAttribute;
        Assert.NotNull(options);

        // Invalid length change (6 -> 2)
        bool invalidResult = CollectionCommitCoordinator.TryValidateImmutableArrayCommit(
            context,
            options,
            taskBox.Stages,
            ImmutableArray.Create(new AssetId(10), new AssetId(20)),
            out string invalidError);

        Assert.False(invalidResult);
        Assert.Contains("fixed at 6", invalidError);
        Assert.Equal(0, descriptorNotifications);
        Assert.Equal(0, propertyNotifications);
        Assert.Equal(6, taskBox.Stages.Length);

        // Valid same-length edit (6 -> 6)
        bool validResult = CollectionCommitCoordinator.TryValidateImmutableArrayCommit(
            context,
            options,
            taskBox.Stages,
            ImmutableArray.Create(
                new AssetId(11), new AssetId(12), new AssetId(13),
                new AssetId(14), new AssetId(15), new AssetId(16)),
            out string validError);

        Assert.True(validResult);
        Assert.Null(validError);
        Assert.Equal(0, descriptorNotifications);
        Assert.Equal(0, propertyNotifications);
        Assert.Equal(new AssetId(1), taskBox.Stages[0]);

        // 2. Resizable ImmutableArray<int> wrapped in DynamicTypeDescriptor -> zero setter calls and zero notifications
        var holder = new CountingImmutableHolder { Values = ImmutableArray.Create(1, 2) };
        holder.SetterCallCount = 0;
        DynamicTypeDescriptor holderDescriptor = DynamicTypeDescriptor.Create(holder);
        PropertyDescriptor holderProp = holderDescriptor.Properties[nameof(CountingImmutableHolder.Values)];
        Assert.NotNull(holderProp);
        var holderDynamicProp = Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(holderProp);

        int holderDescriptorEvents = 0;
        int holderPropertyEvents = 0;
        holderDescriptor.PropertyChanged += (_, _) => holderDescriptorEvents++;
        holderDynamicProp.PropertyChanged += (_, _) => holderPropertyEvents++;

        bool resizeValid = CollectionCommitCoordinator.TryValidateImmutableArrayCommit(
            new SimpleContext(holderDescriptor, holderProp),
            options: null,
            holder.Values,
            ImmutableArray.Create(1, 2, 3, 4),
            out string resizeError);

        Assert.True(resizeValid);
        Assert.Null(resizeError);
        Assert.Equal(0, holder.SetterCallCount);
        Assert.Equal(0, holderDescriptorEvents);
        Assert.Equal(0, holderPropertyEvents);
    }

    [Fact]
    public void CollectionCommitCoordinator_MultiTargetCommit_RollsBackOnArgumentExceptionAndSurfacesRollbackFailure()
    {
        // 1. Clean rollback when second target throws ArgumentException during commit
        var target1 = new FlexibleOrStrictHolder(requiredLength: null) { Values = ImmutableArray.Create(1, 2) };
        var target2 = new FlexibleOrStrictHolder(requiredLength: 2) { Values = ImmutableArray.Create(3, 4) };
        PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(FlexibleOrStrictHolder))[nameof(FlexibleOrStrictHolder.Values)];
        var context = new SimpleContext(new object[] { target1, target2 }, prop);

        bool committed = CollectionCommitCoordinator.TryCommitMultiTargetImmutableOrArray(
            context,
            [target1, target2],
            options: null,
            candidateValue: ImmutableArray.Create(10, 20, 30),
            out int updatedCount,
            out string errorMessage);

        Assert.False(committed);
        Assert.Equal(0, updatedCount);
        Assert.Contains("exactly 2", errorMessage);
        Assert.Equal([1, 2], target1.Values.ToArray());
        Assert.Equal([3, 4], target2.Values.ToArray());

        // 2. Rollback failure is surfaced in errorMessage instead of silently swallowed
        var failingRollbackTarget = new FailingRollbackHolder { Values = ImmutableArray.Create(1, 2) };
        var strictRejector = new FailingRollbackHolder(rejectResize: true) { Values = ImmutableArray.Create(3, 4) };
        failingRollbackTarget.ArmThrowOnRollback();

        PropertyDescriptor rbProp = TypeDescriptor.GetProperties(typeof(FailingRollbackHolder))[nameof(FailingRollbackHolder.Values)];
        var rbContext = new SimpleContext(new object[] { failingRollbackTarget, strictRejector }, rbProp);

        bool rbCommitted = CollectionCommitCoordinator.TryCommitMultiTargetImmutableOrArray(
            rbContext,
            [failingRollbackTarget, strictRejector],
            options: null,
            candidateValue: ImmutableArray.Create(7, 8, 9),
            out int rbUpdatedCount,
            out string rbError);

        Assert.False(rbCommitted);
        Assert.Equal(0, rbUpdatedCount);
        Assert.Contains("Rejected resize", rbError);
        Assert.Contains("rollback failed for 1 target(s)", rbError);
        Assert.Contains("Simulated rollback failure", rbError);
    }

    [Fact]
    public void ICollectionEditorErrorReporter_RoutesValidationAndCommitErrorsEvenWhenEditorServiceIsRegistered()
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        // 1. Single-target validation failure routes to ICollectionEditorErrorReporter
        var taskBox = new TaskBoxDynamicAsset
        {
            Stages = ImmutableArray.Create(
                new AssetId(1), new AssetId(2), new AssetId(3),
                new AssetId(4), new AssetId(5), new AssetId(6))
        };
        DynamicTypeDescriptor dtd = DynamicTypeDescriptor.Create(taskBox);
        PropertyDescriptor stagesProp = dtd.Properties[nameof(TaskBoxDynamicAsset.Stages)];
        var singleContext = new SimpleContext(dtd, stagesProp);

        var reporter = new RecordingErrorReporter();
        var invalidSingleProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[] { new AssetIdWrapper(0x1234u) }))
            .Register<ICollectionEditorErrorReporter>(reporter);

        object singleResult = editor.EditValue(singleContext, invalidSingleProvider, taskBox.Stages);
        Assert.Equal(taskBox.Stages, singleResult);
        string singleMessage = Assert.Single(reporter.Messages);
        Assert.Contains("Unable to update collection:", singleMessage);
        Assert.Contains("fixed at 6", singleMessage);

        // 2. Valid edit does not invoke reporter
        reporter.Messages.Clear();
        var validSingleProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, items, _) => items))
            .Register<ICollectionEditorErrorReporter>(reporter);

        editor.EditValue(singleContext, validSingleProvider, taskBox.Stages);
        Assert.Empty(reporter.Messages);

        // 3. Multi-target commit-time ArgumentException routes to ICollectionEditorErrorReporter
        var target1 = new FlexibleOrStrictHolder(requiredLength: null) { Values = ImmutableArray.Create(1, 2) };
        var target2 = new FlexibleOrStrictHolder(requiredLength: 2) { Values = ImmutableArray.Create(3, 4) };
        PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(FlexibleOrStrictHolder))[nameof(FlexibleOrStrictHolder.Values)];
        var multiContext = new SimpleContext(new object[] { target1, target2 }, prop);

        var multiProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) =>
                new[] { new PrimitiveValueWrapper<int>(9), new PrimitiveValueWrapper<int>(8), new PrimitiveValueWrapper<int>(7) }))
            .Register<ICollectionEditorErrorReporter>(reporter);

        object multiResult = editor.EditValue(multiContext, multiProvider, target1.Values);
        Assert.Equal(target1.Values, multiResult);
        string multiMessage = Assert.Single(reporter.Messages);
        Assert.Contains("Unable to update collection:", multiMessage);
        Assert.Contains("exactly 2", multiMessage);
        Assert.Equal([1, 2], target1.Values.ToArray());
    }

    [Fact]
    public void ExtractedHelpers_ContextResolverReflectionAndWrapperAdapter_BehaveConsistently()
    {
        // CollectionEditorContextResolver
        var linkCtx = new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0u, IsBigEndian: true, Platform: Platform.GameCube);
        var provider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(new TestLinkContextProvider(linkCtx));

        Assert.Equal(GameVersion.BFBB, CollectionEditorContextResolver.ResolveGameVersion(new object(), provider));
        Assert.Equal(Endianness.Big, CollectionEditorContextResolver.ResolveEndianness(new object(), provider));
        Assert.Equal(Platform.GameCube, CollectionEditorContextResolver.ResolvePlatform(new object(), provider));
        Assert.Equal(default(GameVersion), CollectionEditorContextResolver.ResolveGameVersion(null));
        Assert.Equal(Endianness.Little, CollectionEditorContextResolver.ResolveEndianness(null));
        Assert.Null(CollectionEditorContextResolver.ResolvePlatform(null));

        // CollectionTypeReflectionHelper
        Assert.True(CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(typeof(ImmutableArray<float>), out Type floatElem));
        Assert.Equal(typeof(float), floatElem);
        Assert.False(CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(typeof(float[]), out _));

        Assert.True(CollectionTypeReflectionHelper.TryGetGenericListElementType(typeof(List<string>), out Type strElem));
        Assert.Equal(typeof(string), strElem);

        var imm = ImmutableArray.Create(10, 20, 30);
        Array copied = CollectionTypeReflectionHelper.CopyToTypedArray(imm, typeof(int));
        Assert.Equal([10, 20, 30], Assert.IsType<int[]>(copied));
        Assert.Equal(3, CollectionTypeReflectionHelper.GetImmutableArrayLengthGetter(typeof(int))(imm));
        Assert.Equal(-1, CollectionTypeReflectionHelper.GetImmutableArrayLengthGetter(typeof(int))(default(ImmutableArray<int>)));

        object rebuilt = CollectionTypeReflectionHelper.CreateImmutableArray(typeof(int), new[] { 4, 5 });
        Assert.Equal([4, 5], Assert.IsType<ImmutableArray<int>>(rebuilt).ToArray());

        // CollectionElementWrapperAdapter
        Assert.True(CollectionElementWrapperAdapter.IsPrimitiveWrappedType(typeof(int)));
        Assert.True(CollectionElementWrapperAdapter.IsPrimitiveWrappedType(typeof(decimal)));
        Assert.True(CollectionElementWrapperAdapter.IsPrimitiveWrappedType(typeof(GameVersion)));
        Assert.False(CollectionElementWrapperAdapter.IsPrimitiveWrappedType(typeof(string)));

        var vectors = new[] { new Vector3(1, 2, 3) };
        var wrappedVectors = Assert.IsType<Vector3Wrapper[]>(CollectionElementWrapperAdapter.WrapForEditing(vectors));
        wrappedVectors[0].X = 9f;
        object appliedVectors = CollectionElementWrapperAdapter.ApplyEditedResult(wrappedVectors, typeof(Vector3), vectors, typeof(Vector3[]), out bool mutated);
        Assert.False(mutated);
        Assert.Equal(new Vector3(9, 2, 3), Assert.Single(Assert.IsType<Vector3[]>(appliedVectors)));
    }

    [Fact]
    public void EvilHopParticleCommandAdapter_EditParticleSystemCommands_HandlesCancelAndMultiTargetCommit()
    {
        var par1 = new ParticleSystemAsset { Id = new AssetId(0x50000001u) };
        var par2 = new ParticleSystemAsset { Id = new AssetId(0x50000002u) };
        var initialCmds = new ParticleCommand[] { new ParticleCommand_Age() };
        byte[] initialBytes = EvilHopParticleCommandAdapter.EncodeCommands(initialCmds, Endianness.Little);
        par1.Physical.CommandCount = 1;
        par1.Physical.CommandData = initialBytes;
        par2.Physical.CommandCount = 1;
        par2.Physical.CommandData = (byte[])initialBytes.Clone();

        var notifier = new CountingChangeNotifier();
        var provider = new DictionaryServiceProvider()
            .Register<IAssetPropertyChangeNotifier>(notifier);

        // Cancel returns original value without modifying targets
        object cancelResult = EvilHopParticleCommandAdapter.EditParticleSystemCommands(
            [par1.Physical, par2.Physical],
            new object[] { par1, par2 },
            provider,
            options: null,
            originalValue: initialBytes,
            openEditor: (_, _, _, _) => null);

        Assert.Same(initialBytes, cancelResult);
        Assert.Equal(0, notifier.Count);

        // Confirm updates both targets with cloned byte arrays and notifies once
        object confirmResult = EvilHopParticleCommandAdapter.EditParticleSystemCommands(
            [par1.Physical, par2.Physical],
            new object[] { par1, par2 },
            provider,
            options: null,
            originalValue: initialBytes,
            openEditor: (_, _, _, _) => new ParticleCommand[] { new ParticleCommand_Age(), new ParticleCommand_ApplyWind() });

        Assert.Same(initialBytes, confirmResult);
        Assert.Equal(1, notifier.Count);
        Assert.Equal((byte)2, par1.Physical.CommandCount);
        Assert.Equal((byte)2, par2.Physical.CommandCount);
        Assert.NotSame(par1.Physical.CommandData, par2.Physical.CommandData);
        Assert.Equal(par1.Physical.CommandData, par2.Physical.CommandData);
    }

    [Fact]
    public void EvilHopFixedLengthImmutableArrayProperties_AuditAllRegisteredWithFixedLengthOptions()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Assembly evilHopAssembly = typeof(EvilHop.Assets.Asset).Assembly;
        var missingRegistrations = new List<string>();

        foreach (Type type in evilHopAssembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            if (!type.IsPublic && !type.IsNestedPublic)
                continue;

            foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(prop.PropertyType, out Type elementType))
                    continue;

                if (!prop.CanWrite || prop.SetMethod == null || !prop.SetMethod.IsPublic)
                    continue;

                bool isFixedLength;
                if (type.IsInterface)
                {
                    // Check implementing concrete types for Physical.* interfaces
                    isFixedLength = IsInterfacePropertyFixedLength(evilHopAssembly, type, prop, elementType);
                }
                else if (type.IsAbstract)
                {
                    continue;
                }
                else
                {
                    object instance = TryCreateEvilHopInstance(type);
                    if (instance == null)
                        continue;

                    isFixedLength = IsSetterFixedLength(prop, instance, elementType);
                }

                if (!isFixedLength)
                    continue;

                PropertyDescriptor descriptor = TypeDescriptor.GetProperties(type)[prop.Name];
                var options = descriptor?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] as AssetPropertyCollectionOptionsAttribute;
                if (options == null || options.AllowAdd || options.AllowRemove)
                {
                    missingRegistrations.Add($"{type.FullName}.{prop.Name}");
                }
            }
        }

        Assert.Empty(missingRegistrations);
    }

    private static bool IsInterfacePropertyFixedLength(Assembly assembly, Type ifaceType, PropertyInfo ifaceProp, Type elementType)
    {
        foreach (Type candidate in assembly.GetTypes())
        {
            if (candidate.IsInterface || candidate.IsAbstract || !ifaceType.IsAssignableFrom(candidate))
                continue;

            object instance = TryCreateEvilHopInstance(candidate);
            if (instance != null)
                return IsSetterFixedLength(ifaceProp, instance, elementType);
        }

        return false;
    }

    private static object TryCreateEvilHopInstance(Type type)
    {
        if (type == typeof(RawParameter))
            return new RawParameter(new byte[4]);

        ConstructorInfo defaultCtor = type.GetConstructor(Type.EmptyTypes);
        if (defaultCtor != null)
            return defaultCtor.Invoke(null);

        if (type.IsValueType)
            return Activator.CreateInstance(type);

        return null;
    }

    private static bool IsSetterFixedLength(PropertyInfo prop, object instance, Type elementType)
    {
        object emptyImmutable = CollectionTypeReflectionHelper.CreateImmutableArray(elementType, Array.CreateInstance(elementType, 0));
        object oversizedImmutable = CollectionTypeReflectionHelper.CreateImmutableArray(elementType, Array.CreateInstance(elementType, 99));

        bool rejectsEmpty = TrySetExpectingArgumentException(prop, instance, emptyImmutable);
        bool rejectsOversized = TrySetExpectingArgumentException(prop, instance, oversizedImmutable);

        return rejectsEmpty && rejectsOversized;
    }

    private static bool TrySetExpectingArgumentException(PropertyInfo prop, object instance, object value)
    {
        try
        {
            prop.SetValue(instance, value);
            return false;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException)
        {
            return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private sealed class CountingImmutableHolder
    {
        private ImmutableArray<int> values = ImmutableArray<int>.Empty;
        public int SetterCallCount { get; set; }

        public ImmutableArray<int> Values
        {
            get => values;
            set
            {
                SetterCallCount++;
                values = value;
            }
        }
    }

    private sealed class FlexibleOrStrictHolder(int? requiredLength)
    {
        private ImmutableArray<int> values = ImmutableArray<int>.Empty;

        public ImmutableArray<int> Values
        {
            get => values;
            set
            {
                if (requiredLength.HasValue && value.Length != requiredLength.Value)
                    throw new ArgumentException($"Values must contain exactly {requiredLength.Value} elements.", nameof(value));
                values = value;
            }
        }
    }

    private sealed class FailingRollbackHolder(bool rejectResize = false)
    {
        private ImmutableArray<int> values = ImmutableArray<int>.Empty;
        private int writesSinceArmed;
        private bool throwOnRollback;

        public void ArmThrowOnRollback()
        {
            writesSinceArmed = 0;
            throwOnRollback = true;
        }

        public ImmutableArray<int> Values
        {
            get => values;
            set
            {
                if (rejectResize && values.Length > 0 && value.Length != values.Length)
                    throw new ArgumentException("Rejected resize.", nameof(value));

                if (throwOnRollback && writesSinceArmed >= 1)
                    throw new InvalidOperationException("Simulated rollback failure.");

                if (throwOnRollback)
                    writesSinceArmed++;
                values = value;
            }
        }
    }

    [Fact]
    public void EvilHopParticleCommandAdapter_CreateEntry_AndCollectionEditorFactory_CreateSupportedCommands()
    {
        var supportedTypes = Enum.GetValues<ParticleCommandType>();

        Assert.NotEmpty(supportedTypes);

        foreach (var commandType in supportedTypes)
        {
            ParticleCommand direct = EvilHopParticleCommandAdapter.CreateEntry(commandType, GameVersion.Incredibles);
            Assert.NotNull(direct);
            Assert.Equal(commandType, direct.CommandType);

            Func<object> factory = CollectionEditorCoordinator.CreateItemFactory(
                typeof(ParticleCommand),
                GameVersion.BFBB,
                enumChooser: (enumType, values) =>
                {
                    Assert.Equal(typeof(ParticleCommandType), enumType);
                    Assert.NotNull(values);
                    return ((object)commandType, true);
                });

            var viaFactory = Assert.IsAssignableFrom<ParticleCommand>(factory());
            Assert.Equal(commandType, viaFactory.CommandType);
        }

        // Cancelled chooser or null chooser returns null.
        Func<object> cancelledFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(ParticleCommand),
            GameVersion.BFBB,
            enumChooser: (_, _) => ((object)ParticleCommandType.Age, false));
        Assert.Null(cancelledFactory());

        Func<object> nullChooserFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(ParticleCommand),
            GameVersion.BFBB,
            enumChooser: null);
        Assert.Null(nullChooserFactory());

        // Unsupported command type throws InvalidOperationException.
        Assert.Throws<InvalidOperationException>((Action)(() =>
            EvilHopParticleCommandAdapter.CreateEntry((ParticleCommandType)(-1), GameVersion.BFBB)));
    }

    [Fact]
    public void EvilHopParticleCommandAdapter_EncodeAndDecodeCommands_RoundTripsAllCommandTypes()
    {
        var supportedTypes = Enum.GetValues<ParticleCommandType>();
        Assert.NotEmpty(supportedTypes);

        foreach (Endianness endianness in new[] { Endianness.Little, Endianness.Big })
        {
            foreach (ParticleCommandType commandType in supportedTypes)
            {
                const GameVersion game = GameVersion.Incredibles;
                ParticleCommand original = EvilHopParticleCommandAdapter.CreateEntry(commandType, game);
                byte[] encoded = EvilHopParticleCommandAdapter.EncodeCommands([original], endianness);
                Assert.NotEmpty(encoded);

                ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(encoded, commandCount: 1, game, endianness);
                ParticleCommand roundTripped = Assert.Single(decoded);
                Assert.Equal(original.GetType(), roundTripped.GetType());
                Assert.Equal(commandType, roundTripped.CommandType);

                byte[] reEncoded = EvilHopParticleCommandAdapter.EncodeCommands(decoded, endianness);
                Assert.Equal(encoded, reEncoded);
            }

            // DamagePlayer omits Granular for GameVersion.N100F (Scooby); verify consistent GameVersion round-trip.
            var scoobyDamage = Assert.IsType<ParticleCommand_DamagePlayer>(
                EvilHopParticleCommandAdapter.CreateEntry(ParticleCommandType.DamagePlayer, GameVersion.N100F));
            scoobyDamage.Damage = 7;
            byte[] scoobyEncoded = EvilHopParticleCommandAdapter.EncodeCommands([scoobyDamage], endianness);
            ParticleCommand[] scoobyDecoded = EvilHopParticleCommandAdapter.DecodeCommands(scoobyEncoded, commandCount: 1, GameVersion.N100F, endianness);
            var scoobyRoundTripped = Assert.IsType<ParticleCommand_DamagePlayer>(Assert.Single(scoobyDecoded));
            Assert.Equal(7, scoobyRoundTripped.Damage);
            Assert.Equal(scoobyEncoded, EvilHopParticleCommandAdapter.EncodeCommands(scoobyDecoded, endianness));

            // Empty input or zero command count returns an empty array.
            Assert.Empty(EvilHopParticleCommandAdapter.DecodeCommands(null, commandCount: 1, GameVersion.BFBB, endianness));
            Assert.Empty(EvilHopParticleCommandAdapter.DecodeCommands([], commandCount: 1, GameVersion.BFBB, endianness));
            Assert.Empty(EvilHopParticleCommandAdapter.DecodeCommands(scoobyEncoded, commandCount: 0, GameVersion.BFBB, endianness));

            // Unsupported command type throws InvalidOperationException.
            byte[] unsupportedBytes;
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                writer.Write(-1);
                writer.Write(0);
                unsupportedBytes = writer.ToArray();
            }

            Assert.Throws<InvalidOperationException>(() =>
                EvilHopParticleCommandAdapter.DecodeCommands(unsupportedBytes, commandCount: 1, GameVersion.BFBB, endianness));
        }
    }

    [Fact]
    public void EvilHopParticleCommandAdapter_DecodeCommands_PreservesPlayerCollisionAndTrailingCommand()
    {
        foreach (Endianness endianness in new[] { Endianness.Little, Endianness.Big })
        {
            var collision = new ParticleCommand_PlayerCollision
            {
                Enabled = true,
                Mode = 3,
                MinX = -1.25f,
                MinY = -2.5f,
                MinZ = -3.75f,
                MaxX = 4.125f,
                MaxY = 5.5f,
                MaxZ = 6.875f
            };
            var age = new ParticleCommand_Age
            {
                Enabled = true,
                Mode = 1,
                AgeRate = 2.75f
            };

            byte[] encoded = EvilHopParticleCommandAdapter.EncodeCommands([collision, age], endianness);
            ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(encoded, commandCount: 2, GameVersion.BFBB, endianness);

            Assert.Equal(2, decoded.Length);

            var decodedCollision = Assert.IsType<ParticleCommand_PlayerCollision>(decoded[0]);
            Assert.Equal(ParticleCommandType.PlayerCollision, decodedCollision.CommandType);
            Assert.True(decodedCollision.Enabled);
            Assert.Equal((byte)3, (byte)decodedCollision.Mode);
            Assert.Equal(-1.25f, (float)decodedCollision.MinX);
            Assert.Equal(-2.5f, (float)decodedCollision.MinY);
            Assert.Equal(-3.75f, (float)decodedCollision.MinZ);
            Assert.Equal(4.125f, (float)decodedCollision.MaxX);
            Assert.Equal(5.5f, (float)decodedCollision.MaxY);
            Assert.Equal(6.875f, (float)decodedCollision.MaxZ);

            var decodedAge = Assert.IsType<ParticleCommand_Age>(decoded[1]);
            Assert.Equal(ParticleCommandType.Age, decodedAge.CommandType);
            Assert.True(decodedAge.Enabled);
            Assert.Equal((byte)1, (byte)decodedAge.Mode);
            Assert.Equal(2.75f, (float)decodedAge.AgeRate);

            Assert.Equal(encoded, EvilHopParticleCommandAdapter.EncodeCommands(decoded, endianness));
        }
    }

    [Fact]
    public void EvilHopParticleCommandAdapter_EditParticleSystemCommands_PreservesPlayerCollisionAndTrailingCommands()
    {
        var par = new ParticleSystemAsset { Id = new AssetId(0x50000010u) };
        var collision = new ParticleCommand_PlayerCollision
        {
            MinX = -10.5f,
            MinY = -20.25f,
            MinZ = -30.125f,
            MaxX = 11.5f,
            MaxY = 22.25f,
            MaxZ = 33.125f
        };
        var age = new ParticleCommand_Age { AgeRate = 1.5f };

        byte[] initialBytes = EvilHopParticleCommandAdapter.EncodeCommands([collision, age], Endianness.Little);
        par.Physical.CommandCount = 2;
        par.Physical.CommandData = initialBytes;

        ParticleCommand[] editorInput = null;
        object result = EvilHopParticleCommandAdapter.EditParticleSystemCommands(
            [par.Physical],
            par,
            provider: null,
            options: null,
            originalValue: initialBytes,
            openEditor: (_, _, items, _) =>
            {
                editorInput = items.Cast<ParticleCommand>().ToArray();
                return editorInput;
            });

        Assert.NotNull(editorInput);
        Assert.Equal(2, editorInput.Length);

        var inputCollision = Assert.IsType<ParticleCommand_PlayerCollision>(editorInput[0]);
        Assert.Equal(-10.5f, (float)inputCollision.MinX);
        Assert.Equal(-20.25f, (float)inputCollision.MinY);
        Assert.Equal(-30.125f, (float)inputCollision.MinZ);
        Assert.Equal(11.5f, (float)inputCollision.MaxX);
        Assert.Equal(22.25f, (float)inputCollision.MaxY);
        Assert.Equal(33.125f, (float)inputCollision.MaxZ);

        var inputAge = Assert.IsType<ParticleCommand_Age>(editorInput[1]);
        Assert.Equal(1.5f, (float)inputAge.AgeRate);

        byte[] returnedBytes = Assert.IsType<byte[]>(result);
        Assert.Equal((byte)2, par.Physical.CommandCount);
        Assert.Equal(initialBytes, returnedBytes);
        Assert.Equal(initialBytes, par.Physical.CommandData);
    }

    private sealed class RecordingErrorReporter : ICollectionEditorErrorReporter
    {
        public List<string> Messages { get; } = new();
        public void ReportError(string message) => Messages.Add(message);
    }

    private sealed class CountingChangeNotifier : IAssetPropertyChangeNotifier
    {
        public int Count { get; private set; }
        public void NotifyPropertyChanged() => Count++;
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

    private sealed class TestLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) => context;
    }

    private sealed class FakeCollectionEditorService(Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> callback) : ICollectionEditorService
    {
        public Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options) =>
            callback(game, elementType, items, options);
    }
}
