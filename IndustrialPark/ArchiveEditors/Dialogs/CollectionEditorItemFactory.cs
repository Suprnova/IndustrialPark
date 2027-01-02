using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.ArchiveEditors.Dialogs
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

            if (type == typeof(ShrapnelAsset.Fragment))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(ShrapnelAsset.FragmentKind), GetValidEvilHopShrapnelKinds(game));
                    return ok ? CreateEvilHopShrapnelFragment((ShrapnelAsset.FragmentKind)selected, game) : null;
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

            if (type == typeof(AnimationTableAsset.Effect))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(AnimationTableAsset.EffectKind), Enum.GetValues(typeof(AnimationTableAsset.EffectKind)));
                    return ok ? CreateEvilHopAnimationTableEffect((AnimationTableAsset.EffectKind)selected, game) : null;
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
            List<ShrapnelAsset.FragmentKind> result = [];
            foreach (ShrapnelAsset.FragmentKind kind in Enum.GetValues<ShrapnelAsset.FragmentKind>())
            {
                if (TryGetEvilHopShrapnelFragmentPayloadSize(game, kind, out _))
                    result.Add(kind);
            }

            return result;
        }

        public static ShrapnelAsset.Fragment CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind kind, GameVersion game)
        {
            if (!TryGetEvilHopShrapnelFragmentPayloadSize(game, kind, out int payloadSize))
                throw new ArgumentException($"Unsupported Shrapnel fragment kind '{kind}' for game '{game}'.", nameof(kind));

            return new()
            {
                Kind = kind,
                Data = new byte[payloadSize]
            };
        }

        private static bool TryGetEvilHopShrapnelFragmentPayloadSize(
            GameVersion game,
            ShrapnelAsset.FragmentKind kind,
            out int payloadSize)
        {
            payloadSize = (game, kind) switch
            {
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Shrapnel) => 8,
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Particle) => 444,
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Projectile) => 120,
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Lightning) => 80,
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Sound) => 52,
                (GameVersion.BFBB, ShrapnelAsset.FragmentKind.Shockwave) => 60,

                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Shrapnel) => 8,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Particle) => 476,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Projectile) => 248,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Lightning) => 88,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Sound) => 44,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Shockwave) => 60,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Explosion) => 48,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Distortion) => 68,
                (GameVersion.Incredibles, ShrapnelAsset.FragmentKind.Fire) => 68,

                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Shrapnel) => 8,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Particle) => 480,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Projectile) => 248,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Lightning) => 88,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Sound) => 44,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Shockwave) => 60,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Explosion) => 48,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Distortion) => 68,
                (GameVersion.TSSM, ShrapnelAsset.FragmentKind.Fire) => 68,

                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Shrapnel) => 8,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Particle) => 476,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Projectile) => 320,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Lightning) => 88,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Sound) => 44,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Shockwave) => 60,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Explosion) => 48,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Distortion) => 68,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Fire) => 156,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Light) => 72,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Smoke) => 56,
                (GameVersion.ROTU or GameVersion.Ratatouille, ShrapnelAsset.FragmentKind.Goo) => 112,

                _ => -1
            };

            return payloadSize >= 0;
        }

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

        public static AnimationTableAsset.Effect CreateEvilHopAnimationTableEffect(AnimationTableAsset.EffectKind kind, GameVersion game)
        {
            bool usesLegacySound = game is GameVersion.BFBB or GameVersion.N100F;
            AnimationTableAsset.EffectData data = kind switch
            {
                AnimationTableAsset.EffectKind.Sound => usesLegacySound
                    ? new AnimationTableAsset.EffectData.Sound()
                    : new AnimationTableAsset.EffectData.SoundGroup(),
                AnimationTableAsset.EffectKind.SoundGroup => usesLegacySound
                    ? new AnimationTableAsset.EffectData.Raw()
                    : new AnimationTableAsset.EffectData.SoundGroup(),
                _ => new AnimationTableAsset.EffectData.Raw()
            };

            return new AnimationTableAsset.Effect
            {
                Kind = kind,
                Data = data
            };
        }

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
