using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.TrackImport;
using NzbDrone.Core.MediaFiles.TrackImport.Manual;
using NzbDrone.Core.Music;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.TrackImport.Manual
{
    [TestFixture]
    public class ManualImportServiceFixture : FileSystemTest<ManualImportService>
    {
        private string _folder;
        private List<IFileInfo> _importedFiles;

        [SetUp]
        public void Setup()
        {
            _folder = @"C:\Test\Artist - Album".AsOsAgnostic();
            _importedFiles = new List<IFileInfo>();

            FileSystem.AddDirectory(_folder);

            Mocker.SetConstant<IDiskScanService>(Mocker.Resolve<DiskScanService>());

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<IFileInfo>>(), It.IsAny<IdentificationOverrides>(), It.IsAny<ImportDecisionMakerInfo>(), It.IsAny<ImportDecisionMakerConfig>()))
                  .Callback<List<IFileInfo>, IdentificationOverrides, ImportDecisionMakerInfo, ImportDecisionMakerConfig>((files, overrides, info, config) => _importedFiles = files)
                  .Returns(new List<ImportDecision<LocalTrack>>());
        }

        private string GivenFile(string relativePath)
        {
            var path = System.IO.Path.Combine(_folder, relativePath.AsOsAgnostic());

            FileSystem.AddFile(path, new MockFileData("data"));

            return path;
        }

        [Test]
        public void should_not_list_files_in_extras_folder()
        {
            var track = GivenFile("01 Track.flac");

            GivenFile(@"Extras\Bonus Track.flac");

            Subject.GetMediaFiles(_folder, null, new Artist(), FilterFilesType.None, false);

            _importedFiles.Select(x => x.FullName).Should().BeEquivalentTo(new[] { track });
        }

        [Test]
        public void should_list_files_in_disc_subfolders()
        {
            var disc1 = GivenFile(@"CD1\01 Track.flac");
            var disc2 = GivenFile(@"CD2\01 Track.flac");

            Subject.GetMediaFiles(_folder, null, new Artist(), FilterFilesType.None, false);

            _importedFiles.Select(x => x.FullName).Should().BeEquivalentTo(new[] { disc1, disc2 });
        }
    }
}
