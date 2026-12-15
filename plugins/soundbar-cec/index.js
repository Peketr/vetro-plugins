'use strict';
// Soundbar over HDMI-CEC: Vol +, Vol − and Mute go to a soundbar or receiver on HDMI ARC/eARC over CEC, with its own volume bar
// instead of Samsung's. The Shard runs its helper (soundbar-overlay.dll, run by the TV's own dotnet), which claims the three keys at the
// compositor while the sound is on the soundbar, sends the CEC frame, reads the soundbar's level and draws the bar. The Shard writes the
// helper out, starts and stops it, and talks to it over a FIFO (show, quit). Nothing of Vetro is changed. ES5 for Node 4.4.
var fs = require('fs');
var path = require('path');
var constants = require('constants');
var helperBin = require('./helper-bin.js');

var UNIT = 'vetro-soundbar-overlay';
var EDGES = ['left', 'right', 'top', 'bottom'];
var STYLES = ['modern', 'classic'];
var DEFAULTS = { style: 'modern', edge: 'left', label: 'Soundbar' };

function q(s) { return "'" + String(s).replace(/'/g, "'\\''") + "'"; }

// The helper's own copy of hdmicec-service's volume-app swap undo (soundbar-cec-overlay/src/Receiver.cs Unblock), run when the
// Shard stops, in case the helper died with volume-app swapped out (the TV's own Vol would stay dead until a restart otherwise).
var VOLUME_APP_BIN = '/usr/apps/org.tizen.volume-app/bin/volume-app';
var MOUNTED = 'nsenter -t 1 -m grep -q " ' + VOLUME_APP_BIN + ' " /proc/self/mountinfo';
var VOLUME_APP_UNBLOCK = 'while ' + MOUNTED + ' 2>/dev/null; do nsenter -t 1 -m umount ' + VOLUME_APP_BIN + ' || break; done; ' +
    'pidof volume-app >/dev/null || for p in $(ps -o pid,args | grep "[a]pp_launcher -f org.tizen.volume-app" | sed "s/^ *\\([0-9]*\\).*/\\1/"); do kill $p; done; true';

function clean(cfg) {
    var c = {};
    Object.keys(DEFAULTS).forEach(function (k) { c[k] = cfg && cfg[k] != null ? cfg[k] : DEFAULTS[k]; });
    if (EDGES.indexOf(c.edge) < 0) c.edge = DEFAULTS.edge;
    if (STYLES.indexOf(c.style) < 0) c.style = DEFAULTS.style;
    c.label = String(c.label).replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, 24);   // empty: no name under the Modern bar
    return c;
}

module.exports = function (ctx) {
    var bin = path.join(ctx.dir, 'bin');
    var fifo = path.join(bin, 'keys.fifo'), pidFile = path.join(bin, 'overlay.pid'), logFile = path.join(bin, 'overlay.log'), stateFile = path.join(bin, 'keys.state');
    var cfg = clean(ctx.config.get());
    var running = false;
    var stats = { helper: 'stopped', error: null };
    var helperJob = null, retryTimer = null, monitorTimer = null, checking = false, retryMs = 5000;

    function log(line) { try { fs.appendFileSync(path.join(ctx.dir, 'shard.log'), new Date().toISOString() + ' ' + line + '\n'); } catch (e) {} }

    // The helper is carried as base64 text (a bundle is text only) and written out when it is missing or another version.
    function installHelper() {
        var stamp = path.join(bin, 'VERSION');
        try { if (fs.readFileSync(stamp, 'utf8') === helperBin.version) return; } catch (e) {}
        try { fs.mkdirSync(bin); } catch (e) {}
        try { fs.mkdirSync(path.join(bin, 'res')); } catch (e) {}
        Object.keys(helperBin.files).forEach(function (name) {
            if (!/^[A-Za-z0-9_.-]+(\/[A-Za-z0-9_.-]+)?$/.test(name)) throw new Error('bad helper file name ' + name);
            fs.writeFileSync(path.join(bin, name), new Buffer(helperBin.files[name], 'base64'));
        });
        fs.writeFileSync(stamp, helperBin.version);
        log('helper ' + helperBin.version + ' written');
    }

    function stopHelperLines() {
        return [
            // A write to a FIFO nobody reads would wait forever: it runs aside and is ended after a second.
            '[ -p ' + q(fifo) + ' ] && { (echo quit > ' + q(fifo) + ') & w=$!; sleep 1; kill $w 2>/dev/null; }',
            'systemctl stop ' + UNIT + ' >/dev/null 2>&1',
            'if [ -f ' + q(pidFile) + ' ]; then p=$(cat ' + q(pidFile) + '); grep -q soundbar-overlay /proc/$p/cmdline 2>/dev/null && kill -9 $p; fi',
            'rm -f ' + q(fifo) + ' ' + q(pidFile) + ' ' + q(stateFile)
        ];
    }

    // Vetro's service (this process) is not root; the helper gives it the FIFO so "show" can be written.
    function owner() {
        return typeof process.getuid === 'function' && process.getuid() !== 0 ? ' --owner ' + process.getuid() + ':' + process.getgid() : '';
    }

    function startHelper() {
        var env = 'HOME=/home/owner XDG_RUNTIME_DIR=/run WAYLAND_DISPLAY=wayland-0 DOTNET_EnableDiagnostics=0';
        var args = 'soundbar-overlay.dll --fifo ' + q(fifo) + ' --pid ' + q(pidFile) + ' --state ' + q(stateFile) + ' --grab on' + owner() + ' --log ' + q(logFile) +
            ' --assets ' + q(path.join(bin, 'res')) + ' --style ' + cfg.style + ' --edge ' + cfg.edge + ' --label ' + q(cfg.label);
        // Its own systemd unit, as Vetro's launcher does: a child of Vetro's agent would die with sdbd's cgroup at standby.
        var alive = 'p=$(cat ' + q(pidFile) + ' 2>/dev/null); case "$p" in ""|*[!0-9]*) exit 1;; esac; grep -q "soundbar-overlay.dll" /proc/$p/cmdline 2>/dev/null';
        var script = stopHelperLines().concat([VOLUME_APP_UNBLOCK,
            'cd ' + q(bin),
            'systemd-run --unit=' + UNIT + ' --collect -p Restart=always -p RestartSec=3 -p WorkingDirectory=' + q(bin) + ' -p StandardOutput=null -p StandardError=null ' +
                '/usr/bin/env ' + env + ' /usr/bin/dotnet ' + args + ' >/dev/null 2>&1 || ' +
                '{ ' + env + ' setsid nohup /usr/bin/dotnet ' + args + ' </dev/null >/dev/null 2>&1 & }',
            'sleep 2',
            alive + ' || { systemctl stop ' + UNIT + ' >/dev/null 2>&1; exit 1; }',
            'echo started'
        ]).join('\n');
        return ctx.execute(script, 15000).then(function (out) {
            if (out && (out.exit_code || out.timed_out)) {
                throw new Error(String(out.stderr || out.stdout || 'helper did not start').trim());
            }
            stats.helper = 'running';
        });
    }

    function scheduleRetry(delay) {
        if (!running || retryTimer) return;
        var wait = delay == null ? retryMs : delay;
        retryMs = Math.min(retryMs * 2, 60000);
        retryTimer = setTimeout(function () { retryTimer = null; ensureHelper(); }, wait);
        if (retryTimer.unref) retryTimer.unref();
    }

    function ensureHelper() {
        if (!running) return Promise.resolve(false);
        if (helperJob) return helperJob;
        try { installHelper(); } catch (e) {
            stats.helper = 'stopped';
            stats.error = 'cannot write the helper: ' + e.message;
            log('start: ' + stats.error);
            scheduleRetry();
            return Promise.resolve(false);
        }
        stats.helper = 'starting';
        var job = startHelper().then(function () {
            stats.helper = 'running';
            stats.error = null;
            retryMs = 5000;
            return true;
        }, function (e) {
            stats.helper = 'stopped';
            stats.error = e.message;
            log('start: ' + e.message);
            scheduleRetry();
            return false;
        });
        helperJob = job.then(function (result) {
            helperJob = null;
            return result;
        });
        return helperJob;
    }

    function supervise() {
        if (!running || checking || helperJob) return;
        checking = true;
        var alive = 'p=$(cat ' + q(pidFile) + ' 2>/dev/null); case "$p" in ""|*[!0-9]*) exit 1;; esac; grep -q "soundbar-overlay.dll" /proc/$p/cmdline 2>/dev/null && echo running';
        ctx.execute(alive, 5000).then(function (out) {
            checking = false;
            if (!running) return;
            var text = out && out.stdout != null ? out.stdout : out;
            var failed = out && (out.exit_code || out.timed_out);
            if (!failed && String(text).indexOf('running') >= 0) {
                stats.helper = 'running';
                return;
            }
            stats.helper = 'stopped';
            stats.error = 'helper process is not running';
            log('helper process not running; restarting');
            ensureHelper();
        }, function (e) {
            checking = false;
            if (!running) return;
            stats.error = e.message;
            scheduleRetry();
        });
    }

    function startMonitor() {
        if (monitorTimer) clearInterval(monitorTimer);
        monitorTimer = setInterval(supervise, 15000);
        if (monitorTimer.unref) monitorTimer.unref();
    }

    function stopHelper() {
        return ctx.execute(stopHelperLines().concat([VOLUME_APP_UNBLOCK]).join('\n'), 15000)
            .catch(function (e) { log('stop: ' + e.message); })
            .then(function () { stats.helper = 'stopped'; });
    }

    // Opened without blocking: with no helper reading, the open fails at once (ENXIO) instead of hanging the service.
    function sendToHelper(word) {
        var fd;
        try {
            fd = fs.openSync(fifo, constants.O_WRONLY | constants.O_APPEND | constants.O_NONBLOCK);
            fs.writeSync(fd, new Buffer(word + '\n'), 0, word.length + 1);
            return true;
        } catch (e) {
            stats.error = 'helper not reachable (' + (e.code || e.message) + ')';
            stats.helper = 'stopped';
            scheduleRetry(1000);
            return false;
        } finally { if (fd != null) try { fs.closeSync(fd); } catch (e) {} }
    }

    function start() {
        if (running) return Promise.resolve();
        running = true;
        cfg = clean(ctx.config.get());
        stats.error = null;
        startMonitor();
        return ensureHelper();
    }

    function onAgent(up) {
        if (!up || !running || stats.helper === 'running') return Promise.resolve();
        if (retryTimer) { clearTimeout(retryTimer); retryTimer = null; }
        return ensureHelper();
    }

    function stop() {
        if (!running) return Promise.resolve();
        running = false;
        if (retryTimer) clearTimeout(retryTimer);
        retryTimer = null;
        if (monitorTimer) clearInterval(monitorTimer);
        monitorTimer = null;
        return Promise.resolve(helperJob).then(function () { return stopHelper(); });
    }

    // What the helper wrote about the key claim: "grab held", "grab off (screen off)", "grab refused XF86AudioMute", …
    function claimState() {
        if (!running || stats.helper === 'stopped') return 'off';
        try { return fs.readFileSync(stateFile, 'utf8').replace(/^grab /, '').trim() || 'unknown'; } catch (e) { return running ? 'starting' : 'off'; }
    }

    function status() {
        return { helper: stats.helper, keyClaim: claimState(), error: stats.error };
    }

    function readBody(req) {
        return new Promise(function (resolve, reject) {
            var chunks = [], size = 0;
            req.on('data', function (c) { size += c.length; if (size > 8192) { reject(new Error('too large')); req.destroy(); } else chunks.push(c); });
            req.on('end', function () { try { resolve(JSON.parse(Buffer.concat(chunks).toString('utf8') || '{}')); } catch (e) { reject(new Error('not JSON')); } });
            req.on('error', reject);
        });
    }

    function json(res, code, obj) {
        res.writeHead(code, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify(obj));
    }

    function route(req, res, sub) {
        if (sub === 'ui' && req.method === 'GET') {
            res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
            res.end(fs.readFileSync(path.join(__dirname, 'ui.html')));
            return true;
        }
        if (sub === 'state' && req.method === 'GET') {
            json(res, 200, { config: clean(cfg), status: status() });
            return true;
        }
        if (sub === 'log' && req.method === 'GET') {
            // The last 200 lines of the helper's log and the Shard's own, for a report.
            var tail = function (f) { try { return fs.readFileSync(f, 'utf8').split('\n').slice(-200).join('\n'); } catch (e) { return '(none)'; } };
            res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8' });
            res.end('== helper (bin/overlay.log)\n' + tail(logFile) + '\n== shard (shard.log)\n' + tail(path.join(ctx.dir, 'shard.log')));
            return true;
        }
        if (sub === 'test' && req.method === 'POST') {
            json(res, 200, { ok: sendToHelper('show'), status: status() });
            return true;
        }
        if (sub === 'config' && req.method === 'POST') {
            readBody(req).then(function (body) {
                var next = clean({ style: body.style, edge: body.edge, label: body.label });
                ctx.config.set(next);
                var was = running;
                return stop().then(function () { cfg = next; return was ? start() : null; });
            }).then(function () { json(res, 200, { ok: true, status: status() }); },
                function (e) { json(res, 400, { ok: false, error: e.message, status: status() }); });
            return true;
        }
        return false;
    }

    return { start: start, stop: stop, status: status, onAgent: onAgent, route: route };
};
