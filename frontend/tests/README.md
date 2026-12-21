Run the frontend regression tests with Node.js 24 and the existing dependencies:

```sh
yarn install --frozen-lockfile
yarn test
```

The tests use Node's built-in test runner and the existing Babel presets to load
frontend modules with webpack aliases and JSX. Each test has an isolated module
cache. Network requests and connected presentation components are mocked; the
request handler, artist connector, selectors, base actions, and collection
reducers run directly from source.

The artist request tests control success and failure callback ordering, including
callbacks queued before cancellation, and verify navigation, refresh, unmount,
normal completion, and independent item requests. The frontend lint jobs run the
suite on Linux and Windows.
