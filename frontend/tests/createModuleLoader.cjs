const fs = require('node:fs');
const { createRequire } = require('node:module');
const path = require('node:path');
const vm = require('node:vm');
const { transformFileSync } = require('@babel/core');

const requirePackage = createRequire(__filename);
const sourceRoot = path.resolve(__dirname, '../src');

// Load the webpack aliases and JSX with the project's existing Babel presets.
// Each test gets its own module cache and explicitly mocked dependencies.
module.exports = function createModuleLoader(mocks = {}) {
  const cache = new Map();

  function load(filename) {
    if (cache.has(filename)) {
      return cache.get(filename).exports;
    }

    const module = { exports: {} };
    cache.set(filename, module);

    const { code } = transformFileSync(filename, {
      babelrc: false,
      configFile: false,
      presets: [
        ['@babel/preset-env', { targets: { node: '24' } }],
        '@babel/preset-react',
        '@babel/preset-typescript'
      ]
    });

    function requireDependency(name) {
      if (Object.hasOwn(mocks, name)) {
        return mocks[name];
      }

      const base = name.startsWith('.') ? path.resolve(path.dirname(filename), name) : path.join(sourceRoot, name);
      const resolved = ['', '.js', '.ts', '.tsx'].map((extension) => base + extension).find((candidate) => fs.existsSync(candidate) && fs.statSync(candidate).isFile());

      return resolved ? load(resolved) : requirePackage(name);
    }

    vm.runInThisContext(`(function(require, module, exports) {\n${code}\n})`, { filename })(requireDependency, module, module.exports);
    return module.exports;
  }

  return (name) => load(path.join(sourceRoot, name));
};
