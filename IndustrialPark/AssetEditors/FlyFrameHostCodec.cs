using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace IndustrialPark.ArchiveEditors;

public static class FlyFrameHostCodec
{
    public static FlyFrame[] ToFlyFrames(IList<FlyAsset.Key> keys)
    {
        if (keys == null || keys.Count == 0)
            return Array.Empty<FlyFrame>();

        var frames = new FlyFrame[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            frames[i] = new FlyFrame
            {
                FrameNumber = key.Frame,
                CameraNormalizedRight = new WireVector(key.Right.X, key.Right.Y, key.Right.Z),
                CameraNormalizedUp = new WireVector(key.Up.X, key.Up.Y, key.Up.Z),
                CameraNormalizedBackward = new WireVector(key.At.X, key.At.Y, key.At.Z),
                CameraPosition = new WireVector(key.Position.X, key.Position.Y, key.Position.Z),
                ApertureX = key.Aperture.X,
                ApertureY = key.Aperture.Y,
                Focal = key.FocalLength,
            };
        }
        return frames;
    }

    public static List<FlyAsset.Key> ToFlyKeys(IEnumerable<FlyFrame> frames)
    {
        var keys = new List<FlyAsset.Key>();
        if (frames == null)
            return keys;

        foreach (var frame in frames)
        {
            if (frame == null)
                continue;

            keys.Add(new FlyAsset.Key
            {
                Frame = Math.Max(0, frame.FrameNumber),
                Right = new Vector3(frame.CameraNormalizedRight.X, frame.CameraNormalizedRight.Y, frame.CameraNormalizedRight.Z),
                Up = new Vector3(frame.CameraNormalizedUp.X, frame.CameraNormalizedUp.Y, frame.CameraNormalizedUp.Z),
                At = new Vector3(frame.CameraNormalizedBackward.X, frame.CameraNormalizedBackward.Y, frame.CameraNormalizedBackward.Z),
                Position = new Vector3(frame.CameraPosition.X, frame.CameraPosition.Y, frame.CameraPosition.Z),
                Aperture = new Vector2(frame.ApertureX, frame.ApertureY),
                FocalLength = frame.Focal,
            });
        }
        return keys;
    }

    public static FlyFrame[] GetFrames(AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset)
    {
        if (assetHost?.EvilHopAsset is FlyAsset evilFly)
            return ToFlyFrames(evilFly.Keys);

        if ((legacyAsset ?? assetHost?.LegacyAsset) is AssetFLY legacyFly)
            return legacyFly.Frames ?? Array.Empty<FlyFrame>();

        return Array.Empty<FlyFrame>();
    }

    public static List<FlyFrame> PrepareFramesForSave(IEnumerable<FlyFrame> frames, bool renumber = true)
    {
        var entries = new List<FlyFrame>();
        int count = 0;
        if (frames != null)
        {
            foreach (var entry in frames)
            {
                if (entry == null)
                    continue;
                if (renumber)
                    entry.FrameNumber = count++;
                entries.Add(entry);
            }
        }
        return entries;
    }

    public static void WriteFramesToHost(IList<FlyFrame> entries, AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset)
    {
        if (assetHost?.EvilHopAsset is FlyAsset evilFly)
        {
            var keys = ToFlyKeys(entries);
            evilFly.Keys.Clear();
            foreach (var key in keys)
                evilFly.Keys.Add(key);
        }
        else if ((legacyAsset ?? assetHost?.LegacyAsset) is AssetFLY legacyFly)
        {
            legacyFly.Frames = entries is FlyFrame[] arr ? arr : entries != null ? [.. entries] : Array.Empty<FlyFrame>();
        }
    }

    internal static void SyncFramesToHost(
        IList<FlyFrame> entries,
        AssetHost assetHost,
        IndustrialPark.Assets.Asset legacyAsset,
        FlyPlaybackController playbackController)
    {
        WriteFramesToHost(entries, assetHost, legacyAsset);
        playbackController?.Rebuild(entries);
        NotifyHostChanged(assetHost, legacyAsset);
    }

    public static void NotifyHostChanged(AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset)
    {
        if (assetHost?.EvilHopAsset is FlyAsset)
            assetHost.NotifyAssetChanged(true);
        else if ((legacyAsset ?? assetHost?.LegacyAsset) is AssetFLY legacyFly)
            legacyFly.InvokePropertyChanged(true);
    }
}
