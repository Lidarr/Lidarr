using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using FizzWare.NBuilder;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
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
        private Artist _artist;
        private string _folder;

        [SetUp]
        public void Setup()
        {
            _folder = @"C:\Test\Unsorted\Artist - Album".AsOsAgnostic();

            _artist = Builder<Artist>.CreateNew()
                                     .With(a => a.Path = @"C:\Test\Music\Artist".AsOsAgnostic())
                                     .Build();

            Mocker.SetConstant<IDiskScanService>(Mocker.Resolve<DiskScanService>());

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(_folder))
                  .Returns(true);

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<IFileInfo>>(), It.IsAny<IdentificationOverrides>(), It.IsAny<ImportDecisionMakerInfo>(), It.IsAny<ImportDecisionMakerConfig>()))
                  .Returns(new List<ImportDecision<LocalTrack>>());
        }

        private void GivenFiles(params string[] files)
        {
            foreach (var file in files)
            {
                FileSystem.AddFile(file, new MockFileData(string.Empty));
            }

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileInfos(_folder, true))
                  .Returns(files.Select(x => DiskProvider.GetFileInfo(x)).ToList());
        }

        [Test]
        public void should_not_include_files_in_extras_subfolder()
        {
            GivenFiles(Path.Combine(_folder, "01 - Track.flac"),
                       Path.Combine(_folder, "Extras", "01 - Bonus.flac"));

            Subject.GetMediaFiles(_folder, null, _artist, FilterFilesType.None, false);

            Mocker.GetMock<IMakeImportDecision>()
                  .Verify(v => v.GetImportDecisions(It.Is<List<IFileInfo>>(l => l.Count == 1 && l[0].Name == "01 - Track.flac"),
                                                    It.IsAny<IdentificationOverrides>(),
                                                    It.IsAny<ImportDecisionMakerInfo>(),
                                                    It.IsAny<ImportDecisionMakerConfig>()),
                          Times.Once());
        }

        [Test]
        public void should_not_include_excluded_files()
        {
            GivenFiles(Path.Combine(_folder, "01 - Track.flac"),
                       Path.Combine(_folder, "._01 - Track.flac"));

            Subject.GetMediaFiles(_folder, null, _artist, FilterFilesType.None, false);

            Mocker.GetMock<IMakeImportDecision>()
                  .Verify(v => v.GetImportDecisions(It.Is<List<IFileInfo>>(l => l.Count == 1 && l[0].Name == "01 - Track.flac"),
                                                    It.IsAny<IdentificationOverrides>(),
                                                    It.IsAny<ImportDecisionMakerInfo>(),
                                                    It.IsAny<ImportDecisionMakerConfig>()),
                          Times.Once());
        }

        [Test]
        public void should_include_files_when_folder_itself_is_named_extras()
        {
            _folder = @"C:\Test\Unsorted\Extras".AsOsAgnostic();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(_folder))
                  .Returns(true);

            GivenFiles(Path.Combine(_folder, "01 - Track.flac"),
                       Path.Combine(_folder, "CD1", "02 - Track.flac"));

            Subject.GetMediaFiles(_folder, null, _artist, FilterFilesType.None, false);

            Mocker.GetMock<IMakeImportDecision>()
                  .Verify(v => v.GetImportDecisions(It.Is<List<IFileInfo>>(l => l.Count == 2),
                                                    It.IsAny<IdentificationOverrides>(),
                                                    It.IsAny<ImportDecisionMakerInfo>(),
                                                    It.IsAny<ImportDecisionMakerConfig>()),
                          Times.Once());
        }
    }
}
