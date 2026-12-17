using IndustrialPark.Assets;
using System;

namespace IndustrialPark.ArchiveEditors;

public class SoundInfoPs2Wrapper
{
    public EntrySoundInfo_PS2 Entry;
    public byte[] SoundData;
    private bool isStream;

    public SoundInfoPs2Wrapper(EntrySoundInfo_PS2 entry, byte[] soundData, bool isStream)
    {
        Entry = entry;
        SoundData = soundData;
        this.isStream = isStream;

        SyncLoopRange();
    }

    private void SyncLoopRange()
    {
        if (SoundData == null || SoundData.Length < 32 || !EntrySoundInfo_PS2.GetLoopingRange(SoundData, out _startLoopBlock, out _endLoopBlock))
        {
            _startLoopBlock = -1;
            _endLoopBlock = -1;
        }
    }

    public uint Version => Entry.Version;

    public uint DataSize => Entry.DataSize;

    public uint SampleRate
    {
        get => Entry.SampleRate;
        set => Entry.SampleRate = value;
    }

    public uint StreamInterleaveCount
    {
        get => Entry.StreamInterleaveCount;
        set => Entry.StreamInterleaveCount = value;
    }

    public uint StreamInterleaveSize
    {
        get => Entry.StreamInterleaveSize;
        set => Entry.StreamInterleaveSize = value;    
    }

    public uint Reserved2
    {
        get => Entry.reserved2;
        set => Entry.reserved2 = value;
    }
    public string Trackname
    {
        get => Entry.TrackName;
        set => Entry.TrackName = value;
    }

    private int _startLoopBlock;
    public int StartLoopBlock
    {
        get => _startLoopBlock;
        set
        {
            if (value < 0 || value >= NumBlocks)
                throw new ArgumentOutOfRangeException(nameof(value), "Start loop block needs to be greater than or equal to 0 and less than \"DataSize\" / 16.");

            int endBlock = _endLoopBlock < 0 ? NumBlocks - 1 : _endLoopBlock;
            if (endBlock < value)
                throw new ArgumentOutOfRangeException(nameof(value), "Start loop block cannot be greater than end loop block.");

            if (isStream)
                MessageBox.Show("Looping sound streams may not function perfectly due to the underlying streaming mechanism. Use with caution.",
                    "Warning", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);

            _startLoopBlock = value;
            _endLoopBlock = endBlock;
            EntrySoundInfo_PS2.SetLoopingRange(ref SoundData, value, endBlock);
        }
    }

    private int _endLoopBlock;
    public int EndLoopBlock
    {
        get => _endLoopBlock;
        set
        {
            if (value < 1 || value >= NumBlocks)
                throw new ArgumentOutOfRangeException(nameof(value), "End loop block needs to be greater than or equal to 1 and less than \"DataSize\" / 16.");

            int startBlock = _startLoopBlock < 0 ? 0 : _startLoopBlock;
            if (value < startBlock)
                throw new ArgumentOutOfRangeException(nameof(value), "End loop block cannot be less than start loop block.");

            if (isStream)
                MessageBox.Show("Looping sound streams may not function perfectly due to the underlying streaming mechanism. Use with caution.",
                    "Warning", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);

            _startLoopBlock = startBlock;
            _endLoopBlock = value;
            EntrySoundInfo_PS2.SetLoopingRange(ref SoundData, startBlock, value);
        }
    }

    public int NumBlocks => SoundData == null ? 0 : Math.Max(0, (SoundData.Length / 16) - 1);

    public bool IsLooped
    {
        get => SoundData != null && SoundData.Length >= 32 && EntrySoundInfo_PS2.GetLoopingRange(SoundData, out int _, out int _);
        set
        {
            if (SoundData == null || SoundData.Length < 32)
            {
                if (!value && SoundData != null && SoundData.Length >= 16)
                    EntrySoundInfo_PS2.ClearLoopingFlags(ref SoundData, isStream);
                _startLoopBlock = -1;
                _endLoopBlock = -1;
                return;
            }

            if (value && NumBlocks < 2)
            {
                _startLoopBlock = -1;
                _endLoopBlock = -1;
                return;
            }

            if (isStream)
                MessageBox.Show("Looping sound streams may not function perfectly due to the underlying streaming mechanism. Use with caution.",
                    "Warning", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);

            if (value)
                EntrySoundInfo_PS2.SetLoopingRange(ref SoundData);
            else
                EntrySoundInfo_PS2.ClearLoopingFlags(ref SoundData, isStream);

            SyncLoopRange();
        }
    }
}