const assert = require('node:assert/strict');
const { describe, it } = require('node:test');
const { enableBatching } = require('redux-batched-actions');
const createModuleLoader = require('./createModuleLoader.cjs');

function createHarness() {
  const requests = [];
  const load = createModuleLoader({
    'Utilities/createAjaxRequest': (options) => {
      const request = { options, abortCount: 0 };
      requests.push(request);

      return {
        request: {
          done: (callback) => {
            request.resolve = (data) => {
              request.transportComplete = true;
              callback(data);
            };
          },
          fail: (callback) => {
            request.reject = (error) => {
              request.transportComplete = true;
              callback(error);
            };
          }
        },
        abortRequest: () => {
          if (request.transportComplete) {
            return;
          }

          request.abortCount++;
          request.reject({ aborted: true });
        }
      };
    },
    'react-redux': { connect: (mapState) => (component) => {
      component.mapState = mapState;
      return component;
    } },
    'Commands/commandNames': {},
    'Store/Actions/albumActions': {},
    'Store/Actions/artistActions': {},
    'Store/Actions/commandActions': {},
    'Store/Actions/queueActions': {},
    'Store/Actions/trackFileActions': {},
    'Store/Selectors/createAllArtistSelector': () => () => [],
    'Store/Selectors/createCommandsSelector': () => () => [],
    'Store/Selectors/createArtistSelector': () => (state) => state.artist,
    'Store/Selectors/createClientSideCollectionSelector': (section) => (state) => state[section],
    'Store/Selectors/createDimensionsSelector': () => () => ({}),
    'Store/Selectors/createUISettingsSelector': () => () => ({}),
    'Utilities/Command': {},
    'Utilities/pagePopulator': { registerPagePopulator: () => {}, unregisterPagePopulator: () => {} },
    './ArtistDetails': () => null,
    './ArtistDetailsSeason': () => null
  });
  const createFetchHandler = load('Store/Actions/Creators/createFetchHandler.js').default;
  const createHandleActions = load('Store/Actions/Creators/createHandleActions.js').default;
  const initial = () => ({ items: [], isFetching: false, isPopulated: false, error: null });
  const sections = ['albums', 'trackFiles', 'queue'];
  const reducers = Object.fromEntries(sections.map((section) => [section, enableBatching(createHandleActions({}, initial(), section))]));
  let state = Object.fromEntries(sections.map((section) => [section, initial()]));
  let dispatchCount = 0;
  const dispatch = (action) => {
    dispatchCount++;
    state = Object.fromEntries(sections.map((section) => [section, reducers[section](state[section], action)]));
  };
  const fetch = (section, payload) => createFetchHandler(section, `/${section}`)(() => state, payload, dispatch);
  const clear = (section) => {
    state = { ...state, [section]: initial() };
  };
  const Connector = load('Artist/Details/ArtistDetailsConnector.js').default;
  const connector = new Connector({
    id: 1,
    fetchAlbums: (payload) => fetch('albums', payload),
    fetchTrackFiles: (payload) => fetch('trackFiles', payload),
    fetchQueueDetails: (payload) => fetch('queue', payload),
    clearAlbums: () => clear('albums'),
    clearTrackFiles: () => clear('trackFiles'),
    clearQueueDetails: () => clear('queue')
  });

  return {
    load, requests, fetch, connector,
    get state() {
      return state;
    },
    get dispatchCount() {
      return dispatchCount;
    },
    navigate(id, extra = {}) {
      const previous = connector.props;
      connector.props = { ...previous, id, ...extra };
      connector.componentDidUpdate(previous);
    }
  };
}

const alpha = { id: 10, artistId: 1, title: 'Alpha Album', albumType: 'Album' };
const beta = { id: 20, artistId: 2, title: 'Beta Album', albumType: 'Album' };

