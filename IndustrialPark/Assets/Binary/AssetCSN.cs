using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using System.Threading;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets
{
    public sealed record CutsceneExtractionEntry(string FileBaseName, byte[] Bytes);

    public sealed class CutsceneExtractionSnapshot
    {
        public CutsceneExtractionSnapshot(IReadOnlyList<CutsceneExtractionEntry> entries)
        {
            Entries = entries ?? Array.Empty<CutsceneExtractionEntry>();
        }

        public IReadOnlyList<CutsceneExtractionEntry> Entries { get; }
    }

    public class AssetCSN : Asset
    {
        public AssetCSN(AssetRecord record, EndianReader reader) : base(record)
        {
            reader.ReadUInt32();
            embeddedAssetID = reader.ReadUInt32();
            embeddedIDFollowsAssetID = embeddedAssetID == assetID;
            uint numData = reader.ReadUInt32();
            uint numTime = reader.ReadUInt32();
            reader.ReadUInt32();
            reader.ReadUInt32();
            reader.ReadUInt32();
            uint headerSize = reader.ReadUInt32();
            uint visCount = reader.ReadUInt32();
            uint visSize = reader.ReadUInt32();
            uint breakCount = reader.ReadUInt32();
            reader.ReadUInt32();

            headerSize -= numData * 16 + numTime * 4 + visSize * 4 + breakCount * 8 + 4;

            if (headerSize == 0x50)
            {
                _audioTrackCount = 1;
                _audioTracks = new CutsceneAudioTrackV1[] { new CutsceneAudioTrackV1(reader) };
            }
            else
            {
                _audioTrackCount = 32;
                _audioTracks = new CutsceneAudioTrackV1[_audioTrackCount];

                int soundStrLen;
                if (headerSize == 0x830)
                    soundStrLen = 28;
                else if (headerSize == 0x1030)
                    soundStrLen = 60;
                else
                    throw new System.Exception($"Unknown asset format: header size {headerSize}");

                for (int i = 0; i < _audioTracks.Length; i++)
                    _audioTracks[i] = new CutsceneAudioTrackV2(reader, soundStrLen);
            }

            long remainingPayloadBudget = reader.BaseStream.Length;

            CutsceneData = new CutsceneData[reader.RequireEntries(numData, 16)];
            for (int i = 0; i < CutsceneData.Length; i++)
                CutsceneData[i] = new CutsceneData(reader, game, inTimeChunk: false, reader.BaseStream.Length, ref remainingPayloadBudget);

            uint[] CutsceneTime = new uint[reader.RequireEntries(numTime, 4)];
            for (int i = 0; i < CutsceneTime.Length; i++)
                CutsceneTime[i] = reader.ReadUInt32();

            uint timeChunksEnd = reader.ReadUInt32();

            long visBytesCount = visCount != 0 ? (long)visSize * 4 / visCount : 0;
            long totalVisBytes = visCount * visBytesCount;
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (visBytesCount > int.MaxValue || totalVisBytes > remaining)
                throw new InvalidDataException($"The data declares {totalVisBytes} visibility bytes, but only {remaining} bytes are left.");

            Visibility = new byte[reader.RequireEntries(visCount, 1)][];
            for (int i = 0; i < Visibility.Length; i++)
                Visibility[i] = reader.ReadBytesChecked(visBytesCount);

            CutsceneBreaks = new CutsceneBreak[reader.RequireEntries(breakCount, 8)];
            for (int i = 0; i < CutsceneBreaks.Length; i++)
                CutsceneBreaks[i] = new CutsceneBreak(reader);

            long headerEnd = reader.BaseStream.Position;
            if (timeChunksEnd > reader.BaseStream.Length)
                throw new InvalidDataException($"Time chunks end offset {timeChunksEnd} exceeds stream length {reader.BaseStream.Length}.");

            long previousOffset = headerEnd;
            for (int i = 0; i < CutsceneTime.Length; i++)
            {
                long start = CutsceneTime[i];
                long end = i + 1 < CutsceneTime.Length ? CutsceneTime[i + 1] : timeChunksEnd;
                if (start < previousOffset || start >= end || end > timeChunksEnd)
                    throw new InvalidDataException($"Time chunk {i} has invalid or overlapping range [{start}, {end}) (expected within [{previousOffset}, {timeChunksEnd}]).");
                previousOffset = end;
            }

            TimeChunks = new TimeChunk[CutsceneTime.Length];
            for (int i = 0; i < TimeChunks.Length; i++)
            {
                reader.BaseStream.Position = CutsceneTime[i];
                long end = i + 1 < CutsceneTime.Length ? CutsceneTime[i + 1] : timeChunksEnd;
                TimeChunks[i] = new TimeChunk(reader, game, end, ref remainingPayloadBudget);
            }
        }

        public override bool HasReference(uint assetID) => CutsceneData.Any(i => i.AssetID.Equals(assetID) && i.chunkSize == 0 && i.fileOffset == 0);

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(new byte[12 * 4]);

            for (int i = 0; i < _audioTracks.Length; i++)
                _audioTracks[i].Serialize(writer);

            for (int i = 0; i < CutsceneData.Length; i++)
                CutsceneData[i].Serialize(writer);

            for (int i = 0; i < TimeChunks.Length; i++)
                writer.Write(0);

            writer.Write(0);

            for (int i = 0; i < Visibility.Length; i++)
                for (int j = 0; j < Visibility[i].Length; j++)
                    writer.Write(Visibility[i][j]);

            for (int i = 0; i < CutsceneBreaks.Length; i++)
                CutsceneBreaks[i].Serialize(writer);

            uint headerSize = (uint)writer.BaseStream.Position;

            PadTo0800(writer);

            uint maxModel = 0;

            for (int i = 0; i < CutsceneData.Length; i++)
            {
                CutsceneData[i].fileOffset = (uint)writer.BaseStream.Position;
                CutsceneData[i].Data.Serialize(writer);
                CutsceneData[i].chunkSize = (uint)(writer.BaseStream.Position - CutsceneData[i].fileOffset);
                PadTo0800(writer);
                uint size = (uint)(writer.BaseStream.Position - CutsceneData[i].fileOffset);
                if (CutsceneData[i].chunkSize == 0)
                    CutsceneData[i].fileOffset = 0;
                if (CutsceneData[i].DataType == CutsceneDataType.Model && size > maxModel)
                    maxModel = size;
            }

            uint maxBufEven = 0;
            uint maxBufOdd = 0;

            uint[] timeChunkOffsets = new uint[TimeChunks.Length];

            for (int i = 0; i < TimeChunks.Length; i++)
            {
                timeChunkOffsets[i] = (uint)writer.BaseStream.Position;
                TimeChunks[i].chunkIndex = i;
                TimeChunks[i].Serialize(writer);
                PadTo0800(writer);
                uint size = (uint)(writer.BaseStream.Position - timeChunkOffsets[i]);
                if (i % 2 == 0)
                {
                    if (size > maxBufEven)
                        maxBufEven = size;
                }
                else
                {
                    if (size > maxBufOdd)
                        maxBufOdd = size;
                }
            }

            writer.BaseStream.Position = 0;

            writer.WriteMagic("CTSN");
            writer.Write(EmbeddedAssetID);
            writer.Write(CutsceneData.Length);
            writer.Write(TimeChunks.Length);
            writer.Write(maxModel);
            writer.Write(maxBufEven);
            writer.Write(maxBufOdd);
            writer.Write(headerSize);
            writer.Write(Visibility.Length);
            writer.Write(Visibility.Sum(v => v.Length) / 4);
            writer.Write(CutsceneBreaks.Length);
            writer.Write(0);

            for (int i = 0; i < _audioTracks.Length; i++)
                _audioTracks[i].Serialize(writer);

            for (int i = 0; i < CutsceneData.Length; i++)
                CutsceneData[i].Serialize(writer);

            for (int i = 0; i < timeChunkOffsets.Length; i++)
                writer.Write(timeChunkOffsets[i]);

            writer.Write((uint)writer.BaseStream.Length);
        }

        protected void PadTo0800(EndianWriter writer)
        {
            while (writer.BaseStream.Position % 0x800 != 0)
                writer.Write((byte)0);
        }

        private const string categoryName = "Cutscene";

        private uint embeddedAssetID;
        private bool embeddedIDFollowsAssetID;

        [Category(categoryName)]
        public AssetID EmbeddedAssetID
        {
            get => embeddedIDFollowsAssetID ? assetID : embeddedAssetID;
            set
            {
                embeddedAssetID = value;
                embeddedIDFollowsAssetID = embeddedAssetID == assetID;
            }
        }

        private readonly int _audioTrackCount;
        private CutsceneAudioTrackV1[] _audioTracks;
        [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor)), AssetPropertyCollectionOptions(allowAdd: false, allowRemove: false, allowCopy: false)]
        public CutsceneAudioTrackV1[] AudioTracks
        {
            get => _audioTracks;
            set
            {
                if (value.Length == _audioTrackCount)
                    _audioTracks = value;
                else
                    throw new System.Exception($"Must have {(_audioTrackCount == 1 ? "1 entry" : $"{_audioTrackCount} entries")}");
            }
        }

        [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public CutsceneData[] CutsceneData { get; set; }
        [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public TimeChunk[] TimeChunks { get; set; }
        public byte[][] Visibility { get; set; }

        [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public CutsceneBreak[] CutsceneBreaks { get; set; }

        public CutsceneExtractionSnapshot CaptureExtractionSnapshot(Endianness endianness)
        {
            var list = new List<CutsceneData>();
            if (CutsceneData != null)
                list.AddRange(CutsceneData);
            if (TimeChunks != null)
            {
                foreach (var tc in TimeChunks)
                {
                    if (tc?.CutsceneData != null)
                        list.AddRange(tc.CutsceneData);
                }
            }

            var context = AssetServices.ArchiveContext;
            var entries = new List<CutsceneExtractionEntry>(list.Count);

            foreach (var cd in list)
            {
                if (cd?.Data == null)
                    continue;

                byte[] bytes;
                using (var writer = EndianIO.CreateWriter(endianness))
                {
                    if (cd.Data is CutsceneDataAnimation anim)
                        anim.Animation.Serialize(writer);
                    else if (cd.Data is CutsceneDataCameraScooby cameraScooby)
                        cameraScooby.Animation.Serialize(writer);
                    else
                        cd.Data.Serialize(writer);
                    bytes = writer.ToArray();
                }

                if (bytes.Length == 0)
                    continue;

                var assetName = context != null ? context.GetAssetName(cd.AssetID) : $"0x{cd.AssetID:X8}";
                entries.Add(new CutsceneExtractionEntry($"[{cd.DataType}] {assetName}", bytes));
            }

            return new CutsceneExtractionSnapshot(entries);
        }

        public static void WriteExtractionSnapshot(
            CutsceneExtractionSnapshot snapshot,
            string folderName,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentException.ThrowIfNullOrWhiteSpace(folderName);

            foreach (var entry in snapshot.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string safeBaseName = ExportPathSanitizer.SanitizeFileName(entry.FileBaseName);
                string newpath;
                int k = 0;
                do
                {
                    newpath = ExportPathSanitizer.CombineSafePath(folderName, safeBaseName, "_" + k.ToString());
                    k++;
                }
                while (File.Exists(newpath));

                File.WriteAllBytes(newpath, entry.Bytes);
            }
        }

        public void ExtractToFolder(string folderName, Endianness endianness)
        {
            WriteExtractionSnapshot(CaptureExtractionSnapshot(endianness), folderName);
        }
    }
}