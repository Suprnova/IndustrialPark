using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace IndustrialPark.ArchiveEditors
{
    internal static class CollectionEditorItemFactory
    {
        public static Func<object> CreateItemFactory(
            Type type,
            GameVersion game,
            Func<Type, IEnumerable, (object selected, bool ok)> enumChooser = null,
            Platform? platform = null,
            IEnumerable existingItems = null)
        {
            ArgumentNullException.ThrowIfNull(type);

            if (type == typeof(ParticleCommand))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(ParticleCommandType), Enum.GetValues(typeof(ParticleCommandType)));
                    return ok ? EvilHopParticleCommandAdapter.CreateEntry((ParticleCommandType)selected, game) : null;
                };
            }

            if (type == typeof(Shrapnel))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(IShrapnelType), AssetSHRP.GetValidShrpTypes(game));
                    return ok ? AssetSHRP.CreateEntry((IShrapnelType)selected, game) : null;
                };
            }

            if (type == typeof(ShrapnelAsset.Fragment))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(ShrapnelAsset.FragmentKind), GetValidEvilHopShrapnelKinds(game));
                    return ok ? CreateEvilHopShrapnelFragment((ShrapnelAsset.FragmentKind)selected) : null;
                };
            }

            if (type == typeof(UIMotionCommand))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(UIMotionCommand.Command), Enum.GetValues(typeof(UIMotionCommand.Command)));
                    return ok ? CreateEvilHopUIMotionCommand((UIMotionCommand.Command)selected) : null;
                };
            }

            if (type == typeof(SoundInfoAsset.SoundHeader))
            {
                Platform? resolvedPlatform = platform ?? InferSoundHeaderPlatform(existingItems);
                return () =>
                {
                    if (resolvedPlatform.HasValue && TryCreateEvilHopSoundHeader(resolvedPlatform.Value, out var header))
                        return header;

                    if (enumChooser == null)
                        return null;

                    Platform[] allowedPlatforms = [Platform.GameCube, Platform.Xbox, Platform.PlayStation2];
                    var (selected, ok) = enumChooser(typeof(Platform), allowedPlatforms);
                    return ok ? CreateEvilHopSoundHeader((Platform)selected) : null;
                };
            }

            return () => CreateDefaultItem(type, game);
        }

        public static Platform? InferSoundHeaderPlatform(IEnumerable existingItems)
        {
            if (existingItems == null)
                return null;

            foreach (object item in existingItems)
            {
                object unwrapped = CollectionEditorCoordinator.UnwrapItemIfNeeded(item);
                if (unwrapped is SoundInfoAsset.DspHeader)
                    return Platform.GameCube;
                if (unwrapped is SoundInfoAsset.WaveHeader)
                    return Platform.Xbox;
                if (unwrapped is SoundInfoAsset.VagHeader)
                    return Platform.PlayStation2;
            }

            return null;
        }

        public static SoundInfoAsset.SoundHeader CreateEvilHopSoundHeader(Platform platform) =>
            TryCreateEvilHopSoundHeader(platform, out var header)
                ? header
                : throw new ArgumentException($"Unsupported SoundHeader platform: {platform}", nameof(platform));

        private static bool TryCreateEvilHopSoundHeader(Platform platform, out SoundInfoAsset.SoundHeader header)
        {
            header = platform switch
            {
                Platform.GameCube => new SoundInfoAsset.DspHeader(),
                Platform.Xbox => new SoundInfoAsset.WaveHeader(),
                Platform.PlayStation2 => new SoundInfoAsset.VagHeader(),
                _ => null
            };
            return header != null;
        }

        public static List<ShrapnelAsset.FragmentKind> GetValidEvilHopShrapnelKinds(GameVersion game)
        {
            List<ShrapnelAsset.FragmentKind> result =
            [
                ShrapnelAsset.FragmentKind.Particle,
                ShrapnelAsset.FragmentKind.Projectile,
                ShrapnelAsset.FragmentKind.Lightning,
                ShrapnelAsset.FragmentKind.Sound,
            ];

            if (game >= GameVersion.Incredibles)
            {
                result.AddRange(
                [
                    ShrapnelAsset.FragmentKind.Shockwave,
                    ShrapnelAsset.FragmentKind.Explosion,
                    ShrapnelAsset.FragmentKind.Distortion,
                    ShrapnelAsset.FragmentKind.Fire,
                ]);
            }

            if (game >= GameVersion.ROTU)
            {
                result.AddRange(
                [
                    ShrapnelAsset.FragmentKind.Light,
                    ShrapnelAsset.FragmentKind.Smoke,
                    ShrapnelAsset.FragmentKind.Goo,
                ]);
            }

            return result;
        }

        public static ShrapnelAsset.Fragment CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind kind) =>
            new()
            {
                Kind = kind,
                Data = []
            };

        public static UIMotionCommand CreateEvilHopUIMotionCommand(UIMotionCommand.Command commandType) =>
            commandType switch
            {
                UIMotionCommand.Command.Move => new UIMotionCommand.Move(),
                UIMotionCommand.Command.Scale => new UIMotionCommand.Scale(),
                UIMotionCommand.Command.Rotate => new UIMotionCommand.Rotate(),
                UIMotionCommand.Command.Opacity => new UIMotionCommand.Opacity(),
                UIMotionCommand.Command.AbsoluteScale => new UIMotionCommand.AbsoluteScale(),
                UIMotionCommand.Command.Brightness => new UIMotionCommand.Brightness(),
                UIMotionCommand.Command.Color => new UIMotionCommand.Color(),
                UIMotionCommand.Command.UVScroll => new UIMotionCommand.UVScroll(),
                _ => throw new ArgumentException($"Unsupported UIMotion command: {commandType}", nameof(commandType))
            };

        public static object CreateDefaultItem(Type type, GameVersion game)
        {
            if (type == typeof(PipeInfo))
                return PipeInfo.Create(game);

            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            ConstructorInfo constructor = isGenericAssetData
                ? type.GetConstructor([typeof(GameVersion)]) ?? type.GetConstructor(Type.EmptyTypes)
                : type.GetConstructor(Type.EmptyTypes);
            if (constructor != null)
            {
                object[] args = constructor.GetParameters().Length == 0 ? [] : [game];
                return constructor.Invoke(args);
            }

            if (!isGenericAssetData)
            {
                ConstructorInfo optionalCtor = type.GetConstructors()
                    .FirstOrDefault(c => c.GetParameters().All(p => p.HasDefaultValue));
                if (optionalCtor != null)
                {
                    object[] args = optionalCtor.GetParameters().Select(p => p.DefaultValue).ToArray();
                    return optionalCtor.Invoke(args);
                }
            }

            if (type.IsValueType)
                return Activator.CreateInstance(type);

            throw new ArgumentException("Unable to create new item of type.");
        }

        public static object CreatePastedInstance(Type type, GameVersion game, byte[] item)
        {
            using (var reader = EndianIO.CreateReader(item, Endianness.Little))
            {
                if (type == typeof(PipeInfo))
                    return PipeInfo.Read(reader, game);
                ConstructorInfo constructor = type.GetConstructor([typeof(EndianReader), typeof(GameVersion)]);
                if (constructor != null)
                    return constructor.Invoke([reader, game]);

                constructor = type.GetConstructor([typeof(EndianReader)]);
                if (constructor != null)
                    return constructor.Invoke([reader]);
            }
            throw new InvalidOperationException("Unable to create pasted item of type.");
        }
    }
}
