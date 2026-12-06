using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;
using NzbDrone.Test.Common.AutoMoq;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class DsdTagLibFixture : CoreTest<AudioTagService>
    {
        private IDiskProvider _diskProvider;
        private AudioTag _testTags;

        [SetUp]
        public void Setup()
        {
            _diskProvider = Mocker.Resolve<IDiskProvider>(FileSystemType.Actual);

            Mocker.GetMock<IConfigService>()
                .Setup(x => x.WriteAudioTags)
                .Returns(WriteAudioTagsType.Sync);

            Mocker.GetMock<IConfigService>()
                .Setup(x => x.EmbedCoverArt)
                .Returns(true);

            var imageFile = GetTestPath("Files/Media/nin.png");
            var imageSize = _diskProvider.GetFileSize(imageFile);

            _testTags = Builder<AudioTag>.CreateNew()
                .With(x => x.Track = 2)
                .With(x => x.TrackCount = 12)
                .With(x => x.Disc = 1)
                .With(x => x.DiscCount = 2)
                .With(x => x.Media = "SACD")
                .With(x => x.Date = new DateTime(2019, 3, 1))
                .With(x => x.Year = 2019)
                .With(x => x.OriginalReleaseDate = new DateTime(2009, 4, 1))
                .With(x => x.OriginalYear = 2009)
                .With(x => x.Performers = new[] { "Performer1" })
                .With(x => x.AlbumArtists = new[] { "방탄소년단" })
                .With(x => x.Genres = new[] { "Jazz", "Classical" })
                .With(x => x.ImageFile = imageFile)
                .With(x => x.ImageSize = imageSize)
                .Build();
        }

        [TestCase(".dsf")]
        [TestCase(".DSF")]
        [TestCase(".dff")]
        [TestCase(".DFF")]
        public void should_recognize_dsd_extensions(string extension)
        {
            MediaFileExtensions.Extensions.Should().Contain(extension);
            MediaFileExtensions.GetQualityForExtension(extension).Should().Be(Quality.DSD);
        }

        [TestCase("01 - Track.dsf", "01 - Track")]
        [TestCase("01 - Track.dff", "01 - Track")]
        [TestCase("01 - Track.DSF", "01 - Track")]
        [TestCase("01 - Track.DFF", "01 - Track")]
        public void should_remove_dsd_file_extension(string filename, string expected)
        {
            Parser.Parser.RemoveFileExtension(filename).Should().Be(expected);
        }

        [TestCase(2822400, 2, 10)]
        [TestCase(5644800, 2, 5)]
        public void should_read_dsf_properties_and_mediainfo(int sampleRate, int channels, int seconds)
        {
            var path = Path.Combine(TempFolder, "track.dsf");
            var sampleCount = (ulong)sampleRate * (ulong)seconds;
            File.WriteAllBytes(path, CreateDsfBytes(sampleRate, channels, sampleCount));

            var tag = Subject.ReadAudioTag(path);

            tag.IsValid.Should().BeTrue();
            tag.Duration.Should().BeCloseTo(TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(10));
            tag.Quality.Quality.Should().Be(Quality.DSD);
            tag.Quality.QualityDetectionSource.Should().Be(QualityDetectionSource.TagLib);
            tag.MediaInfo.AudioFormat.Should().Be("DSF Audio");
            tag.MediaInfo.AudioSampleRate.Should().Be(sampleRate);
            tag.MediaInfo.AudioChannels.Should().Be(channels);
            tag.MediaInfo.AudioBits.Should().Be(1);
            tag.MediaInfo.AudioBitrate.Should().Be((int)((long)sampleRate * channels / 1000));

            MediaInfoFormatter.FormatAudioCodec(tag.MediaInfo).Should().Be("DSD");
            MediaInfoFormatter.FormatAudioBitsPerSample(tag.MediaInfo).Should().Be("1bit");
        }

        [Test]
        public void should_format_dsd64_sample_rate()
        {
            var path = Path.Combine(TempFolder, "dsd64.dsf");
            File.WriteAllBytes(path, CreateDsfBytes(2822400, 2, 2822400 * 5UL));

            var tag = Subject.ReadAudioTag(path);

            MediaInfoFormatter.FormatAudioSampleRate(tag.MediaInfo).Should().Be("2822.4kHz");
        }

        [Test]
        public void should_read_uncompressed_dff_properties_and_mediainfo()
        {
            var path = Path.Combine(TempFolder, "raw.dff");
            var sampleRate = 2822400;
            var channels = (ushort)2;
            var audioBytes = sampleRate * channels / 8; // 1 second of DSD64 stereo
            File.WriteAllBytes(path, CreateRawDffBytes(sampleRate, channels, audioBytes));

            var tag = Subject.ReadAudioTag(path);

            tag.IsValid.Should().BeTrue();
            tag.Duration.Should().BeCloseTo(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10));
            tag.Quality.Quality.Should().Be(Quality.DSD);
            tag.Quality.QualityDetectionSource.Should().Be(QualityDetectionSource.TagLib);
            tag.MediaInfo.AudioFormat.Should().Be("DSDIFF Audio");
            tag.MediaInfo.AudioSampleRate.Should().Be(sampleRate);
            tag.MediaInfo.AudioChannels.Should().Be(channels);
            tag.MediaInfo.AudioBits.Should().Be(1);
            tag.MediaInfo.AudioBitrate.Should().Be(5644);

            MediaInfoFormatter.FormatAudioCodec(tag.MediaInfo).Should().Be("DSD");
            MediaInfoFormatter.FormatAudioBitsPerSample(tag.MediaInfo).Should().Be("1bit");
            MediaInfoFormatter.FormatAudioSampleRate(tag.MediaInfo).Should().Be("2822.4kHz");
        }

        [Test]
        public void should_read_dst_compressed_dff_properties_and_mediainfo()
        {
            var path = Path.Combine(TempFolder, "dst.dff");
            var sampleRate = 2822400;
            var channels = (ushort)2;
            var frameCount = 750u;
            var frameRate = (ushort)75; // 10 seconds
            var dstPayloadBytes = 375000;
            File.WriteAllBytes(path, CreateDstDffBytes(sampleRate, channels, frameCount, frameRate, dstPayloadBytes));

            var tag = Subject.ReadAudioTag(path);

            tag.IsValid.Should().BeTrue();
            tag.Duration.Should().BeCloseTo(TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(10));
            tag.Quality.Quality.Should().Be(Quality.DSD);
            tag.Quality.QualityDetectionSource.Should().Be(QualityDetectionSource.TagLib);
            tag.MediaInfo.AudioFormat.Should().Be("DSDIFF Audio");
            tag.MediaInfo.AudioSampleRate.Should().Be(sampleRate);
            tag.MediaInfo.AudioChannels.Should().Be(channels);
            tag.MediaInfo.AudioBits.Should().Be(1);
            tag.MediaInfo.AudioBitrate.Should().BeGreaterThan(0);
        }

        [TestCase("track.dsf")]
        [TestCase("track.dff")]
        public void should_round_trip_full_audiotag_on_untagged_file(string fileName)
        {
            var path = CreateTempFile(fileName);

            _testTags.Write(path);

            var written = Subject.ReadAudioTag(path);

            written.IsValid.Should().BeTrue();
            written.Title.Should().Be(_testTags.Title);
            written.Performers.Should().BeEquivalentTo(_testTags.Performers);
            written.AlbumArtists.Should().BeEquivalentTo(_testTags.AlbumArtists);
            written.Track.Should().Be(_testTags.Track);
            written.TrackCount.Should().Be(_testTags.TrackCount);
            written.Album.Should().Be(_testTags.Album);
            written.Disc.Should().Be(_testTags.Disc);
            written.DiscCount.Should().Be(_testTags.DiscCount);
            written.Media.Should().Be(_testTags.Media);
            written.Date.Should().Be(_testTags.Date);
            written.Year.Should().Be(_testTags.Year);
            written.OriginalReleaseDate.Should().Be(new DateTime(2009, 1, 1));
            written.OriginalYear.Should().Be(_testTags.OriginalYear);
            written.Publisher.Should().Be(_testTags.Publisher);
            written.Genres.Should().BeEquivalentTo(_testTags.Genres);
            written.ImageSize.Should().Be(_testTags.ImageSize);
            written.MusicBrainzReleaseCountry.Should().Be(_testTags.MusicBrainzReleaseCountry);
            written.MusicBrainzReleaseStatus.Should().Be(_testTags.MusicBrainzReleaseStatus);
            written.MusicBrainzReleaseType.Should().Be(_testTags.MusicBrainzReleaseType);
            written.MusicBrainzReleaseId.Should().Be(_testTags.MusicBrainzReleaseId);
            written.MusicBrainzArtistId.Should().Be(_testTags.MusicBrainzArtistId);
            written.MusicBrainzReleaseArtistId.Should().Be(_testTags.MusicBrainzReleaseArtistId);
            written.MusicBrainzReleaseGroupId.Should().Be(_testTags.MusicBrainzReleaseGroupId);
            written.MusicBrainzTrackId.Should().Be(_testTags.MusicBrainzTrackId);
            written.MusicBrainzRecordingId.Should().Be(_testTags.MusicBrainzRecordingId);
            written.MusicBrainzAlbumComment.Should().Be(_testTags.MusicBrainzAlbumComment);

            VerifyContainerSizes(path);
        }

        [TestCase("track.dsf")]
        [TestCase("track.dff")]
        public void should_remove_musicbrainz_tags_cleanly(string fileName)
        {
            var path = CreateTempFile(fileName);

            _testTags.Write(path);
            var sizeWithAllTags = new FileInfo(path).Length;

            Subject.RemoveMusicBrainzTags(path);

            var sizeAfterRemove = new FileInfo(path).Length;
            sizeAfterRemove.Should().BeLessOrEqualTo(sizeWithAllTags);

            var tag = Subject.ReadAudioTag(path);
            tag.IsValid.Should().BeTrue();
            tag.Title.Should().Be(_testTags.Title);
            tag.MusicBrainzReleaseCountry.Should().BeNull();
            tag.MusicBrainzReleaseStatus.Should().BeNull();
            tag.MusicBrainzReleaseType.Should().BeNull();
            tag.MusicBrainzReleaseId.Should().BeNull();
            tag.MusicBrainzArtistId.Should().BeNull();
            tag.MusicBrainzReleaseArtistId.Should().BeNull();
            tag.MusicBrainzReleaseGroupId.Should().BeNull();
            tag.MusicBrainzTrackId.Should().BeNull();
            tag.MusicBrainzRecordingId.Should().BeNull();
            tag.MusicBrainzAlbumComment.Should().BeNull();

            VerifyContainerSizes(path);
        }

        [TestCase("track.dsf")]
        [TestCase("track.dff")]
        public void should_shrink_file_cleanly_when_replacing_with_smaller_tag(string fileName)
        {
            var path = CreateTempFile(fileName);

            _testTags.Write(path);
            var sizeWithAllTags = new FileInfo(path).Length;

            using (var file = TagLib.File.Create(path))
            {
                file.RemoveTags(TagLib.TagTypes.Id3v2);
                var smallerTag = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
                smallerTag.Title = "Shrunk Title";
                file.Save();
            }

            var sizeAfterShrink = new FileInfo(path).Length;
            sizeAfterShrink.Should().BeLessThan(sizeWithAllTags);

            var tag = Subject.ReadAudioTag(path);
            tag.IsValid.Should().BeTrue();
            tag.Title.Should().Be("Shrunk Title");
            tag.ImageSize.Should().Be(0);

            VerifyContainerSizes(path);
        }

        [TestCase("track.dsf")]
        [TestCase("track.dff")]
        public void should_remove_all_tags_cleanly_and_idempotently(string fileName)
        {
            var path = CreateTempFile(fileName);
            var originalLength = new FileInfo(path).Length;

            _testTags.Write(path);
            new FileInfo(path).Length.Should().BeGreaterThan(originalLength);

            Subject.RemoveAllTags(path);

            new FileInfo(path).Length.Should().Be(originalLength);
            VerifyContainerSizes(path);

            var afterFirstRemoval = Subject.ReadAudioTag(path);
            afterFirstRemoval.IsValid.Should().BeTrue();
            afterFirstRemoval.Title.Should().BeNull();
            afterFirstRemoval.MusicBrainzTrackId.Should().BeNull();

            // Second removal on already-untagged file should remain valid and unchanged
            Subject.RemoveAllTags(path);

            new FileInfo(path).Length.Should().Be(originalLength);
            VerifyContainerSizes(path);

            var afterSecondRemoval = Subject.ReadAudioTag(path);
            afterSecondRemoval.IsValid.Should().BeTrue();
        }

        [Test]
        public void should_handle_odd_length_id3_payload_padding_in_dff()
        {
            var path = CreateTempFile("odd.dff");

            // Write two titles differing by 1 ASCII byte so at least one produces an odd ID3 payload
            var firstTag = new AudioTag { Title = "A" };
            firstTag.Write(path);
            VerifyContainerSizes(path);

            var secondTag = new AudioTag { Title = "AB" };
            secondTag.Write(path);
            VerifyContainerSizes(path);

            var readBack = Subject.ReadAudioTag(path);
            readBack.IsValid.Should().BeTrue();
            readBack.Title.Should().Be("AB");
        }

        [TestCase("corrupt.dsf", "DSD ")]
        [TestCase("corrupt.dff", "FRM8")]
        public void should_handle_corrupt_dsd_files_gracefully(string fileName, string prefix)
        {
            var path = Path.Combine(TempFolder, fileName);
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes(prefix + "TRUNCATED"));

            var tag = Subject.ReadAudioTag(path);

            tag.IsValid.Should().BeFalse();
            tag.Quality.Quality.Should().Be(Quality.DSD);
            tag.MediaInfo.Should().NotBeNull();

            ExceptionVerification.ExpectedWarns(1);
        }

        private string CreateTempFile(string fileName)
        {
            var path = Path.Combine(TempFolder, fileName);
            var bytes = Path.GetExtension(fileName).Equals(".dsf", StringComparison.OrdinalIgnoreCase)
                ? CreateDsfBytes(2822400, 2, 2822400 * 5UL)
                : CreateRawDffBytes(2822400, 2, 2822400 * 2 / 8);

            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static void VerifyContainerSizes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var extension = Path.GetExtension(path);

            if (extension.Equals(".dsf", StringComparison.OrdinalIgnoreCase))
            {
                var headerFileSize = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(12, 8));
                var metadataOffset = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(20, 8));
                headerFileSize.Should().Be((ulong)bytes.Length);

                if (metadataOffset > 0)
                {
                    Encoding.ASCII.GetString(bytes, (int)metadataOffset, 3).Should().Be("ID3");
                }
            }
            else
            {
                var frm8DataSize = BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(4, 8));
                frm8DataSize.Should().Be((ulong)(bytes.Length - 12));
                (bytes.Length % 2).Should().Be(0);
            }
        }

        private static byte[] CreateDsfBytes(int sampleRate, int channels, ulong sampleCount)
        {
            var audioDataBytes = 4096 * channels;
            const ulong dsdChunkSize = 28;
            const ulong fmtChunkSize = 52;
            var dataChunkSize = 12UL + (ulong)audioDataBytes;
            var totalSize = dsdChunkSize + fmtChunkSize + dataChunkSize;

            using (var ms = new MemoryStream())
            {
                using (var writer = new BinaryWriter(ms, Encoding.ASCII))
                {
                    // DSD chunk
                    writer.Write(Encoding.ASCII.GetBytes("DSD "));
                    writer.Write(dsdChunkSize);
                    writer.Write(totalSize);
                    writer.Write(0UL); // metadata offset

                    // fmt chunk
                    writer.Write(Encoding.ASCII.GetBytes("fmt "));
                    writer.Write(fmtChunkSize);
                    writer.Write(1u); // version
                    writer.Write(0u); // format id = DSD raw
                    writer.Write((uint)channels); // channel type
                    writer.Write((uint)channels); // channel num
                    writer.Write((uint)sampleRate);
                    writer.Write(1u); // bits per sample
                    writer.Write(sampleCount);
                    writer.Write(4096u); // block size per channel
                    writer.Write(0u); // reserved

                    // data chunk
                    writer.Write(Encoding.ASCII.GetBytes("data"));
                    writer.Write(dataChunkSize);
                    writer.Write(new byte[audioDataBytes]);

                    return ms.ToArray();
                }
            }
        }

        private static byte[] CreateRawDffBytes(int sampleRate, ushort channels, int audioDataBytes)
        {
            var propPayload = BuildPropChunk(sampleRate, channels, "DSD ", "not compressed");
            var innerSize = 16 + propPayload.Length + 12 + audioDataBytes + (audioDataBytes % 2);

            using (var ms = new MemoryStream())
            {
                WriteChunkHeader(ms, "FRM8", (ulong)(4 + innerSize));
                ms.Write(Encoding.ASCII.GetBytes("DSD "));

                WriteChunkHeader(ms, "FVER", 4);
                WriteUInt32BigEndian(ms, 0x01050000);

                ms.Write(propPayload);

                WriteChunkHeader(ms, "DSD ", (ulong)audioDataBytes);
                ms.Write(new byte[audioDataBytes]);
                if (audioDataBytes % 2 != 0)
                {
                    ms.WriteByte(0);
                }

                return ms.ToArray();
            }
        }

        private static byte[] CreateDstDffBytes(int sampleRate, ushort channels, uint frameCount, ushort frameRate, int dstFramePayloadBytes)
        {
            var propPayload = BuildPropChunk(sampleRate, channels, "DST ", "DST");
            var dstSubChunkSize = 12 + 6 + 12 + dstFramePayloadBytes + (dstFramePayloadBytes % 2);
            var innerSize = 16 + propPayload.Length + 12 + dstSubChunkSize;

            using (var ms = new MemoryStream())
            {
                WriteChunkHeader(ms, "FRM8", (ulong)(4 + innerSize));
                ms.Write(Encoding.ASCII.GetBytes("DSD "));

                WriteChunkHeader(ms, "FVER", 4);
                WriteUInt32BigEndian(ms, 0x01050000);

                ms.Write(propPayload);

                WriteChunkHeader(ms, "DST ", (ulong)dstSubChunkSize);
                WriteChunkHeader(ms, "FRTE", 6);
                WriteUInt32BigEndian(ms, frameCount);
                WriteUInt16BigEndian(ms, frameRate);

                WriteChunkHeader(ms, "DSTF", (ulong)dstFramePayloadBytes);
                ms.Write(new byte[dstFramePayloadBytes]);
                if (dstFramePayloadBytes % 2 != 0)
                {
                    ms.WriteByte(0);
                }

                return ms.ToArray();
            }
        }

        private static byte[] BuildPropChunk(int sampleRate, ushort channels, string compressionId, string compressionName)
        {
            using (var sub = new MemoryStream())
            {
                // FS
                WriteChunkHeader(sub, "FS  ", 4);
                WriteUInt32BigEndian(sub, (uint)sampleRate);

                // CHNL
                var chnlSize = (ulong)(2 + (channels * 4));
                WriteChunkHeader(sub, "CHNL", chnlSize);
                WriteUInt16BigEndian(sub, channels);
                for (var i = 0; i < channels; i++)
                {
                    sub.Write(Encoding.ASCII.GetBytes(i == 0 ? "SLFT" : "SRGT"));
                }

                // CMPR (includes odd-length pstring padding test)
                var nameBytes = Encoding.ASCII.GetBytes(compressionName);
                var cmprSize = 4 + 1 + nameBytes.Length;
                WriteChunkHeader(sub, "CMPR", (ulong)cmprSize);
                sub.Write(Encoding.ASCII.GetBytes(compressionId));
                sub.WriteByte((byte)nameBytes.Length);
                sub.Write(nameBytes);
                if (cmprSize % 2 != 0)
                {
                    sub.WriteByte(0);
                }

                var subBytes = sub.ToArray();
                using (var prop = new MemoryStream())
                {
                    WriteChunkHeader(prop, "PROP", (ulong)(4 + subBytes.Length));
                    prop.Write(Encoding.ASCII.GetBytes("SND "));
                    prop.Write(subBytes);
                    return prop.ToArray();
                }
            }
        }

        private static void WriteChunkHeader(Stream stream, string id, ulong size)
        {
            stream.Write(Encoding.ASCII.GetBytes(id));
            var buffer = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(buffer, size);
            stream.Write(buffer);
        }

        private static void WriteUInt32BigEndian(Stream stream, uint value)
        {
            var buffer = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
            stream.Write(buffer);
        }

        private static void WriteUInt16BigEndian(Stream stream, ushort value)
        {
            var buffer = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
            stream.Write(buffer);
        }
    }
}
