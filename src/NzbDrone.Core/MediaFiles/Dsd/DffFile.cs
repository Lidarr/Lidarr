using System;
using TagLib;

namespace NzbDrone.Core.MediaFiles.Dsd
{
    [SupportedMimeType("taglib/dff", "dff")]
    [SupportedMimeType("audio/dff")]
    [SupportedMimeType("audio/x-dff")]
    [SupportedMimeType("audio/dsdiff")]
    [SupportedMimeType("audio/x-dsdiff")]
    public class DffFile : TagLib.File
    {
        private static readonly ReadOnlyByteVector Frm8Identifier = "FRM8";
        private static readonly ReadOnlyByteVector DsdIdentifier = "DSD ";
        private static readonly ReadOnlyByteVector PropIdentifier = "PROP";
        private static readonly ReadOnlyByteVector SndIdentifier = "SND ";
        private static readonly ReadOnlyByteVector FsIdentifier = "FS  ";
        private static readonly ReadOnlyByteVector ChnlIdentifier = "CHNL";
        private static readonly ReadOnlyByteVector CmprIdentifier = "CMPR";
        private static readonly ReadOnlyByteVector DstIdentifier = "DST ";
        private static readonly ReadOnlyByteVector FrteIdentifier = "FRTE";
        private static readonly ReadOnlyByteVector Id3ChunkIdentifier = "ID3 ";
        private static readonly ReadOnlyByteVector Id3Identifier = "ID3";

        private TagLib.Id3v2.Tag _tag;
        private Properties _properties;
        private ulong _frm8DataSize;
        private long _id3ChunkOffset;
        private long _id3ChunkTotalSize;

        public DffFile(string path, ReadStyle propertiesStyle)
            : this(new LocalFileAbstraction(path), propertiesStyle)
        {
        }

        public DffFile(string path)
            : this(path, ReadStyle.Average)
        {
        }

        public DffFile(IFileAbstraction abstraction, ReadStyle propertiesStyle)
            : base(abstraction)
        {
            Mode = AccessMode.Read;
            try
            {
                Read(true, propertiesStyle);
            }
            finally
            {
                Mode = AccessMode.Closed;
            }

            TagTypesOnDisk = TagTypes;
            GetTag(TagTypes.Id3v2, true);
        }

        public DffFile(IFileAbstraction abstraction)
            : this(abstraction, ReadStyle.Average)
        {
        }

        public override TagLib.Tag Tag => _tag;

        public override Properties Properties => _properties;

        public override void Save()
        {
            PreSave();

            Mode = AccessMode.Write;
            try
            {
                var hasExistingChunk = _id3ChunkOffset > 0 && _id3ChunkTotalSize > 0;
                var originalChunkTotalSize = hasExistingChunk ? _id3ChunkTotalSize : 0L;

                if (_tag == null || _tag.IsEmpty)
                {
                    if (hasExistingChunk)
                    {
                        RemoveBlock(_id3ChunkOffset, originalChunkTotalSize);
                        _frm8DataSize = (ulong)Math.Max(0L, (long)_frm8DataSize - originalChunkTotalSize);
                        Insert(ByteVector.FromULong(_frm8DataSize, true), 4, 8);
                    }

                    _id3ChunkOffset = 0;
                    _id3ChunkTotalSize = 0;
                    InvariantStartPosition = -1;
                    InvariantEndPosition = -1;
                }
                else
                {
                    var tagData = _tag.Render();
                    var chunk = new ByteVector();
                    chunk.Add(Id3ChunkIdentifier);
                    chunk.Add(ByteVector.FromULong((ulong)tagData.Count, true));
                    chunk.Add(tagData);

                    if (tagData.Count % 2 != 0)
                    {
                        chunk.Add((byte)0);
                    }

                    if (hasExistingChunk)
                    {
                        Insert(chunk, _id3ChunkOffset, originalChunkTotalSize);
                        _frm8DataSize = (ulong)((long)_frm8DataSize + chunk.Count - originalChunkTotalSize);
                        _id3ChunkTotalSize = chunk.Count;
                    }
                    else
                    {
                        var insertPos = _frm8DataSize <= (ulong)(Length - 12) ? 12L + (long)_frm8DataSize : Length;
                        var leadingPad = insertPos % 2 != 0 ? 1 : 0;
                        var payload = new ByteVector();

                        if (leadingPad == 1)
                        {
                            payload.Add((byte)0);
                        }

                        payload.Add(chunk);
                        Insert(payload, insertPos, 0);

                        _id3ChunkOffset = insertPos + leadingPad;
                        _id3ChunkTotalSize = chunk.Count;
                        _frm8DataSize = (ulong)((long)_frm8DataSize + payload.Count);
                    }

                    Insert(ByteVector.FromULong(_frm8DataSize, true), 4, 8);
                    InvariantStartPosition = _id3ChunkOffset;
                    InvariantEndPosition = _id3ChunkOffset + _id3ChunkTotalSize;
                }

                TagTypesOnDisk = _tag == null || _tag.IsEmpty ? TagTypes.None : TagTypes.Id3v2;
            }
            finally
            {
                Mode = AccessMode.Closed;
            }
        }

        public override void RemoveTags(TagTypes types)
        {
            if ((types & TagTypes.Id3v2) != TagTypes.None)
            {
                _tag = null;
            }
        }

        public override TagLib.Tag GetTag(TagTypes type, bool create)
        {
            if (type != TagTypes.Id3v2)
            {
                return null;
            }

            if (_tag == null && create)
            {
                _tag = new TagLib.Id3v2.Tag();
            }

            return _tag;
        }

