/* eslint max-params: 0 */
import { connect } from 'react-redux';
import { createSelector } from 'reselect';
import createArtistSelector from 'Store/Selectors/createArtistSelector';
import createTrackFileSelector from 'Store/Selectors/createTrackFileSelector';
import AlbumRow from './AlbumRow';

function createReleaseGroupsSelector() {
  return createSelector(
    (state, { id }) => id,
    (state) => state.trackFiles.items,
    (albumId, trackFiles) => {
      const releaseGroups = new Set();

      trackFiles.forEach((trackFile) => {
        if (trackFile.albumId === albumId && trackFile.releaseGroup) {
          releaseGroups.add(trackFile.releaseGroup);
        }
      });

      return Array.from(releaseGroups).sort((a, b) => a.localeCompare(b));
    }
  );
}

function createMapStateToProps() {
  return createSelector(
    createArtistSelector(),
    createTrackFileSelector(),
    createReleaseGroupsSelector(),
    (artist = {}, trackFile, releaseGroups) => {
      return {
        foreignArtistId: artist.foreignArtistId,
        artistMonitored: artist.monitored,
        trackFilePath: trackFile ? trackFile.path : null,
        releaseGroups
      };
    }
  );
}
export default connect(createMapStateToProps)(AlbumRow);
