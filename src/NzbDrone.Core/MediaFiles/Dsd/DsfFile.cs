using System;
using TagLib;
using TagLib.Id3v2;

namespace NzbDrone.Core.MediaFiles.Dsd
{
    public class DsfFile : TagLib.File
    {
        private const int StreamHeaderSize = 52;

        private static readonly ReadOnlyByteVector FileIdentifier = "DSD ";
        private static readonly ReadOnlyByteVector FormatIdentifier = "fmt ";
        private static readonly ReadOnlyByteVector DataIdentifier = "data";
        private static readonly ReadOnlyByteVector Id3Identifier = "ID3";

        private TagLib.Id3v2.Tag _tag;
        private Properties _properties;
        private ulong _fileSize;
        private long _metadataOffset;
        private long _tagStart;
        private long _tagEnd;

        public DsfFile(string path, ReadStyle propertiesStyle)
            : this(new LocalFileAbstraction(path), propertiesStyle)
        {
        }

        public DsfFile(string path)
            : this(path, ReadStyle.Average)
        {
        }

        public DsfFile(IFileAbstraction abstraction, ReadStyle propertiesStyle)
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

        public DsfFile(IFileAbstraction abstraction)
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
                var hasExistingTag = _tagStart > 0 && _tagEnd > _tagStart;
                var originalTagLength = hasExistingTag ? _tagEnd - _tagStart : 0L;

                if (_tag == null || _tag.IsEmpty)
                {
                    if (hasExistingTag)
                    {
                        RemoveBlock(_tagStart, originalTagLength);
                        Insert(ByteVector.FromULong(0, false), 20, 8);
                        Insert(ByteVector.FromULong((ulong)Length, false), 12, 8);
                    }
                    else if (_metadataOffset != 0)
                    {
                        Insert(ByteVector.FromULong(0, false), 20, 8);
                        Insert(ByteVector.FromULong((ulong)Length, false), 12, 8);
                    }

                    _tagStart = 0;
                    _tagEnd = 0;
                    _metadataOffset = 0;
                    _fileSize = (ulong)Length;
                    InvariantStartPosition = -1;
                    InvariantEndPosition = -1;
                }
                else
                {
                    var data = _tag.Render();

                    if (hasExistingTag)
                    {
                        Insert(data, _tagStart, originalTagLength);
                    }
                    else
                    {
                        _tagStart = Length;
                        Insert(data, _tagStart, 0);
                        Insert(ByteVector.FromULong((ulong)_tagStart, false), 20, 8);
                    }

                    _tagEnd = _tagStart + data.Count;
                    _metadataOffset = _tagStart;
                    _fileSize = (ulong)Length;
                    Insert(ByteVector.FromULong(_fileSize, false), 12, 8);

                    InvariantStartPosition = _tagStart;
                    InvariantEndPosition = _tagEnd;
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
            if (Length < 28 || ReadBlock(4) != FileIdentifier)
            {
                throw new CorruptFileException("File does not begin with DSF identifier.");
            }

            var rawDsdChunkSize = ReadBlock(8).ToULong(false);
            if (rawDsdChunkSize < 28 || rawDsdChunkSize > (ulong)long.MaxValue)
            {
                throw new CorruptFileException("Invalid DSF header chunk size.");
            }

            var dsdChunkSize = (long)rawDsdChunkSize;
            _fileSize = ReadBlock(8).ToULong(false);

            var rawMetadataOffset = ReadBlock(8).ToULong(false);
            _metadataOffset = rawMetadataOffset <= (ulong)long.MaxValue ? (long)rawMetadataOffset : 0L;

            if (style != ReadStyle.None)
            {
                var fmtPos = -1L;
                if (dsdChunkSize + StreamHeaderSize <= Length)
                {
                    Seek(dsdChunkSize);
                    if (ReadBlock(4) == FormatIdentifier)
                    {
                        fmtPos = dsdChunkSize;
                    }
                }

                if (fmtPos == -1)
                {
                    fmtPos = Find(FormatIdentifier, dsdChunkSize);
                }

                if (fmtPos == -1 || fmtPos + StreamHeaderSize > Length)
                {
                    throw new CorruptFileException("No Format chunk available in DSF file.");
                }

                Seek(fmtPos);
                var headerBlock = ReadBlock(StreamHeaderSize);
                var rawFmtChunkSize = headerBlock.Mid(4, 8).ToULong(false);
                var fmtChunkSize = rawFmtChunkSize >= StreamHeaderSize && rawFmtChunkSize <= (ulong)long.MaxValue
                    ? (long)rawFmtChunkSize
                    : StreamHeaderSize;

                var formatId = headerBlock.Mid(16, 4).ToUInt(false);
                var channels = (int)headerBlock.Mid(24, 4).ToUInt(false);
                var sampleRate = (int)headerBlock.Mid(28, 4).ToUInt(false);
                var rawBitsPerSample = (int)headerBlock.Mid(32, 4).ToUInt(false);
                var sampleCount = headerBlock.Mid(36, 8).ToULong(false);

                var bitsPerSample = rawBitsPerSample == 8 || rawBitsPerSample == 1 ? 1 : rawBitsPerSample;
                var duration = sampleRate > 0 && sampleCount > 0
                    ? TimeSpan.FromSeconds(sampleCount / (double)sampleRate)
                    : TimeSpan.Zero;

                var audioDataLength = 0L;
                var dataPos = fmtPos + fmtChunkSize;
                if (dataPos + 12 <= Length)
                {
                    Seek(dataPos);
                    var dataHeader = ReadBlock(12);
                    if (dataHeader.StartsWith(DataIdentifier))
                    {
                        var dataChunkSize = dataHeader.Mid(4, 8).ToULong(false);
                        if (dataChunkSize >= 12 && dataChunkSize <= (ulong)long.MaxValue)
                        {
                            audioDataLength = (long)dataChunkSize - 12;
                        }
                    }
                }

                var bitrate = 0;
                if (formatId == 0 && sampleRate > 0 && channels > 0)
                {
                    bitrate = (int)((long)sampleRate * channels / 1000);
                }
                else if (audioDataLength > 0 && duration > TimeSpan.Zero)
                {
                    bitrate = (int)(audioDataLength * 8.0 / duration.TotalSeconds / 1000.0);
                }

                _properties = new Properties(
                    TimeSpan.Zero,
                    new DsdStreamHeader("DSF Audio", duration, bitrate, sampleRate, channels, bitsPerSample));
            }
            else
            {
                _properties = new Properties();
            }

            if (_metadataOffset >= 28 && _metadataOffset + 10 <= Length)
            {
                Seek(_metadataOffset);
                var id3Header = ReadBlock(10);
                if (id3Header.StartsWith(Id3Identifier))
                {
                    var footerSize = (id3Header[5] & 0x10) != 0 ? 10L : 0L;
                    var tagSize = 10L + SynchData.ToUInt(id3Header.Mid(6, 4)) + footerSize;

                    _tagStart = _metadataOffset;
                    _tagEnd = Math.Min(_metadataOffset + tagSize, Length);
                    InvariantStartPosition = _tagStart;
                    InvariantEndPosition = _tagEnd;

                    if (readTags && _tag == null)
                    {
                        _tag = new TagLib.Id3v2.Tag(this, _tagStart, style);
                    }
                }
            }
        }
    }
}
