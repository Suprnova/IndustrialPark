using EvilHop.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Assets;

/// <summary>
/// Validates EvilHop v0.9.0 write constraints for revised-layout (<see cref="GameVersion.ROTU"/>
/// and <see cref="GameVersion.Ratatouille"/>) <see cref="AnimationAsset"/> instances.
/// </summary>
internal static class AnimationAssetWriteValidator
{
    internal const int MaxTimeFrame = ushort.MaxValue;
    internal const int MaxKeyFrame = 32767;
    internal const uint MaxKeyCount = ushort.MaxValue;

    internal static bool IsRevisedGame(GameVersion game) =>
        game is GameVersion.ROTU or GameVersion.Ratatouille;

    internal static void Validate(AnimationAsset asset, GameVersion game, List<string> errors)
    {
        if (asset == null || errors == null || !IsRevisedGame(game))
            return;

        if (asset.Physical.KeyCount > MaxKeyCount)
            errors.Add($"Animation Physical.KeyCount ({asset.Physical.KeyCount}) exceeds the maximum of {MaxKeyCount}.");

        if (asset.Keys.Count > MaxKeyCount)
            errors.Add($"Animation Keys count ({asset.Keys.Count}) exceeds the maximum of {MaxKeyCount}.");

        IReadOnlyList<float> times = asset.Times;
        int[] frames = new int[times.Count];
        for (int i = 0; i < times.Count; i++)
        {
            if (TryConvertTimeToFrame(times[i], out ushort frame, out string reason))
            {
                frames[i] = frame;
            }
            else
            {
                frames[i] = -1;
                errors.Add($"Animation Times[{i}] {reason}");
            }
        }

        IReadOnlyList<AnimationAsset.Key> keys = asset.Keys;
        for (int i = 0; i < keys.Count; i++)
        {
            AnimationAsset.Key key = keys[i];
            if (key.TimeIndex >= times.Count)
            {
                errors.Add($"Animation Keys[{i}].TimeIndex ({key.TimeIndex}) is out of range for Times (count {times.Count}).");
                continue;
            }

            int frame = frames[key.TimeIndex];
            if (frame > MaxKeyFrame)
            {
                errors.Add(
                    $"Animation Keys[{i}] references Times[{key.TimeIndex}] (frame {frame}), " +
                    $"which exceeds the maximum key frame of {MaxKeyFrame} (0x8000 is reserved for NegateW).");
            }
        }
    }

    internal static bool TryValidateCandidateTimes(
        AnimationAsset target,
        GameVersion game,
        IReadOnlyList<float> candidateTimes,
        out string errorMessage)
    {
        errorMessage = null;
        if (target == null || !IsRevisedGame(game))
            return true;

        int timesCount = candidateTimes?.Count ?? 0;
        ushort[] frames = new ushort[timesCount];
        for (int i = 0; i < timesCount; i++)
        {
            if (!TryConvertTimeToFrame(candidateTimes[i], out ushort frame, out string reason))
            {
                errorMessage = $"Times[{i}] {reason}";
                return false;
            }

            frames[i] = frame;
        }

        IReadOnlyList<AnimationAsset.Key> existingKeys = target.Keys;
        for (int i = 0; i < existingKeys.Count; i++)
        {
            AnimationAsset.Key key = existingKeys[i];
            if (key.TimeIndex >= timesCount)
            {
                errorMessage = $"Keys[{i}].TimeIndex ({key.TimeIndex}) is out of range for Times (count {timesCount}).";
                return false;
            }

            ushort frame = frames[key.TimeIndex];
            if (frame > MaxKeyFrame)
            {
                errorMessage =
                    $"Keys[{i}] references Times[{key.TimeIndex}] (frame {frame}), " +
                    $"which exceeds the maximum key frame of {MaxKeyFrame} (0x8000 is reserved for NegateW).";
                return false;
            }
        }

        return true;
    }

    internal static bool TryValidateCandidateKeys(
        AnimationAsset target,
        GameVersion game,
        IReadOnlyList<AnimationAsset.Key> candidateKeys,
        out string errorMessage)
    {
        errorMessage = null;
        if (target == null || !IsRevisedGame(game))
            return true;

        int keyCount = candidateKeys?.Count ?? 0;
        if (keyCount > MaxKeyCount)
        {
            errorMessage = $"Keys count ({keyCount}) exceeds the maximum of {MaxKeyCount}.";
            return false;
        }

        IReadOnlyList<float> existingTimes = target.Times;
        for (int i = 0; i < keyCount; i++)
        {
            AnimationAsset.Key key = candidateKeys[i];
            if (key.TimeIndex >= existingTimes.Count)
            {
                errorMessage = $"Keys[{i}].TimeIndex ({key.TimeIndex}) is out of range for Times (count {existingTimes.Count}).";
                return false;
            }

            if (!TryConvertTimeToFrame(existingTimes[key.TimeIndex], out ushort frame, out string reason))
            {
                errorMessage = $"Keys[{i}] references Times[{key.TimeIndex}], which {reason}";
                return false;
            }

            if (frame > MaxKeyFrame)
            {
                errorMessage =
                    $"Keys[{i}] references Times[{key.TimeIndex}] (frame {frame}), " +
                    $"which exceeds the maximum key frame of {MaxKeyFrame} (0x8000 is reserved for NegateW).";
                return false;
            }
        }

        return true;
    }

    private static bool TryConvertTimeToFrame(float timeSeconds, out ushort frame, out string reason)
    {
        if (float.IsNaN(timeSeconds) || float.IsInfinity(timeSeconds))
        {
            frame = 0;
            reason = $"must be a finite number (got {timeSeconds}).";
            return false;
        }

        if (timeSeconds < 0f)
        {
            frame = 0;
            reason = $"must be non-negative (got {timeSeconds}s).";
            return false;
        }

        double roundedFrame = Math.Round((double)timeSeconds * AnimationAsset.FramesPerSecond);
        if (roundedFrame > MaxTimeFrame)
        {
            frame = 0;
            reason = $"converts to frame {roundedFrame:0}, which exceeds the maximum of {MaxTimeFrame} at {AnimationAsset.FramesPerSecond:0} FPS (got {timeSeconds}s).";
            return false;
        }

        frame = (ushort)roundedFrame;
        reason = null;
        return true;
    }
}
