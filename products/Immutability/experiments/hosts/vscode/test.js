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
  const ownerUri = dependent ? vscode.Uri.file(path.join(root, 'Owner.cs')) : undefined;
  const closed = dependent && process.env.IMM_EDITOR_CLOSED === '1';
  let owner = dependent && !closed ? await vscode.workspace.openTextDocument(ownerUri) : undefined;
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
  let observe;
  const observer = vscode.languages.onDidChangeDiagnostics(event => {
    const at = performance.now();
    if (event.uris.some(u => u.toString() === doc.uri.toString())) { changes++; observe?.(doc.uri, at); }
    if (ownerUri && event.uris.some(u => u.toString() === ownerUri.toString())) { parentChanges++; observe?.(ownerUri, at); }
  });

  let ownerOpened = false;
  const opened = vscode.workspace.onDidOpenTextDocument(d => {
    if (d.uri.toString() === ownerUri?.toString()) ownerOpened = true;
  });

  async function edit(type, limit = 15000, observeClosed = false) {
    const version = doc.version;
    const before = changes;
    const parentBefore = parentChanges;
    const range = new vscode.Range(doc.positionAt(offset), doc.positionAt(offset + previous.length));
    assert.equal(doc.getText(range), previous);
    let notified, parentNotified;
    observe = (uri, at) => {
      if (doc.version <= version) return;
      if (uri.toString() === doc.uri.toString()) {
        if (matches(diagnostics(uri), expected[type])) notified ??= at;
        else notified = undefined;
      } else if (matches(diagnostics(uri), parents[type])) parentNotified ??= at;
      else parentNotified = undefined;
    };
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
      const parent = ownerUri && diagnostics(ownerUri);
      const elapsed = performance.now() - start;
      if (changes > before && matches(current, expected[type])) first ??= elapsed;
      else first = undefined;
      if (ownerUri && parentChanges > parentBefore && matches(parent, parents[type])) parentFirst ??= elapsed;
      else parentFirst = undefined;
      // A quiet, closed parent is not evidence of a clean diagnostic run.
      // Observe the entire interval even if the current edit matches early.
      if (observeClosed) {
        assert.ok(!ownerOpened && !vscode.workspace.textDocuments.some(d => d.uri.toString() === ownerUri.toString()));
      }
      if (first !== undefined && (!owner || parentFirst !== undefined)
          && (!observeClosed || elapsed >= 2000)
          && elapsed - Math.max(first, parentFirst ?? 0) >= (type === clean ? 500 : 150)) {
        assert.equal(fs.readFileSync(file, 'utf8'), saved);
        assert.equal(doc.getText(), saved.replace(clean, type));
        if (owner) assert.equal(owner.isDirty, false);
        if (observeClosed && parent.length) assert.ok(matches(parent, parents[type]), 'Stale closed parent');
        observe = undefined;
        return {type, notifiedMs: notified === undefined ? undefined : +(notified - start).toFixed(2),
          parentNotifiedMs: parentNotified === undefined ? undefined : +(parentNotified - start).toFixed(2),
          ms: +first.toFixed(2), version: doc.version, events: changes - before, current,
          parentMs: parentFirst === undefined ? undefined : +parentFirst.toFixed(2),
          parentEvents: ownerUri ? parentChanges - parentBefore : undefined, parent};
      }
      if (elapsed > nextLog) {
        console.log('Waiting', type, changes - before, JSON.stringify(current));
        nextLog += 10000;
      }
      await sleep(15);
    }
    const failure = {type, expected: expected[type], actual: diagnostics(doc.uri), events: changes - before,
      parent: owner && diagnostics(owner.uri), parentEvents: parentChanges - parentBefore};
    if (closed && owner && type === clean && process.env.IMM_EDITOR_BACKGROUND_REPAIR === '1'
        && matches(failure.actual, []) && matches(failure.parent, parents['int[]'])) {
      console.log('Stale after repair', JSON.stringify(failure));
      await observeRecovery();
    }
    // A later notification must never turn a missed deadline into success.
    throw Error(JSON.stringify(failure));
  }

  async function observeRecovery() {
    assert.equal(vscode.window.activeTextEditor?.document, owner);
    const column = vscode.window.activeTextEditor.viewColumn;
    for (const step of ['focus-child', 'focus-parent', 'reopen-parent']) {
      const start = performance.now();
      if (step === 'reopen-parent') {
        assert.equal(vscode.window.activeTextEditor?.document, owner);
        assert.equal(owner.isDirty, false);
        await vscode.commands.executeCommand('workbench.action.closeActiveEditor');
        assert.ok(!vscode.window.visibleTextEditors.some(e => e.document.uri.toString() === ownerUri.toString()));
        owner = await vscode.workspace.openTextDocument(ownerUri);
      }
      const before = parentChanges;
      const child = step === 'focus-child';
      await vscode.window.showTextDocument(child ? doc : owner,
        {preview: false, viewColumn: child ? editor.viewColumn : column});
      assert.equal(vscode.window.activeTextEditor?.document, child ? doc : owner);
      let first;
      while (performance.now() - start < 5500) {
        if (parentChanges > before && matches(diagnostics(ownerUri), [])) first ??= performance.now() - start;
        else first = undefined;
        await sleep(15);
      }
      assert.equal(doc.getText(), saved);
      assert.equal(fs.readFileSync(file, 'utf8'), saved);
      assert.deepEqual(diagnostics(doc.uri), []);
      const parent = diagnostics(ownerUri);
      const cleared = first !== undefined && performance.now() - start - first >= 500 && matches(parent, []);
      console.log('Recovery', JSON.stringify({step, events: parentChanges - before, parent,
        clearedAfterMs: cleared ? +first.toFixed(2) : null}));
      if (cleared) break;
    }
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
    for (let i = 0; i < (closed ? 4 : 12); ++i) {
      for (const type of cycle) rows.push(await edit(type, 15000, closed));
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
    if (closed) {
      summary.closed = {
        n: rows.length,
        warnings: rows.filter(r => r.type !== clean && r.parentMs !== undefined).length,
        cleanEvents: rows.filter(r => r.type === clean && r.parentMs !== undefined).length
      };
      const state = await edit('int[]', 15000, true);
      const start = performance.now();
      owner = await vscode.workspace.openTextDocument(ownerUri);
      await vscode.window.showTextDocument(owner, { preview: false, viewColumn: vscode.ViewColumn.Beside });
      while (!matches(diagnostics(ownerUri), parents['int[]'])) {
        assert.ok(performance.now() - start < 15000, 'Opening Owner.cs did not show the expected warning');
        await sleep(15);
      }
      const ms = +(performance.now() - start).toFixed(2);
      await sleep(150);
      assert.ok(matches(diagnostics(ownerUri), parents['int[]']));
      summary.reopen = {closed: state, ms, current: diagnostics(ownerUri)};
      // A programmatic edit in a background pane may have different notification
      // behaviour. Require both warnings to clear under the same deadline.
      const background = process.env.IMM_EDITOR_BACKGROUND_REPAIR === '1';
      if (!background) await vscode.window.showTextDocument(doc, { preview: false, viewColumn: editor.viewColumn });
      assert.equal(vscode.window.activeTextEditor?.document, background ? owner : doc);
      console.log('Closed parent observations', JSON.stringify({summary, rows, background}));
      summary.repair = {background, ...await edit(clean)};
      assert.deepEqual(diagnostics(ownerUri), []);
    }
    assert.equal(doc.getText(), saved);
    assert.equal(fs.readFileSync(file, 'utf8'), saved);
    assert.deepEqual(diagnostics(doc.uri), []);
    fs.writeFileSync(result, JSON.stringify({versions, check, summary, rows}, null, 2));
    console.log('PASS editor', JSON.stringify(summary));
  } finally {
    observer.dispose();
    opened.dispose();
  }
};
