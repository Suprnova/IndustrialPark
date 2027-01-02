using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets
{
    public class CutsceneAudioTrackV1 : GenericAssetDataContainer
    {
        public string SoundLeft { get; set; }
        public string SoundRight { get; set; }

        public CutsceneAudioTrackV1()
        {
            SoundLeft = "";
            SoundRight = "";
        }

        public CutsceneAudioTrackV1(EndianReader reader)
        {
            SoundLeft = new string(reader.ReadChars(16));
            SoundRight = new string(reader.ReadChars(16));
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.WritePaddedString(SoundLeft, 16);
            writer.WritePaddedString(SoundRight, 16);
        }
    }

    public class CutsceneAudioTrackV2 : CutsceneAudioTrackV1
    {
        private readonly int soundStrLen;

        public AssetID SoundLeftID { get; set; }
        public AssetID SoundRightID { get; set; }

        public CutsceneAudioTrackV2(EndianReader reader, int soundStrLen)
        {
            this.soundStrLen = soundStrLen;

            SoundLeftID = reader.ReadUInt32();
            SoundRightID = reader.ReadUInt32();
            SoundLeft = new string(reader.ReadChars(soundStrLen));
            SoundRight = new string(reader.ReadChars(soundStrLen));
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(SoundLeftID);
            writer.Write(SoundRightID);
            writer.WritePaddedString(SoundLeft, soundStrLen);
            writer.WritePaddedString(SoundRight, soundStrLen);
        }
    }

    public enum CutsceneDataType : uint
    {
        Null = 0,
        Model = 1,
        Animation = 2,
        Camera = 3,
        MorphTarget = 4,
        Sound = 5,
        JDeltaModel = 6,
        JDeltaAnim = 7,
    }

    public class CutsceneData : GenericAssetDataContainer
    {
        public bool inTimeChunk = false;

        private CutsceneDataType _dataType;

        public CutsceneDataType DataType
        {
            get => _dataType;
            //set
            //{
            //    _dataType = value;
            //}
        }

        public AssetID AssetID { get; set; }

        public CutsceneDataData Data { get; set; }

        public CutsceneData(EndianReader reader, GameVersion game, bool inTimeChunk = false)
        {
            long remainingPayloadBudget = reader.BaseStream.Length;
            ReadFrom(reader, game, inTimeChunk, reader.BaseStream.Length, ref remainingPayloadBudget);
        }

        internal CutsceneData(EndianReader reader, GameVersion game, bool inTimeChunk, long chunkEnd, ref long remainingPayloadBudget)
        {
            ReadFrom(reader, game, inTimeChunk, chunkEnd, ref remainingPayloadBudget);
        }

        private void ReadFrom(EndianReader reader, GameVersion game, bool inTimeChunk, long chunkEnd, ref long remainingPayloadBudget)
        {
            _game = game;
            this.inTimeChunk = inTimeChunk;

            long streamLength = reader.BaseStream.Length;
            if (this.inTimeChunk)
            {
                if (chunkEnd < reader.BaseStream.Position || chunkEnd > streamLength || chunkEnd - reader.BaseStream.Position < 16)
                    throw new InvalidDataException($"Time chunk entry header exceeds chunk end {chunkEnd}.");
            }

            _dataType = (CutsceneDataType)reader.ReadUInt32();
            AssetID = reader.ReadUInt32();
            int chunkSize = reader.ReadInt32();
            uint fileOffset = reader.ReadUInt32();

            if (this.inTimeChunk)
            {
                if (chunkSize < 0)
                    throw new InvalidDataException($"Cutscene data chunk size {chunkSize} cannot be negative.");

                long remainingInChunk = chunkEnd - reader.BaseStream.Position;
                if (fileOffset > remainingInChunk)
                    throw new InvalidDataException($"Cutscene data relative offset {fileOffset} exceeds remaining chunk size {remainingInChunk}.");

                long dataStart = reader.BaseStream.Position + fileOffset;
                long availableAfterSeek = chunkEnd - dataStart;
                if (chunkSize > availableAfterSeek)
                    throw new InvalidDataException($"Cutscene data size {chunkSize} at offset {dataStart} exceeds chunk end {chunkEnd}.");

                if (chunkSize > remainingPayloadBudget)
                    throw new InvalidDataException($"Cutscene data size {chunkSize} exceeds remaining payload budget {remainingPayloadBudget}.");

                remainingPayloadBudget -= chunkSize;
                using (var slice = new BoundedReadStream(reader.BaseStream, dataStart, chunkSize))
                using (var payloadReader = EndianIO.CreateReader(slice, reader.Endianness, leaveOpen: true))
                {
                    Data = ReadCutsceneData(payloadReader, chunkSize);
                }
                reader.BaseStream.Position = dataStart + chunkSize;
                return;
            }
            else if (chunkSize == 0 && fileOffset == 0)
            {
                Data = new CutsceneDataGeneric(reader, 0);
                return;
            }

            if (chunkSize < 0)
                throw new InvalidDataException($"Cutscene data chunk size {chunkSize} cannot be negative.");

            if (fileOffset > streamLength)
                throw new InvalidDataException($"Cutscene data offset {fileOffset} exceeds stream length {streamLength}.");

            if (chunkSize > streamLength - fileOffset)
                throw new InvalidDataException($"Cutscene data range [{fileOffset}, {(long)fileOffset + chunkSize}) exceeds stream length {streamLength}.");

            if (chunkSize > remainingPayloadBudget)
                throw new InvalidDataException($"Cutscene data size {chunkSize} exceeds remaining payload budget {remainingPayloadBudget}.");

            remainingPayloadBudget -= chunkSize;

            var pos = reader.BaseStream.Position;
            try
            {
                using var slice = new BoundedReadStream(reader.BaseStream, fileOffset, chunkSize);
                using var payloadReader = EndianIO.CreateReader(slice, reader.Endianness, leaveOpen: true);
                Data = ReadCutsceneData(payloadReader, chunkSize);
            }
            finally
            {
                reader.BaseStream.Position = pos;
            }
        }

        private sealed class BoundedReadStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _offset;
            private readonly long _length;
            private long _position;

            public BoundedReadStream(Stream inner, long offset, long length)
            {
                _inner = inner;
                _offset = offset;
                _length = length;
            }

            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => _length;

            public override long Position
            {
                get => _position;
                set
                {
                    ArgumentOutOfRangeException.ThrowIfNegative(value);
                    _position = value;
                }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                long remaining = _length - _position;
                if (remaining <= 0)
                    return 0;

                int toRead = (int)Math.Min(count, remaining);
                _inner.Position = _offset + _position;
                int bytesRead = _inner.Read(buffer, offset, toRead);
                _position += bytesRead;
                return bytesRead;
            }

            public override int Read(Span<byte> buffer)
            {
                long remaining = _length - _position;
                if (remaining <= 0)
                    return 0;

                int toRead = (int)Math.Min(buffer.Length, remaining);
                _inner.Position = _offset + _position;
                int bytesRead = _inner.Read(buffer.Slice(0, toRead));
                _position += bytesRead;
                return bytesRead;
            }

            public override int ReadByte()
            {
                if (_position >= _length)
                    return -1;

                _inner.Position = _offset + _position;
                int value = _inner.ReadByte();
                if (value >= 0)
                    _position++;
                return value;
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                long target = origin switch
                {
                    SeekOrigin.Begin => offset,
                    SeekOrigin.Current => _position + offset,
                    SeekOrigin.End => _length + offset,
                    _ => throw new ArgumentOutOfRangeException(nameof(origin))
                };

                if (target < 0)
                    throw new IOException("Attempted to seek before the beginning of the stream.");

                _position = target;
                return _position;
            }

            public override void Flush() => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        /// <summary>
        /// Creates an empty entry of a time chunk.
        /// </summary>
        internal CutsceneData(GameVersion game)
        {
            _game = game;
            inTimeChunk = true;
            Data = new CutsceneDataGeneric([]);
        }

        internal bool IsEmpty => DataType is CutsceneDataType.Null && AssetID == 0 && Data is CutsceneDataGeneric { Data.Length: 0 };

        private CutsceneDataData ReadCutsceneData(EndianReader reader, int chunkSize)
        {
            switch (_dataType)
            {
                case CutsceneDataType.Animation:
                    return new CutsceneDataAnimation(reader, chunkSize);
                case CutsceneDataType.Camera:
                    if (game == GameVersion.N100F || !CutsceneDataCamera.Fills(reader, chunkSize))
                        return new CutsceneDataCameraScooby(reader, chunkSize);
                    return new CutsceneDataCamera(reader);
            }
            return new CutsceneDataGeneric(reader, chunkSize);
        }

        public uint chunkSize;
        public uint fileOffset;

        public override void Serialize(EndianWriter writer)
        {
            writer.Write((uint)DataType);
            writer.Write(AssetID);
            var pos = writer.BaseStream.Position;

            if (inTimeChunk)
            {
                writer.Write(0);
                writer.Write(0);
                var prev = writer.BaseStream.Position;
                Data.Serialize(writer);
                var pos2 = writer.BaseStream.Position;
                uint len = (uint)(pos2 - prev);
                writer.BaseStream.Position = pos;
                writer.Write(len);
                writer.BaseStream.Position = pos2;
            }
            else
            {
                writer.Write(chunkSize);
                writer.Write(fileOffset);
            }
        }
    }

    public abstract class CutsceneDataData : GenericAssetDataContainer, IByteArrayTransferTarget
    {
        protected abstract byte[] GetData();
        protected abstract void SetData(byte[] data);

        byte[] IByteArrayTransferTarget.ExportByteArray() => GetData();
        void IByteArrayTransferTarget.ImportByteArray(byte[] data) => SetData(data);

        public string ExportData
        {
            get => "Click here ->";
            set { }
        }

        public string ImportData
        {
            get => "Click here ->";
            set { }
        }
    }

    public class CutsceneDataGeneric : CutsceneDataData
    {
        public byte[] Data { get; set; }

        public CutsceneDataGeneric(byte[] data)
        {
            Data = data;
        }

        public CutsceneDataGeneric(EndianReader reader, int length)
        {
            Data = reader.ReadBytesChecked(length);
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Data);
        }

        protected override byte[] GetData() => Data;
        protected override void SetData(byte[] data) => Data = data;
    }

    public class CutsceneDataAnimation : CutsceneDataData
    {
        private Endianness endianness;

        public uint RootIndex { get; set; }
        public AssetSingle TranslateX { get; set; }
        public AssetSingle TranslateY { get; set; }
        public AssetSingle TranslateZ { get; set; }
        public Skb1AnimationData Animation { get; set; }
        public byte[] UnknownBytes { get; set; }

        public CutsceneDataAnimation(EndianReader reader, int chunkSize)
        {
            endianness = reader.Endianness.ToIndustrialParkEndianness();

            var start = reader.BaseStream.Position;
            RootIndex = reader.ReadUInt32();
            TranslateX = reader.ReadSingle();
            TranslateY = reader.ReadSingle();
            TranslateZ = reader.ReadSingle();
            Animation = new Skb1AnimationData(reader);
            var unkBytes = new List<byte>();
            while (reader.BaseStream.Position < start + chunkSize)
                unkBytes.Add(reader.ReadByte());
            UnknownBytes = unkBytes.ToArray();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(RootIndex);
            writer.Write(TranslateX);
            writer.Write(TranslateY);
            writer.Write(TranslateZ);
            bool previousPad = Animation.Pad;
            Animation.Pad = false;
            try
            {
                Animation.Serialize(writer);
            }
            finally
            {
                Animation.Pad = previousPad;
            }
            foreach (byte b in UnknownBytes)
                writer.Write(b);
        }

        protected override byte[] GetData()
        {
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                bool previousPad = Animation.Pad;
                Animation.Pad = true;
                try
                {
                    Animation.Serialize(writer);
                }
                finally
                {
                    Animation.Pad = previousPad;
                }
                return writer.ToArray();
            }
        }

        protected override void SetData(byte[] data)
        {
            using (var reader = EndianIO.CreateReader(data, endianness))
                Animation = new Skb1AnimationData(reader);
        }
    }

    public class CutsceneDataCameraScooby : CutsceneDataData
    {
        private Endianness endianness;

        public uint Unknown { get; set; }
        public AssetSingle PositionX { get; set; }
        public AssetSingle PositionY { get; set; }
        public AssetSingle PositionZ { get; set; }
        public (float, float)[] Frames { get; set; }
        public Skb1AnimationData Animation { get; set; }
        public byte[] UnknownBytes { get; set; }

        public CutsceneDataCameraScooby(EndianReader reader, int chunkSize)
        {
            endianness = reader.Endianness.ToIndustrialParkEndianness();

            var start = reader.BaseStream.Position;
            Unknown = reader.ReadUInt32();
            PositionX = reader.ReadSingle();
            PositionY = reader.ReadSingle();
            PositionZ = reader.ReadSingle();
            uint numFrames = reader.ReadUInt32();
            Frames = new (float, float)[reader.RequireEntries(numFrames, 8)];
            for (int i = 0; i < Frames.Length; i++)
                Frames[i] = (reader.ReadSingle(), reader.ReadSingle());
            Animation = new Skb1AnimationData(reader);
            var unkBytes = new List<byte>();
            while (reader.BaseStream.Position < start + chunkSize)
                unkBytes.Add(reader.ReadByte());
            UnknownBytes = unkBytes.ToArray();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Unknown);
            writer.Write(PositionX);
            writer.Write(PositionY);
            writer.Write(PositionZ);
            writer.Write(Frames.Length);
            for (int i = 0; i < Frames.Length; i++)
            {
                writer.Write(Frames[i].Item1);
                writer.Write(Frames[i].Item2);
            }
            bool previousPad = Animation.Pad;
            Animation.Pad = false;
            try
            {
                Animation.Serialize(writer);
            }
            finally
            {
                Animation.Pad = previousPad;
            }
            foreach (byte b in UnknownBytes)
                writer.Write(b);
        }

        protected override byte[] GetData()
        {
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                bool previousPad = Animation.Pad;
                Animation.Pad = true;
                try
                {
                    Animation.Serialize(writer);
                }
                finally
                {
                    Animation.Pad = previousPad;
                }
                return writer.ToArray();
            }
        }

        protected override void SetData(byte[] data)
        {
            using (var reader = EndianIO.CreateReader(data, endianness))
                Animation = new Skb1AnimationData(reader);
        }
    }

    public class CutsceneDataCamera : CutsceneDataData
    {
        private const int FrameSize = 64;

        private Endianness endianness;

        public FlyFrame[] Frames { get; set; }

        /// <summary>
        /// Whether <paramref name="chunkSize"/> is exactly the size of the frames counted at the reader's position. Early
        /// builds of later games store cameras as <see cref="CutsceneDataCameraScooby"/>, whose size doesn't match.
        /// </summary>
        internal static bool Fills(EndianReader reader, int chunkSize)
        {
            if (chunkSize < sizeof(uint))
                return false;

            long start = reader.BaseStream.Position;
            if (reader.BaseStream.Length - start < sizeof(uint))
                return false;

            uint numFrames = reader.ReadUInt32();
            reader.BaseStream.Position = start;
            return chunkSize == sizeof(uint) + numFrames * (long)FrameSize;
        }

        public CutsceneDataCamera(EndianReader reader)
        {
            endianness = reader.Endianness.ToIndustrialParkEndianness();

            uint numFrames = reader.ReadUInt32();
            Frames = new FlyFrame[reader.RequireEntries(numFrames, FrameSize)];
            for (int i = 0; i < Frames.Length; i++)
                Frames[i] = new FlyFrame(reader);
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Frames.Length);
            foreach (var f in Frames)
                f.Serialize(writer);
        }

        protected override byte[] GetData()
        {
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                foreach (var f in Frames)
                    f.Serialize(writer);
                return writer.ToArray();
            }
        }

        protected override void SetData(byte[] data)
        {
            using (var reader = EndianIO.CreateReader(data, endianness))
            {
                var frames = new List<FlyFrame>();
                while (!reader.IsEndOfStream())
                    frames.Add(new FlyFrame(reader));
                Frames = frames.ToArray();
            }
        }
    }

    public class CutsceneBreak : GenericAssetDataContainer
    {
        public AssetSingle Time { get; set; }
        public int Index { get; set; }

        public CutsceneBreak(EndianReader reader)
        {
            Time = reader.ReadSingle();
            Index = reader.ReadInt32();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Time);
            writer.Write(Index);
        }
    }

    public class TimeChunk : GenericAssetDataContainer
    {
        public AssetSingle StartTime { get; set; }
        public AssetSingle EndTime { get; set; }
        public int chunkIndex;

        public CutsceneData[] CutsceneData { get; set; }

        private const int SectorSize = 0x800;

        public TimeChunk(EndianReader reader, GameVersion game) : this(reader, game, reader.BaseStream.Length)
        {
        }

        /// <summary>
        /// Reads a chunk that ends at <paramref name="end"/>.
        /// </summary>
        /// <param name="reader">A reader at the start of the chunk.</param>
        /// <param name="game">The game the cutscene belongs to.</param>
        /// <param name="end">Where the chunk ends. Entries counted past it were never written, and are empty.</param>
        public TimeChunk(EndianReader reader, GameVersion game, long end)
        {
            long remainingPayloadBudget = reader.BaseStream.Length;
            ReadFrom(reader, game, end, ref remainingPayloadBudget);
        }

        internal TimeChunk(EndianReader reader, GameVersion game, long end, ref long remainingPayloadBudget)
        {
            ReadFrom(reader, game, end, ref remainingPayloadBudget);
        }

        private void ReadFrom(EndianReader reader, GameVersion game, long end, ref long remainingPayloadBudget)
        {
            _game = game;

            long streamLength = reader.BaseStream.Length;
            long chunkStart = reader.BaseStream.Position;
            if (end < chunkStart || end > streamLength)
                throw new InvalidDataException($"Time chunk end {end} is outside valid stream range [{chunkStart}, {streamLength}].");
            if (end - chunkStart < 16)
                throw new InvalidDataException($"Time chunk range [{chunkStart}, {end}) is too small for its 16-byte header.");

            StartTime = reader.ReadSingle();
            EndTime = reader.ReadSingle();
            uint numData = reader.ReadUInt32();
            reader.ReadUInt32();

            long chunkRemaining = end - reader.BaseStream.Position;
            if (numData > int.MaxValue || (long)numData * 16 > chunkRemaining)
                throw new InvalidDataException($"The time chunk declares {numData} entries, but only {chunkRemaining} bytes remain in the chunk.");

            CutsceneData = new CutsceneData[numData];
            for (int i = 0; i < CutsceneData.Length; i++)
            {
                if (reader.BaseStream.Position < end)
                {
                    CutsceneData[i] = new CutsceneData(reader, game, inTimeChunk: true, end, ref remainingPayloadBudget);
                    while (reader.BaseStream.Position < end && reader.BaseStream.Position % 16 != 0)
                        reader.BaseStream.Position++;
                }
                else
                {
                    CutsceneData[i] = new CutsceneData(game);
                }
            }
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(StartTime);
            writer.Write(EndTime);
            writer.Write(CutsceneData.Length);
            writer.Write(chunkIndex);

            for (int i = 0; i < CutsceneData.Length; i++)
            {
                // The game's tools count empty entries that would start a new sector, but don't write them.
                if (writer.BaseStream.Position % SectorSize == 0 && CutsceneData.Skip(i).All(data => data.IsEmpty))
                    break;

                CutsceneData[i].inTimeChunk = true;
                CutsceneData[i].Serialize(writer);
                while (writer.BaseStream.Position % 16 != 0)
                    writer.Write((byte)0);
            }
        }
    }
}
