'use strict';
// The soundbar-cec Shard without a TV (node --test): it writes its helper out, starts it with the key claim and the settings, reports the claim's
// state, sends "show" to the FIFO (a plain file here), saves settings, and its stop script quits the helper and gives volume-app back.
const test = require('node:test'), assert = require('assert'), fs = require('fs'), os = require('os'), path = require('path');
const create = require('../plugins/soundbar-cec/index.js');

const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'soundbar-cec-'));
let config = {};
const scripts = [];
const ctx = { id: 'soundbar-cec', dir, config: { get: () => config, set: c => { config = c; } },
    execute: cmd => { scripts.push(cmd); return Promise.resolve('started'); } };
const fifo = path.join(dir, 'bin', 'keys.fifo');

// A route call with a fake request and response.
function call(shard, method, sub, body) {
    return new Promise(resolve => {
        const handlers = {};
        const req = { method, on: (e, f) => { handlers[e] = f; return req; }, destroy() {} };
        const res = { code: 0, writeHead(c) { this.code = c; }, end(t) { resolve({ code: this.code, body: String(t) }); } };
        assert.strictEqual(shard.route(req, res, sub), true, sub + ' answered');
        if (handlers.data) { if (body) handlers.data(Buffer.from(JSON.stringify(body))); handlers.end(); }
    });
}

test('soundbar-cec: start, claim state, show, settings, log, stop', async () => {
    const shard = create(ctx);
    await shard.start();
    assert.ok(fs.existsSync(path.join(dir, 'bin', 'soundbar-overlay.dll')), 'helper written');
    assert.ok(fs.existsSync(path.join(dir, 'bin', 'res', 'vol_bg.png')), 'pictures written');
    assert.ok(/systemd-run --unit=vetro-soundbar-overlay/.test(scripts[0]), 'helper started in its own unit');
    assert.ok(/--grab on/.test(scripts[0]) && /--style modern --edge left --label 'Soundbar'/.test(scripts[0]), 'claim, edge and label passed');
    assert.ok(!/mqtt/i.test(scripts[0]));
    if (process.getuid && process.getuid() !== 0) assert.ok(scripts[0].indexOf('--owner ' + process.getuid() + ':' + process.getgid()) > 0, 'FIFO given to the service user');
    const page = fs.readFileSync(path.join(__dirname, '../plugins/soundbar-cec/ui.html'), 'utf8');
    assert.ok(!/<form/.test(page), 'no form: the sandboxed page cannot submit one');
    assert.strictEqual(shard.status().keyClaim, 'starting');
    fs.writeFileSync(path.join(dir, 'bin', 'keys.state'), 'grab held\n');
    assert.strictEqual(shard.status().keyClaim, 'held', 'claim state read from the helper');
    assert.strictEqual(shard.status().helper, 'running');

    fs.writeFileSync(fifo, '');   // stands in for the helper's FIFO
    const t = JSON.parse((await call(shard, 'POST', 'test')).body);
    assert.ok(t.ok && fs.readFileSync(fifo, 'utf8') === 'show\n', 'Show the bar now writes show');

    fs.unlinkSync(fifo);
    const lost = JSON.parse((await call(shard, 'POST', 'test')).body);
    assert.ok(!lost.ok, 'a missing FIFO means the helper is not reachable');
    assert.strictEqual(lost.status.helper, 'stopped');
    assert.strictEqual(lost.status.keyClaim, 'off', 'stale claim state is not reported after helper loss');

    const st = JSON.parse((await call(shard, 'GET', 'state')).body);
    assert.deepStrictEqual(st.config, { style: 'modern', edge: 'left', label: 'Soundbar' });

    const saved = JSON.parse((await call(shard, 'POST', 'config', { style: 'classic', edge: 'bottom', label: 'Living room', port: 1883 })).body);
    assert.ok(saved.ok);
    assert.deepStrictEqual(config, { style: 'classic', edge: 'bottom', label: 'Living room' }, 'only style, edge and label are kept');
    assert.ok(/--style classic --edge bottom --label 'Living room'/.test(scripts[scripts.length - 1]), 'restarted with the new settings');

    await call(shard, 'POST', 'config', { style: 'modern', edge: 'left', label: '  ' });
    assert.strictEqual(config.label, '', 'an empty name is kept');
    assert.ok(/--label ''/.test(scripts[scripts.length - 1]), 'the helper is started with no name');
    assert.ok(/Name under Modern Bar/.test(page), 'the field is named Name under Modern Bar');
    assert.ok(/== helper/.test((await call(shard, 'GET', 'log')).body));
    assert.strictEqual(shard.route({ method: 'GET' }, {}, 'nothing'), false);

    await shard.stop();
    const stop = scripts[scripts.length - 1];
    assert.ok(/echo quit/.test(stop) && /umount \/usr\/apps\/org.tizen.volume-app\/bin\/volume-app/.test(stop), 'stop asks the helper to quit and gives volume-app back');
    assert.strictEqual(shard.status().helper, 'stopped');
});

