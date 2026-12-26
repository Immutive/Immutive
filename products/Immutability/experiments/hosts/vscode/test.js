// Runs in VS Code's extension host. Do not replace its C# diagnostics with a build.
const vscode = require('vscode');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { performance } = require('node:perf_hooks');

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const clean = 'ImmutableArray<int>';
const cycle = ['int[]', 'IReadOnlyList<int>', clean];

function diagnostics(uri) {
  return vscode.languages.getDiagnostics(uri)
    .filter(d => d.severity <= vscode.DiagnosticSeverity.Warning)
    .map(d => ({
      id: d.code?.value ?? d.code, message: d.message,
      span: [d.range.start.line + 1, d.range.start.character + 1,
             d.range.end.line + 1, d.range.end.character + 1],
      severity: d.severity, source: d.source
    }));
}

exports.run = async function () {
  const root = vscode.workspace.workspaceFolders[0].uri.fsPath;
  const expected = JSON.parse(fs.readFileSync(path.join(root, 'expected.json'), 'utf8'));
  const file = path.join(root, 'Models.cs');
  const result = process.env.IMM_EDITOR_RESULT;
  const capture = process.env.IMM_EDITOR_CAPTURE === '1' && path.basename(result) === '1.json';
  const saved = fs.readFileSync(file, 'utf8');
  const dependent = fs.existsSync(path.join(root, 'parents.json'));
  const parents = dependent ? JSON.parse(fs.readFileSync(path.join(root, 'parents.json'), 'utf8')) : undefined;
  const owner = dependent ? await vscode.workspace.openTextDocument(path.join(root, 'Owner.cs')) : undefined;
  if (owner) await vscode.window.showTextDocument(owner, { preview: false });
  const doc = await vscode.workspace.openTextDocument(file);
  const editor = await vscode.window.showTextDocument(doc);
  const cs = vscode.extensions.getExtension('ms-dotnettools.csharp');
  assert.ok(cs, 'Official C# extension missing');
  await cs.activate();
  const versions = {code: vscode.version, csharp: cs.packageJSON.version};
  console.log('IDE', versions, doc.languageId);
  assert.equal(doc.languageId, 'csharp');
  const offset = saved.indexOf(clean);
  let previous = clean;
  let changes = 0;
  let parentChanges = 0;
  function matches(actual, expected) {
    return actual.every(d => d.severity === vscode.DiagnosticSeverity.Warning)
      && JSON.stringify(actual.map(({id, message, span}) => ({id, message, span}))) === JSON.stringify(expected);
  }
  const observer = vscode.languages.onDidChangeDiagnostics(event => {
    if (event.uris.some(u => u.toString() === doc.uri.toString())) changes++;
    if (owner && event.uris.some(u => u.toString() === owner.uri.toString())) parentChanges++;
  });

  async function edit(type, limit = 15000) {
    const version = doc.version;
    const before = changes;
    const parentBefore = parentChanges;
    const range = new vscode.Range(doc.positionAt(offset), doc.positionAt(offset + previous.length));
    assert.equal(doc.getText(range), previous);
    const start = performance.now();
    assert.ok(await editor.edit(e => e.replace(range, type)));
    assert.ok(doc.version > version);
    assert.equal(doc.getText(), saved.replace(clean, type));
    if (type !== clean) assert.ok(doc.isDirty);
    previous = type;

    // The first match is provisional. A transient clear or stale notification
    // must not pass when the final diagnostics disagree with the CLI.
    let first, parentFirst;
    let nextLog = 10000;
    while (performance.now() - start < limit) {
      const current = diagnostics(doc.uri);
      const parent = owner && diagnostics(owner.uri);
      const elapsed = performance.now() - start;
      if (changes > before && matches(current, expected[type])) first ??= elapsed;
      else first = undefined;
      if (owner && parentChanges > parentBefore && matches(parent, parents[type])) parentFirst ??= elapsed;
      else parentFirst = undefined;
      if (first !== undefined && (!owner || parentFirst !== undefined)
          && elapsed - Math.max(first, parentFirst ?? 0) >= (type === clean ? 500 : 150)) {
        assert.equal(fs.readFileSync(file, 'utf8'), saved);
        assert.equal(doc.getText(), saved.replace(clean, type));
        if (owner) assert.equal(owner.isDirty, false);
        return {type, ms: +first.toFixed(2), version: doc.version, events: changes - before, current,
          parentMs: parentFirst === undefined ? undefined : +parentFirst.toFixed(2),
          parentEvents: owner ? parentChanges - parentBefore : undefined, parent};
      }
      if (elapsed > nextLog) {
        console.log('Waiting', type, changes - before, JSON.stringify(current));
        nextLog += 10000;
      }
      await sleep(15);
    }
    throw Error(JSON.stringify({type, expected: expected[type], actual: diagnostics(doc.uri), events: changes - before, parent: owner && diagnostics(owner.uri), parentEvents: parentChanges - parentBefore}));
  }

  try {
    // Prime the project with a positive control before accepting a clean state.
    await edit('int[]', 120000);
    const check = [];
    if (capture) {
      await vscode.commands.executeCommand('workbench.action.closeSidebar');
      await vscode.commands.executeCommand('workbench.actions.view.problems');
      await vscode.commands.executeCommand('workbench.action.focusActiveEditorGroup');
    }
    for (const type of [clean, ...cycle]) {
      const state = await edit(type);
      check.push(state);
      if (capture) {
        const dir = path.join(path.dirname(result), 'visual');
        fs.mkdirSync(dir, {recursive: true});
        await vscode.commands.executeCommand('notifications.clearAll');
        await sleep(750);
        assert.deepEqual(diagnostics(doc.uri), state.current);
        const name = `${check.length}-${state.current[0]?.id ?? 'clean'}.png`;
        // This Xvfb display contains only the isolated test window.
        require('node:child_process').execFileSync('scrot', ['-o', path.join(dir, name)]);
      }
    }
    console.log('CLI and unsaved editor agree', JSON.stringify(check));
    const rows = [];
    for (let i = 0; i < 12; ++i) {
      for (const type of cycle) rows.push(await edit(type));
    }
    const summary = {};
    for (const type of [...cycle, 'all']) {
      const values = rows.filter(r => type === 'all' || r.type === type).map(r => r.ms).sort((a,b) => a-b);
      const percentile = p => values[Math.ceil(p * values.length) - 1];
      summary[type] = {n: values.length, p50ms: percentile(.50), p95ms: percentile(.95)};
    }
    if (owner) {
      const values = rows.map(r => r.parentMs).sort((a,b) => a-b);
      summary.parent = {n: values.length, p50ms: values[Math.ceil(values.length * .50) - 1],
                        p95ms: values[Math.ceil(values.length * .95) - 1]};
      assert.deepEqual(diagnostics(owner.uri), []);
    }
    assert.equal(doc.getText(), saved);
    assert.equal(fs.readFileSync(file, 'utf8'), saved);
    assert.deepEqual(diagnostics(doc.uri), []);
    fs.writeFileSync(result, JSON.stringify({versions, check, summary, rows}, null, 2));
    console.log('PASS editor', JSON.stringify(summary));
  } finally {
    observer.dispose();
  }
};