describe('artist detail request ownership', () => {
  for (const completion of ['success', 'failure']) {
    for (const order of ['before', 'after']) {
      it(`ignores an old ${completion} ${order} the new artist finishes`, () => {
        const h = createHarness();
        h.connector.componentDidMount();
        h.navigate(2);
        const old = h.requests.slice(0, 3);
        const current = h.requests.slice(3);
        const finishOld = () => old.forEach((request) => (completion === 'success' ? request.resolve([alpha]) : request.reject({ status: 500 })));

        if (order === 'before') {
          finishOld();
          assert.equal(h.state.albums.isFetching, true);
          assert.equal(h.state.albums.error, null);
        }

        current.forEach((request) => request.resolve([beta]));
        if (order === 'after') {
          finishOld();
        }

        for (const section of ['albums', 'trackFiles', 'queue']) {
          assert.deepEqual(h.state[section].items, [beta]);
          assert.equal(h.state[section].isPopulated, true);
          assert.equal(h.state[section].error, null);
        }
        old.forEach((request) => assert.equal(request.abortCount, 1));
      });
    }
  }

  it('ignores callbacks already queued when the underlying abort is too late', () => {
    const h = createHarness();
    h.connector.populate();
    // Simulate an XHR that has completed but whose deferred callbacks have not run.
    // The test transport still invokes them after cancellation, including failures.
    h.requests.forEach((request) => {
      request.transportComplete = true;
    });
    h.navigate(2);
    const count = h.dispatchCount;
    h.requests.slice(0, 3).forEach((request) => {
      request.resolve([alpha]);
      request.reject({ status: 500 });
    });
    assert.equal(h.dispatchCount, count);
  });

  it('cancels a previous refresh for the same artist', () => {
    const h = createHarness();
    h.connector.populate();
    h.connector.populate();
    h.requests[3].resolve([beta]);
    h.requests[0].resolve([alpha]);
    assert.deepEqual(h.state.albums.items, [beta]);
  });

  it('cancels and clears all artist requests on unmount', () => {
    const h = createHarness();
    h.connector.componentDidMount();
    h.connector.componentWillUnmount();
    const count = h.dispatchCount;
    h.requests.forEach((request) => {
      assert.equal(request.abortCount, 1);
      request.resolve([alpha]);
      request.reject({ status: 500 });
    });
    assert.equal(h.dispatchCount, count);
    assert.deepEqual(h.state.albums.items, []);
    assert.equal(h.state.albums.isFetching, false);
    assert.equal(h.state.albums.isPopulated, false);
  });

  it('only populates once when navigation coincides with refresh completion', () => {
    const h = createHarness();
    h.connector.props = { ...h.connector.props, isArtistRefreshing: true };
    h.connector.populate();
    h.navigate(2, { isArtistRefreshing: false });
    assert.equal(h.requests.length, 6);
    assert(h.requests.slice(3).every((request) => request.options.data.artistId === 2));
  });
});

describe('fetch cancellation', () => {
  it('preserves normal success and does not clear a completed result', () => {
    const h = createHarness();
    const cancel = h.fetch('albums', { artistId: 1 });
    h.requests[0].resolve([alpha]);
    const count = h.dispatchCount;
    cancel();
    assert.equal(h.dispatchCount, count);
    assert.equal(h.requests[0].abortCount, 0);
    assert.deepEqual(h.state.albums.items, [alpha]);
  });

  it('preserves a normal error', () => {
    const h = createHarness();
    h.fetch('albums', { artistId: 1 });
    const error = { status: 500 };
    h.requests[0].reject(error);
    assert.equal(h.state.albums.error, error);
    assert.equal(h.state.albums.isFetching, false);
  });

  it('resets loading on cancellation and is idempotent', () => {
    const h = createHarness();
    const cancel = h.fetch('albums', { artistId: 1 });
    cancel();
    const count = h.dispatchCount;
    cancel();
    assert.equal(h.dispatchCount, count);
    assert.equal(h.requests[0].abortCount, 1);
    assert.equal(h.state.albums.isFetching, false);
    assert.equal(h.state.albums.isPopulated, false);
    assert.equal(h.state.albums.error, null);
  });

  it('keeps independent item requests and other sections independent', () => {
    const h = createHarness();
    h.fetch('albums', { id: 10 });
    h.fetch('albums', { id: 20 });
    const cancel = h.fetch('trackFiles', { artistId: 1 });
    cancel();
    h.requests[1].resolve(beta);
    h.requests[0].resolve(alpha);
    assert.deepEqual(h.state.albums.items.map((item) => item.id).sort(), [10, 20]);
  });
});

it('filters album rows by both the selected artist and album type', () => {
  const h = createHarness();
  const Connector = h.load('Artist/Details/ArtistDetailsSeasonConnector.js').default;
  const select = Connector.mapState();
  const result = select({
    artist: { id: 2, monitored: true },
    albums: { items: [alpha, beta, { ...beta, id: 21, albumType: 'EP' }] }
  }, { label: 'Album' });
  assert.deepEqual(result.items, [beta]);
});

it('returns queue cancellation for explicit and remembered parameters', () => {
  const cancel = () => {};
  const received = [];
  const load = createModuleLoader({
    'Components/Icon': () => null,
    'Helpers/Props': { filterBuilderTypes: {}, filterBuilderValueTypes: {}, icons: {}, sortDirections: {} },
    'Store/thunks': { createThunk: () => () => {}, handleThunks: (handlers) => handlers },
    'Utilities/createAjaxRequest': () => {},
    'Utilities/String/translate': (key) => key,
    './Creators/createFetchHandler': () => (getState, params) => {
      received.push(params);
      return cancel;
    },
    './Creators/createServerSideCollectionHandlers': () => ({})
  });
  const actions = load('Store/Actions/queueActions.js');
  const fetch = actions.actionHandlers[actions.FETCH_QUEUE_DETAILS];
  const params = { artistId: 2 };
  const getState = () => ({ queue: { details: { params } } });

  assert.equal(fetch(getState, params, () => {}), cancel);
  assert.equal(fetch(getState, {}, () => {}), cancel);
  assert.deepEqual(received, [params, params]);
  assert.equal(fetch(() => ({ queue: { details: { params: {} } } }), {}, () => {}), undefined);
});
