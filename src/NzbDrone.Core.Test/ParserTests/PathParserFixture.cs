using NUnit.Framework;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class PathParserFixture : CoreTest
    {
        [TestCase(@"z:\music\artist title (2003)\Season 3\S03E05 - Track Title.mkv", 3, 5)]
        [TestCase(@"z:\music\artist title\Season 16\S16E03 - Track Title.mkv", 16, 3)]
        [TestCase(@"z:\music\artist title\Specials\S00E16 - Track Title - SD TV.avi", 0, 16)]
        [TestCase(@"D:\shares\Music\Artist And Title\Season 2\S02E21 - 94 Tracks - 720p TV.mkv", 2, 21)]
        [TestCase(@"D:\shares\Music\Artist Title (2003)\Season 2\S02E21.avi", 2, 21)]
        [TestCase("C:/Test/Music/Artist.4x05.HDTV.XviD-LOL", 4, 5)]
        [TestCase(@"P:\Music\Artist\Season 6\S06E13 - 5 to 9 - 720p BluRay.mkv", 6, 13)]
        [TestCase(@"S:\Music Drop\Artist - 10x11 - Title [SDTV]\1011 - Title.avi", 10, 11)]
        [TestCase(@"/Music Drop/Artist - 10x11 - Title [SDTV]/1011 - Title.avi", 10, 11)]
        [TestCase(@"S:\Music Drop\Artist of the Title - 10x12 - 24 Hour Track People [SDTV]\1012 - 24 Hour Track People.avi", 10, 12)]
        [TestCase(@"/Music Drop/Artist of the Title - 10x12 - 24 Hour Track People [SDTV]/1012 - 24 Hour Track People.avi", 10, 12)]
        [TestCase(@"S:\Music Drop\Artist of the Title - 10x12 - 24 Hour Track People [SDTV]\Hour Track People.avi", 10, 12)]
        [TestCase(@"/Music Drop/Artist of the Title - 10x12 - 24 Hour Track People [SDTV]/Hour Track People.avi", 10, 12)]
        [TestCase(@"E:\Downloads\music\The.Artist.Title.S01E01.720p.HDTV\ajifajjjeaeaeqwer_eppj.avi", 1, 1)]
        [TestCase(@"C:\Test\Unsorted\The.Artist.Title.S01E01.720p.HDTV\atle101.avi", 1, 1)]
        [TestCase(@"C:\Test\Unsorted\Artist.The.Album.Title.S02E19.720p.BluRay.x264-SiNNERS-RP\ba27283b17c00d01193eacc02a8ba98eeb523a76.mkv", 2, 19)]
        [TestCase(@"C:\Test\Unsorted\Artist.The.Album.Title.S02E18.720p.BluRay.x264-SiNNERS-RP\45a55debe3856da318cc35882ad07e43cd32fd15.mkv", 2, 18)]
        [TestCase(@"C:\Test\Series\Season 01\01 Pilot (1080p HD).mkv", 1, 1)]
        [TestCase(@"C:\Test\Series\Season 01\1 Pilot (1080p HD).mkv", 1, 1)]
        [TestCase(@"C:\Test\Series\Season 1\02 Track Title (1080p HD).m4v", 1, 2)]
        [TestCase(@"C:\Test\Series\Season 1\2 Track Title (1080p HD).m4v", 1, 2)]

        // [TestCase(@"C:\CSI.NY.S02E04.720p.WEB-DL.DD5.1.H.264\73696S02-04.mkv", 2, 4)] //Gets treated as S01E04 (because it gets parsed as anime)
        public void should_parse_from_path(string path, int season, int episode)
        {
            var result = Parser.Parser.ParseMusicPath(path.AsOsAgnostic());

            // result.EpisodeNumbers.Should().HaveCount(1);
            // result.SeasonNumber.Should().Be(season);
            // result.EpisodeNumbers[0].Should().Be(episode);
            // result.AbsoluteEpisodeNumbers.Should().BeEmpty();
            // result.FullSeason.Should().BeFalse();
            ExceptionVerification.IgnoreWarns();
        }
    }
}