        private void Read(bool readTags, ReadStyle style)
        {
            Seek(0);
            if (Length < 16 || ReadBlock(4) != Frm8Identifier)
            {
                throw new CorruptFileException("File does not begin with FRM8 identifier.");
            }

            _frm8DataSize = ReadBlock(8).ToULong(true);
            if (ReadBlock(4) != DsdIdentifier)
            {
                throw new CorruptFileException("FRM8 form type is not DSD.");
            }

            var frm8End = _frm8DataSize <= (ulong)(Length - 12) ? 12L + (long)_frm8DataSize : Length;
            var hasProp = false;
            var sampleRate = 0;
            var channels = 0;
            ByteVector compressionType = null;
            var audioDataSize = 0L;
            var dstFrameCount = 0u;
            var dstFrameRate = 0;

            var pos = 16L;
            while (TryReadChunkHeader(pos, frm8End, out var chunkId, out var chunkDataStart, out var chunkDataEnd, out var nextPos))
            {
                var chunkSize = chunkDataEnd - chunkDataStart;

                if (chunkId == PropIdentifier)
                {
                    if (chunkSize >= 4 && ReadBlock(4) == SndIdentifier)
                    {
                        hasProp = true;
                        var subPos = chunkDataStart + 4;
                        while (TryReadChunkHeader(subPos, chunkDataEnd, out var subId, out var subDataStart, out var subDataEnd, out var subNextPos))
                        {
                            var subSize = subDataEnd - subDataStart;

                            if (subId == FsIdentifier && subSize >= 4)
                            {
                                sampleRate = (int)ReadBlock(4).ToUInt(true);
                            }
                            else if (subId == ChnlIdentifier && subSize >= 2)
                            {
                                channels = ReadBlock(2).ToUShort(true);
                            }
                            else if (subId == CmprIdentifier && subSize >= 4)
                            {
                                compressionType = ReadBlock(4);
                            }

                            subPos = subNextPos;
                        }
                    }
                }
                else if (chunkId == DsdIdentifier)
                {
                    audioDataSize = chunkSize;
                }
                else if (chunkId == DstIdentifier)
                {
                    audioDataSize = chunkSize;
                    var subPos = chunkDataStart;
                    while (TryReadChunkHeader(subPos, chunkDataEnd, out var subId, out var subDataStart, out var subDataEnd, out var subNextPos))
                    {
                        var subSize = subDataEnd - subDataStart;

                        if (subId == FrteIdentifier && subSize >= 6)
                        {
                            dstFrameCount = ReadBlock(4).ToUInt(true);
                            dstFrameRate = ReadBlock(2).ToUShort(true);
                            break;
                        }

                        subPos = subNextPos;
                    }
                }
                else if (chunkId == Id3ChunkIdentifier)
                {
                    _id3ChunkOffset = pos;
                    _id3ChunkTotalSize = nextPos - pos;
                    InvariantStartPosition = _id3ChunkOffset;
                    InvariantEndPosition = _id3ChunkOffset + _id3ChunkTotalSize;

                    if (readTags && _tag == null && chunkSize >= 10)
                    {
                        Seek(chunkDataStart);
                        if (ReadBlock(3) == Id3Identifier)
                        {
                            _tag = new TagLib.Id3v2.Tag(this, chunkDataStart, style);
                        }
                    }
                }

                pos = nextPos;
            }

            if (style != ReadStyle.None)
            {
                if (!hasProp)
                {
                    throw new CorruptFileException("No PROP chunk available in DFF file.");
                }

                var isDst = (compressionType != null && compressionType == DstIdentifier) || (dstFrameCount > 0 && dstFrameRate > 0);
                var duration = TimeSpan.Zero;
                var bitrate = 0;

                if (isDst)
                {
                    duration = dstFrameRate > 0 && dstFrameCount > 0
                        ? TimeSpan.FromSeconds(dstFrameCount / (double)dstFrameRate)
                        : TimeSpan.Zero;

                    if (duration > TimeSpan.Zero && audioDataSize > 0)
                    {
                        bitrate = (int)(audioDataSize * 8.0 / duration.TotalSeconds / 1000.0);
                    }
                }
                else
                {
                    duration = sampleRate > 0 && channels > 0 && audioDataSize > 0
                        ? TimeSpan.FromSeconds(audioDataSize * 8.0 / (channels * (double)sampleRate))
                        : TimeSpan.Zero;

                    if (sampleRate > 0 && channels > 0)
                    {
                        bitrate = (int)((long)sampleRate * channels / 1000);
                    }
                }

                _properties = new Properties(
                    TimeSpan.Zero,
                    new DsdStreamHeader("DSDIFF Audio", duration, bitrate, sampleRate, channels, 1));
            }
            else
            {
                _properties = new Properties();
            }
        }

        private bool TryReadChunkHeader(long pos, long containerEnd, out ByteVector id, out long dataStart, out long dataEnd, out long nextPos)
        {
            id = null;
            dataStart = 0;
            dataEnd = 0;
            nextPos = containerEnd;

            if (pos + 12 > containerEnd)
            {
                return false;
            }

            Seek(pos);
            id = ReadBlock(4);
            var rawSize = ReadBlock(8).ToULong(true);
            dataStart = pos + 12;

            if (rawSize > (ulong)(containerEnd - dataStart))
            {
                return false;
            }

            var size = (long)rawSize;
            dataEnd = dataStart + size;
            var hasPad = size % 2 != 0 && dataEnd < containerEnd;
            nextPos = dataEnd + (hasPad ? 1L : 0L);

            return true;
        }
    }
}