test('soundbar-cec: retries after root-agent reconnect and enables systemd crash restart', async () => {
    const retryDir = fs.mkdtempSync(path.join(os.tmpdir(), 'soundbar-cec-retry-'));
    let attempts = 0;
    const retryScripts = [];
    const retryShard = create({ id: 'soundbar-cec', dir: retryDir,
        config: { get: () => ({}), set: () => {} },
        execute: cmd => {
            attempts++;
            if (attempts === 1) return Promise.reject(new Error('no root agent connected'));
            retryScripts.push(cmd);
            return Promise.resolve('started');
        } });

    await retryShard.start();
    assert.strictEqual(retryShard.status().helper, 'stopped', 'temporary startup failure keeps the shard enabled for retry');
    await retryShard.onAgent(true);
    assert.strictEqual(attempts, 2, 'agent reconnect retries helper startup');
    assert.strictEqual(retryShard.status().helper, 'running');
    assert.ok(/-p Restart=always -p RestartSec=3/.test(retryScripts[0]), 'systemd restarts the helper after a crash');
    assert.ok(/sleep 2/.test(retryScripts[0]) && /soundbar-overlay\.dll/.test(retryScripts[0]), 'startup verifies the helper process');
    await retryShard.stop();
});

test('soundbar-cec: monitor restarts a helper whose process exited', async () => {
    const retryDir = fs.mkdtempSync(path.join(os.tmpdir(), 'soundbar-cec-monitor-'));
    const retryScripts = [];
    const originalSetInterval = global.setInterval, originalClearInterval = global.clearInterval;
    let monitor;
    global.setInterval = (fn, ms) => { assert.strictEqual(ms, 15000); monitor = fn; return { unref() {} }; };
    global.clearInterval = () => {};
    const retryShard = create({ id: 'soundbar-cec', dir: retryDir,
        config: { get: () => ({}), set: () => {} },
        execute: cmd => {
            if (cmd.indexOf('echo running') >= 0) return Promise.resolve('');
            retryScripts.push(cmd);
            return Promise.resolve('started');
        } });
    try {
        await retryShard.start();
        monitor();
        await new Promise(resolve => setImmediate(resolve));
        assert.strictEqual(retryScripts.length, 2, 'a dead helper triggers another launch');
        assert.strictEqual(retryShard.status().helper, 'running');
    } finally {
        await retryShard.stop();
        global.setInterval = originalSetInterval;
        global.clearInterval = originalClearInterval;
    }
});

test('soundbar-cec: monitor understands execute result objects', async () => {
    const retryDir = fs.mkdtempSync(path.join(os.tmpdir(), 'soundbar-cec-monitor-result-'));
    const originalSetInterval = global.setInterval, originalClearInterval = global.clearInterval;
    let monitor, starts = 0;
    global.setInterval = (fn, ms) => { assert.strictEqual(ms, 15000); monitor = fn; return { unref() {} }; };
    global.clearInterval = () => {};
    const retryShard = create({ id: 'soundbar-cec', dir: retryDir,
        config: { get: () => ({}), set: () => {} },
        execute: cmd => {
            if (cmd.indexOf('echo running') >= 0) return Promise.resolve({ exit_code: 0, stdout: 'running\n', stderr: '' });
            starts++;
            return Promise.resolve({ exit_code: 0, stdout: 'started\n', stderr: '' });
        } });
    try {
        await retryShard.start();
        monitor();
        await new Promise(resolve => setImmediate(resolve));
        assert.strictEqual(starts, 1, 'startup starts the helper once');
        assert.strictEqual(retryShard.status().helper, 'running', 'stdout running keeps the helper marked running');
    } finally {
        await retryShard.stop();
        global.setInterval = originalSetInterval;
        global.clearInterval = originalClearInterval;
    }
});
