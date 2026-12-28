import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const [tag, output] = process.argv.slice(2);
const pkg = JSON.parse(readFileSync('package.json', 'utf8'));
assert.equal(pkg.name, 'io.bearound.sdk');
assert.match(pkg.version, /^\d+\.\d+\.\d+$/);
assert.equal(tag, 'v' + pkg.version, 'Tag must match package.json');
const url = pkg.repository.url + '#' + tag;
for (const guide of ['README.md', 'AI-AGENT-SETUP.md']) {
  const text = readFileSync(guide, 'utf8');
  assert.ok(text.includes(url), 'Update the Git installation link in ' + guide);
}
const sections = readFileSync('CHANGELOG.md', 'utf8').split(/^## /m);
const section = sections.find(item => item.startsWith(pkg.version + '\n'));
assert.ok(section, 'Missing changelog entry for ' + tag);
const notes = section.slice(pkg.version.length).trim();
assert.ok(notes, 'Release notes must not be empty');

const [archive] = JSON.parse(execFileSync('npm', [
  'pack', '--ignore-scripts', '--json', '--pack-destination', output
], { encoding: 'utf8' }));
assert.equal(archive.filename, pkg.name + '-' + pkg.version + '.tgz');
const files = new Set(archive.files.map(file => file.path));
for (const path of files) {
  assert.doesNotMatch(path, /^(TestProject~|native~|\.github)\/|bearound-proof-token|(^|\/)\.env($|\.)/);
}
const tracked = execFileSync('git', ['ls-files', '-z', 'Runtime', 'Editor', 'Tests'], { encoding: 'utf8' });
for (const path of tracked.split('\0').filter(Boolean)) {
  assert.ok(files.has(path), 'Missing tracked package file ' + path);
}
for (const path of ['package.json', 'package.json.meta', 'Runtime.meta', 'Editor.meta', 'Tests.meta',
  'LICENSE.md', 'CHANGELOG.md', 'README.md', 'AI-AGENT-SETUP.md.meta',
  'Runtime/Plugins/Android/bearound-unity-bridge.aar']) {
  assert.ok(files.has(path), 'Missing ' + path);
}
for (const name of ['BearoundSDK', 'BearoundUnityBridge']) {
  for (const target of ['ios-arm64', 'ios-arm64_x86_64-simulator']) {
    const path = ['Runtime/Plugins/iOS', name + '.xcframework', target, name + '.framework', name].join('/');
    assert.ok(files.has(path), 'Missing ' + path);
  }
}
writeFileSync(join(output, 'release-notes.md'),
  'Install with [Unity Package Manager](' + pkg.documentationUrl + '/tree/' + tag + '#installation).\n\n' +
  'Git URL: `' + url + '`\n\nOpenUPM: [`' + pkg.name + '`](https://openupm.com/packages/' + pkg.name +
  '/) version `' + pkg.version + '`. Registry indexing can take a few minutes.\n\n' + notes + '\n');
console.log('Verified', archive.filename, archive.entryCount, 'files');
