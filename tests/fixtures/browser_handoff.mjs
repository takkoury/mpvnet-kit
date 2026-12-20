// Run with Node.js 22+ and an installed Chromium browser:
// node tests/fixtures/browser_handoff.mjs <browser.exe> <new-evidence-directory>
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtemp, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { gunzipSync } from 'node:zlib';

const [executable, output] = process.argv.slice(2);
assert(executable && output, 'Supply the browser executable and a new evidence directory.');
const destination = resolve(output);
const script = await readFile(new URL('../../config/browser/external-player.user.js', import.meta.url), 'utf8');
const purpleIcon = /name: 'MPV',\s*system: 'windows',\s*icon: '([^']+)'/.exec(script)[1];
const oldIcon = /name: 'MPVNET',\s*system: 'windows',\s*icon: '([^']+)'/.exec(script)[1];
assert.notEqual(purpleIcon, oldIcon);
const cases = JSON.parse(await readFile(new URL('./web_handoff.json', import.meta.url), 'utf8'));
assert(cases.some(item => item.handoff === null), 'Include a refused browser handoff.');
// These pages also drive the existing reload, migration and navigation checks.
function scenario(name) {
    const item = cases.find(row => row.name === name);
    assert(item?.handoff, `Missing browser scenario: ${name}`);
    return item;
}
const reloadCase = scenario('bilibili-part');
const migrationCase = scenario('bilibili-episode');
const navigationCase = scenario('youtube-playlist-item');
const containers = {
    'www.bilibili.com': '<div class="bpx-player-video-wrap"><video></video></div>',
    'www.youtube.com': '<div id="movie_player"><video class="html5-main-video"></video></div>',
};

// A real media element seeks and plays a generated silent WAV.
function silentWav() {
    const sampleRate = 8000;
    const size = sampleRate * 100;
    const audio = Buffer.alloc(44 + size, 128);
    audio.write('RIFF', 0); audio.writeUInt32LE(36 + size, 4);
    audio.write('WAVEfmt ', 8); audio.writeUInt32LE(16, 16);
    audio.writeUInt16LE(1, 20); audio.writeUInt16LE(1, 22);
    audio.writeUInt32LE(sampleRate, 24); audio.writeUInt32LE(sampleRate, 28);
    audio.writeUInt16LE(1, 32); audio.writeUInt16LE(8, 34);
    audio.write('data', 36); audio.writeUInt32LE(size, 40);
    return audio;
}
const fixtureAudio = silentWav().toString('base64');
const buttonSelector = 'button[title$=" · 用 mpv.net 播放"]';

function fixturePage(container) {
    return `<!doctype html><html lang="zh-CN"><title>Local playback fixture</title>
        <style>body{background:#242424;color:white;font:18px sans-serif;margin:30px}video{width:480px;height:270px;background:#111}</style>
        <h1>Local playback fixture</h1>${container}<script>
        const video = document.querySelector('video');
        video.src = URL.createObjectURL(new Blob([Uint8Array.from(atob('${fixtureAudio}'), c => c.charCodeAt(0))], {type: 'audio/wav'}));
        </script></html>`;
}

async function until(read, description, milliseconds = 12000) {
    const deadline = Date.now() + milliseconds;
    while (Date.now() < deadline) {
        const result = await read();
        if (result) return result;
        await delay(40);
    }
    throw new Error(`Timed out waiting for ${description}`);
}

await mkdir(destination);
const tmpRoot = resolve(tmpdir());
const profile = await mkdtemp(join(tmpRoot, 'mpvnet-browser-fixture-'));
const browser = spawn(resolve(executable), [
    '--headless=new', '--disable-extensions', '--disable-background-networking', '--disable-sync',
    '--no-first-run', '--no-default-browser-check', '--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--remote-debugging-port=0', '--autoplay-policy=no-user-gesture-required', `--user-data-dir=${profile}`, 'about:blank',
], { stdio: 'ignore', windowsHide: true });
let startupError;
browser.on('error', error => { startupError = error; });
const browserExit = new Promise(resolve => browser.once('close', resolve));
let socket;
try {
    const port = await until(async () => {
        if (startupError) throw startupError;
        if (browser.exitCode !== null) throw new Error(`Browser exited with code ${browser.exitCode}`);
        const debugFile = await readFile(join(profile, 'DevToolsActivePort'), 'utf8').catch(() => '');
        return /^[0-9]+/.exec(debugFile)?.[0];
    }, 'the isolated Chromium debugger');
    const target = await until(async () => {
        const tabs = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
        return tabs.find(tab => tab.type === 'page');
    }, 'the test tab');
    socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
        socket.addEventListener('open', resolve, { once: true });
        socket.addEventListener('error', reject, { once: true });
    });
    let sequence = 0;
    const pending = new Map();
    function command(method, params = {}) {
        const id = ++sequence;
        return new Promise((resolve, reject) => {
            const deadline = setTimeout(() => {
                pending.delete(id);
                reject(new Error(`Chromium command timed out: ${method}`));
            }, 8000);
            pending.set(id, message => {
                clearTimeout(deadline);
                if (message.error) reject(new Error(message.error.message)); else resolve(message.result);
            });
            socket.send(JSON.stringify({ id, method, params }));
        });
    }
    let routeError;
    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.id) {
            pending.get(message.id)?.(message);
            pending.delete(message.id);
        } else if (message.method === 'Fetch.requestPaused') {
            const { requestId, request } = message.params;
            const match = cases.find(item => item.page === request.url);
            const routed = match ? command('Fetch.fulfillRequest', {
                requestId, responseCode: 200, responseHeaders: [{ name: 'Content-Type', value: 'text/html; charset=utf-8' }],
                body: Buffer.from(fixturePage(containers[new URL(match.page).hostname])).toString('base64'),
            }) : command('Fetch.failRequest', { requestId, errorReason: 'BlockedByClient' });
            routed.catch(error => { routeError = error; });
        }
    });
    async function evaluate(expression, contextId) {
        if (routeError) throw routeError;
        const reply = await command('Runtime.evaluate', { expression, contextId, awaitPromise: true, returnByValue: true });
        if (reply.exceptionDetails) throw new Error(reply.exceptionDetails.exception?.description || reply.exceptionDetails.text);
        return reply.result.value;
    }
    await command('Fetch.enable');
    const version = await command('Browser.getVersion');
    const report = {
        browser: version.product, userAgent: version.userAgent, userscriptSha256: createHash('sha256').update(script).digest('hex'),
        route: 'all page network requests intercepted; fixture responses only',
        dispatch: 'trusted Chromium mouse input; window.open captured locally',
        cases: [],
    };
    async function clickAt(point) {
        for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
            await command('Input.dispatchMouseEvent', {
                ...point, type, button: type === 'mouseMoved' ? 'none' : 'left', clickCount: 1,
            });
        }
    }
    let firstConfig;
    // Seed the legacy settings fixture independently of the order in the shared file.
    for (const item of [reloadCase, ...cases.filter(row => row !== reloadCase)]) {
        await command('Page.navigate', { url: item.page });
        await until(() => evaluate(`location.href === ${JSON.stringify(item.page)} && document.querySelector('video')?.readyState > 0`), 'fixture media metadata');
        const {frameTree} = await command('Page.getFrameTree');
        const {executionContextId} = await command('Page.createIsolatedWorld', {
            frameId: frameTree.frame.id, worldName: 'kit-userscript-fixture',
        });
        const inScript = expression => evaluate(expression, executionContextId);
        await inScript(`
            const video = document.querySelector('video');
            const storage = new Map();
            window.fixture = {handoffs: [], pauseEvents: 0, trusted: false};
            window.GM_getValue = key => structuredClone(storage.get(key));
            window.GM_setValue = (key, value) => storage.set(key, structuredClone(value));
            window.open = (url, target) => {
                fixture.handoffs.push({url, target, time: video.currentTime, playingAtHandoff: !video.paused});
                return null;
            };
            document.addEventListener('click', event => {
                if (event.target.matches(${JSON.stringify(buttonSelector)})) fixture.trusted = event.isTrusted;
            }, true);
            video.addEventListener('pause', () => { fixture.pauseEvents++; });
            const bindings = {};
            const listen = document.addEventListener.bind(document);
            document.addEventListener = (type, ...args) => {
                bindings[type] = (bindings[type] || 0) + 1;
                return listen(type, ...args);
            };
            // Keep the test probe in the userscript world, outside the page and the shipped code.
            let panelRoot;
            const attachShadow = Element.prototype.attachShadow;
            Element.prototype.attachShadow = function (options) {
                const root = attachShadow.call(this, options);
                if (this.id === 'mpvnet-kit-external-player-settings') panelRoot = root;
                return root;
            };
        `);
        // Preview 5 stored the blue icon on both sites. Keep an independently edited
        // icon on the other site while upgrading the button exercised by this fixture.
        const isYouTube = new URL(item.page).hostname === 'www.youtube.com';
        const playerName = isYouTube ? 'YouTube 续看' : 'MPVNET';
        const legacy = item === migrationCase;
        if (legacy) {
            const savedConfig = structuredClone(firstConfig);
            delete savedConfig.global.kitButtonDefaultsVersion;
            Object.assign(savedConfig.global, { buttonScale: '0.75', buttonXCoord: 21, buttonYCoord: 13 });
            for (const player of savedConfig.players) {
                const preset = player.name === playerName;
                player.icon = preset ? oldIcon : 'custom-other-site-icon';
                player.iconSize = preset ? 50 : '50';
                player.presetEvent.pauseAuto = player.presetEvent.syncTime = preset;
            }
            savedConfig.global.parser.ytdlp.regex = ['^https://www\\.bilibili\\.com/bangumi/'];
            savedConfig.players.push({...savedConfig.players[1], readonly: false, enable: false,
                name: 'Local <player>', playEvent: 'document.documentElement.dataset.customEvent = "legacy <text>"'});
            savedConfig.players.push({...savedConfig.players.at(-1),
                playEvent: 'document.documentElement.dataset.customEvent = "second legacy preset"'});
            for (const player of savedConfig.players) { delete player.eventId; delete player.legacyName; delete player.legacyIndex; }
            await inScript(`GM_setValue('config', ${JSON.stringify(savedConfig)})`);
        }
        await inScript(script);
        if (item.button === false) {
            await until(() => inScript('currentUrl === location.href'), `route check for ${item.name}`);
            assert.equal(item.handoff, null);
            assert.equal(await inScript(`document.querySelector(${JSON.stringify(buttonSelector)})`), null);
            const state = await inScript('({...fixture, page: location.href})');
            assert.deepEqual(state.handoffs, []);
            report.cases.push({name: item.name, ...state, button: false});
            continue;
        }
        const coordinates = await until(() => inScript(`(() => {
            const button = document.querySelector(${JSON.stringify(buttonSelector)});
            if (!button) return null;
            const rect = button.getBoundingClientRect();
            const x = rect.left + rect.width / 2, y = rect.top + rect.height / 2;
            return document.elementFromPoint(x, y) === button ? {x, y} : null;
        })()`), 'a clickable userscript button');
        const background = await until(() => inScript(`document.querySelector(${JSON.stringify(buttonSelector)})?.style.backgroundImage`), 'the rendered player icon');
        assert.equal(background, 'url("' + purpleIcon + '")');
        const geometry = `(() => {
            const r=document.querySelector(${JSON.stringify(buttonSelector)}).getBoundingClientRect();
            return [r.width, r.height, r.left, innerHeight-r.bottom];
        })()`;
        const expectedRect = legacy ? [22.5, 22.5, 21, 13] : [30, 30, 0, 0];
        assert.deepEqual(await inScript(geometry), expectedRect);
        const activeConfig = await inScript('currentConfig');
        if (legacy) {
            const custom = activeConfig.players.find(player => player.name !== playerName);
            assert.equal(custom.icon, 'custom-other-site-icon');
            assert.equal(custom.iconSize, '50');
            assert.equal(custom.presetEvent.syncTime, false);
            assert.equal(custom.presetEvent.pauseAuto, false);
            assert.equal(activeConfig.global.buttonScale, '0.75');
        } else {
            firstConfig ??= activeConfig;
            assert(firstConfig.players.every(player => player.icon === purpleIcon && player.iconSize === 30 &&
                player.presetEvent.syncTime && player.presetEvent.pauseAuto));
        }
        await inScript(`(async () => {
            const video = document.querySelector('video');
            video.playbackRate = 0.25;
            video.currentTime = ${item.time};
            await new Promise(resolve => video.addEventListener('seeked', resolve, {once: true}));
            await video.play();
        })()`);
        for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
            await command('Input.dispatchMouseEvent', {
                ...coordinates, type, button: type === 'mouseMoved' ? 'none' : 'left', clickCount: 1,
            });
            if (type === 'mouseMoved') assert.deepEqual(await inScript(geometry), expectedRect);
        }
        if (item.handoff === null) {
            // The watch route can have a button while its video ID is invalid.
            const state = await inScript('({...fixture, page: location.href, paused: video.paused, toast: toastDiv.textContent})');
            assert(state.trusted && state.toast && !state.paused);
            assert.deepEqual(state.handoffs, []);
            report.cases.push({name: item.name, ...state, button: true});
            continue;
        }
        const state = await until(() => inScript(`fixture.handoffs.length && fixture.pauseEvents && {
            ...fixture, paused: document.querySelector('video').paused, page: location.href
        }`), 'a single handler hand-off and native media pause');
        assert.equal(state.page, item.page);
        assert.equal(state.handoffs.length, 1);
        assert.equal(state.pauseEvents, 1);
        assert(state.trusted && state.paused);
        const handoff = state.handoffs[0];
        const prefix = 'ush://MPVNET?';
        assert(handoff.url.startsWith(prefix) && handoff.playingAtHandoff);
        assert.equal(handoff.target, '_self');
        const decoded = gunzipSync(Buffer.from(handoff.url.slice(prefix.length), 'base64')).toString('utf8');
        assert.equal(decoded, JSON.stringify(item.handoff), item.name);
        await command('Input.dispatchKeyEvent', {type: 'keyDown', key: 'e', code: 'KeyE', modifiers: 3});
        await command('Input.dispatchKeyEvent', {type: 'keyUp', key: 'e', code: 'KeyE', modifiers: 3});
        assert.equal(await evaluate("document.getElementById('mpvnet-kit-external-player-settings-frame').contentDocument.getElementById('mpvnet-kit-external-player-settings').shadowRoot"), null);
        const panel = await until(() => inScript(`(() => {
            const doc=panelRoot;
            const tabs=[...(doc?.querySelectorAll('.tab [name="iconSize"]') || [])];
            if (tabs.length !== ${activeConfig.players.length}) return null;
            const coords=['buttonXCoord','buttonYCoord'].map(id => doc.getElementById(id).value);
            const players=tabs.map(input => {
                const tab=input.closest('.tab');
                const check=name=>tab.querySelector('[name="'+name+'"]').checked;
                return {size:input.value, pause:check('pauseAuto'), sync:check('syncTime')};
            });
            return {coords,players};
        })()`), 'settings panel controls for both sites');
        assert.deepEqual(panel.coords, expectedRect.slice(2).map(String));
        assert.deepEqual(panel.players, activeConfig.players.map(p => ({
            size:String(p.iconSize), pause:p.presetEvent.pauseAuto, sync:p.presetEvent.syncTime,
        })));
        // A synthetic click cannot commit even when issued by the isolated test probe.
        const before = await inScript("GM_getValue('preferences')");
        const original = await inScript("GM_getValue('config') || null");
        assert.equal(await inScript("panelRoot.querySelector('[name=playEvent]')"), null);
        if (legacy) {
            const key = await inScript("panelRoot.querySelector('[name=eventKey]').value");
            assert.equal(key, 'playEvent:legacy-3');
            await inScript("currentParser.play(currentConfig.players[2])");
            assert.equal(await evaluate('document.documentElement.dataset.customEvent'), 'legacy <text>');
            await inScript(`GM_setValue(${JSON.stringify(key)}, 'document.documentElement.dataset.customEvent = player.name')`);
        }
        const saveButton = await inScript(`(() => {
            panelRoot.querySelector('[name="iconSize"]').value = '50';
            const save = panelRoot.getElementById('save-button');
            save.click();
            const rect = save.getBoundingClientRect();
            const frame = settingsPanel.host.getBoundingClientRect();
            return {x: frame.left + rect.left + rect.width / 2, y: frame.top + rect.top + rect.height / 2};
        })()`);
        assert.deepEqual(await inScript("GM_getValue('preferences')"), before);
        for (const type of ['mousePressed', 'mouseReleased']) {
            await command('Input.dispatchMouseEvent', {...saveButton, type, button: 'left', clickCount: 1});
        }
        const saved = await inScript("loadConfig()");
        assert.equal(await inScript("panelRoot.querySelectorAll('.tab[readonly=true] [name=closeAuto]').length"), 0);
        assert.equal(await inScript("panelRoot.querySelectorAll('[name=closeAuto]').length"), legacy ? 2 : 0);
        assert.equal(saved.players[0].iconSize, '50');
        assert.deepEqual(saved.players.map(p => p.name), before.players.map(p => p.name));
        assert(saved.players.every(p => !Object.hasOwn(p, 'playEvent')));
        assert.deepEqual(await inScript("GM_getValue('config') || null"), original);
        if (legacy) {
            await inScript("currentParser.play(currentConfig.players[2])");
            assert.equal(await evaluate('document.documentElement.dataset.customEvent'), 'Local <player>');
            await inScript("currentParser.play(currentConfig.players[3])");
            assert.equal(await evaluate('document.documentElement.dataset.customEvent'), 'second legacy preset');
            const keys = await inScript(`(() => {
                const original = panelRoot.querySelector('[name="eventKey"]');
                const name = original.closest('.tab').querySelector('[name="name"]');
                name.value = 'Renamed'; name.dispatchEvent(new Event('input'));
                panelRoot.getElementById('add-tab-button').click();
                const added = panelRoot.querySelector('.tab.active');
                const reused = added.querySelector('[name="name"]');
                reused.value = 'Local <player>'; reused.dispatchEvent(new Event('input'));
                return [...panelRoot.querySelectorAll('[name="eventKey"]')].map(input => input.value);
            })()`);
            assert.deepEqual(keys.slice(0, 2), ['playEvent:legacy-3', 'playEvent:legacy-4']);
            assert.match(keys[2], /^playEvent:[a-f0-9-]{36}$/);
            for (const type of ['mousePressed', 'mouseReleased']) {
                await command('Input.dispatchMouseEvent', {...saveButton, type, button:'left', clickCount:1});
            }
            const recs = await inScript('loadConfig().players.slice(2)');
            assert.deepEqual(recs.map(p => p.name), ['Renamed', 'Local <player>', 'Local <player>']);
            assert.deepEqual(recs.map(p => 'playEvent:' + p.eventId), keys);
            assert.deepEqual(await inScript('loadConfig().players.slice(2).map(customPlayEvent)'), [
                'document.documentElement.dataset.customEvent = player.name',
                'document.documentElement.dataset.customEvent = "second legacy preset"', '',
            ]);
        }
        if (legacy) {
            // A user preset may even have the exact display name of a built-in one.
            await inScript(`(() => {
                const tab = panelRoot.querySelector('[name=eventKey]').closest('.tab');
                tab.querySelector('[name=name]').value = 'YouTube 续看';
                tab.querySelector('[name=enable]').checked = true;
                document.documentElement.dataset.customEvent = '';
            })()`);
            await clickAt(saveButton);
            await inScript('currentParser.play(currentConfig.players[2])');
            assert.equal(await evaluate('document.documentElement.dataset.customEvent'), 'YouTube 续看');
            assert.equal(await inScript("panelRoot.querySelector('[name=eventKey]').value"), 'playEvent:legacy-3');
            assert.deepEqual(await inScript("currentConfig.players.filter(p => p.name === 'YouTube 续看' && applicablePlayer(p)).map(playerKey)"), ['legacy-3']);
            await clickAt(saveButton);
            assert.equal(await inScript('loadConfig().players[2].eventId'), 'legacy-3');
        }
        assert.deepEqual(saved.players.map(p => p.presetEvent), before.players.map(p => p.presetEvent));
        assert.equal(Number(saved.global.buttonXCoord), expectedRect[2]);
        assert.equal(Number(saved.global.buttonYCoord), expectedRect[3]);
        if (item === reloadCase) {
            // This site's player can reload the same element first and update ?p= later.
            await inScript(`(async () => {
                toggleSettings();
                video.load();
                await new Promise(resolve => video.addEventListener('loadedmetadata', resolve, {once:true}));
                video.currentTime = 16.25;
                await new Promise(resolve => video.addEventListener('seeked', resolve, {once:true}));
            })()`);
            await delay(750);
            await evaluate("history.pushState({}, '', '?p=4')");
            await until(() => inScript('currentUrl === location.href'), 'part route after media reload');
            await clickAt(coordinates);
            const request = await inScript('fixture.handoffs[1]?.url');
            assert(request?.startsWith(prefix));
            report.mediaBeforeRoute = JSON.parse(gunzipSync(Buffer.from(request.slice(prefix.length), 'base64')).toString('utf8'));
            assert.equal(report.mediaBeforeRoute, 'https://www.bilibili.com/video/BV1ABcDe12FG?p=4&t=16');
        }
        if (item === navigationCase) {
            await evaluate(`window.siteKeys = 0; document.addEventListener('keydown', e => {
                if (e.key === 'k' && !e.target.matches('input, textarea')) { window.siteKeys++; e.preventDefault(); }
            }, true)`);
            await inScript(`(() => {
                panelRoot.getElementById('add-tab-button').click();
                const input = panelRoot.querySelector('.tab.active [name="name"]');
                input.value = 'P'; input.focus(); input.setSelectionRange(1, 1);
            })()`);
            await command('Input.dispatchKeyEvent', {type:'keyDown', key:'k', code:'KeyK', text:'k', windowsVirtualKeyCode:75});
            await command('Input.dispatchKeyEvent', {type:'keyUp', key:'k', code:'KeyK', windowsVirtualKeyCode:75});
            assert.equal(await inScript('panelRoot.activeElement.value'), 'Pk');
            assert.equal(await evaluate('window.siteKeys'), 0);
            await command('Input.dispatchKeyEvent', {type:'keyDown', key:'e', code:'KeyE', modifiers:3});
            await command('Input.dispatchKeyEvent', {type:'keyUp', key:'e', code:'KeyE', modifiers:3});
            assert.equal(await inScript('settingsPanel.host.style.display'), 'none');

            // While this tab stays open, simulate another tab saving to GM storage.
            const remote = structuredClone(saved);
            remote.players[0].enable = false;
            remote.players.push({...remote.players[1], name:'Player 3', readonly:false, presetId:null, eventId:'remote'});
            await inScript(`GM_setValue('preferences', ${JSON.stringify(remote)})`);
            const drag = await inScript('(() => {const r=buttonDiv.getBoundingClientRect(); return {x:r.left+4,y:r.top+3}})()');
            for (const [type,delta] of [['mouseMoved',0],['mousePressed',0],['mouseMoved',45],['mouseReleased',45]]) {
                await command('Input.dispatchMouseEvent', {
                    x:drag.x+delta, y:drag.y-delta, type, button:type==='mouseMoved' && !delta?'none':'left',
                    buttons:type==='mousePressed' || type==='mouseMoved' && delta ? 1 : 0, clickCount:1,
                });
            }
            assert.deepEqual(await inScript("GM_getValue('preferences')"), remote);
            assert.deepEqual(await inScript("GM_getValue('buttonPosition')"), {buttonXCoord:45,buttonYCoord:45});
            await inScript('toggleSettings()');
            assert.equal(await inScript("panelRoot.querySelector('[name=eventKey]').value"), 'playEvent:remote');
            // Disjoint edits merge. A conflict on the same field retains the committed value.
            await inScript(`panelRoot.querySelector('[name=iconSize]').value = '39';
                const remote = loadConfig();
                remote.players[0].enable = true;
                remote.players[2].name = 'Renamed remotely';
                storePreferences(remote);
                storePosition({buttonXCoord:46,buttonYCoord:55})`);
            await clickAt(saveButton);
            const merged = await inScript('loadConfig()');
            assert.equal(merged.players[0].iconSize, '39');
            assert.equal(merged.players[0].enable, true);
            assert.equal(merged.players[2].name, 'Renamed remotely');
            assert.equal(merged.players[2].eventId, 'remote');
            assert.deepEqual([merged.global.buttonXCoord, merged.global.buttonYCoord], [46,55]);
            await inScript(`panelRoot.querySelector('[name=iconSize]').value = '31';
                const conflict = loadConfig();
                conflict.players[0].iconSize = '33';
                storePreferences(conflict)`);
            await clickAt(saveButton);
            assert.equal(await inScript('loadConfig().players[0].iconSize'), '33');
            assert.equal(await inScript('toastDiv.textContent === translation.editConflict'), true);
            await inScript('toggleSettings()');
            report.storage = {drag:[45,45], remoteEventId:'remote', merged:[46,55], conflictKept:'33'};

            const navigate = async path => {
                await evaluate(`history.pushState({}, '', ${JSON.stringify(path)})`);
                await until(() => inScript('currentUrl === location.href'), 'userscript navigation refresh');
            };
            const autoConfig = structuredClone(saved);
            for (const player of autoConfig.players) {
                player.presetEvent.playAuto = true;
                player.enable = player.name === 'MPVNET';
            }
            await inScript(`GM_setValue('preferences', ${JSON.stringify(autoConfig)})`);
            await navigate('/feed/subscriptions');
            await navigate('/results?search_query=fixture');
            await navigate('/watch?v=b2CD_123-xY');
            await delay(650);
            assert.equal(await inScript('fixture.handoffs.length'), 1);
            assert.equal(await inScript(`document.querySelectorAll(${JSON.stringify(buttonSelector)}).length`), 0);

            autoConfig.players.find(player => player.name === 'YouTube 续看').enable = true;
            await inScript(`GM_setValue('preferences', ${JSON.stringify(autoConfig)})`);
            const requests = async () => (await inScript('fixture.handoffs.map(item => item.url)'))
                .map(url => JSON.parse(gunzipSync(Buffer.from(url.slice(prefix.length), 'base64')).toString('utf8')));
            const userPlay = async () => {
                const point = await inScript(`(() => {
                    const rect = document.querySelector(${JSON.stringify(buttonSelector)}).getBoundingClientRect();
                    return {x:rect.left+15,y:rect.top+15};
                })()`);
                await clickAt(point);
            };
            const reloadVideo = (seconds) => inScript(`(async () => {
                const loaded = new Promise(resolve => video.addEventListener('loadedmetadata', resolve, {once:true}));
                video.load();
                await loaded;
                video.currentTime = ${seconds};
                await new Promise(resolve => video.addEventListener('seeked', resolve, {once:true}));
            })()`);
            await inScript('video.currentTime=74; document.getElementById("movie_player").classList.add("ad-showing")');
            await navigate('/watch?v=c3CD_123-xY');
            await delay(700);
            assert.equal((await requests()).length, 1);
            await inScript('video.currentTime = 9.25');
            await inScript('document.getElementById("movie_player").classList.remove("ad-showing")');
            await until(() => inScript('fixture.handoffs.length === 2'), 'enabled site auto-play after pre-roll');
            assert.equal((await requests()).at(-1), 'https://www.youtube.com/watch?v=c3CD_123-xY&t=9');
            await navigate('/watch?v=c3CD_123-xY&si=fixture&list=PLtest&index=1&t=7');
            await delay(650);
            assert.equal((await requests()).length, 2);

            // URL first, old clock still visible, then another route before metadata arrives.
            await inScript('video.currentTime = 74');
            await navigate('/watch?v=d4CD_123-xY');
            await delay(650);
            assert.equal((await requests()).length, 2);
            await navigate('/watch?v=e5CD_123-xY');
            await delay(650);
            assert.equal((await requests()).length, 2);
            await reloadVideo(2.25);
            await until(() => inScript('fixture.handoffs.length === 3'), 'replacement media');
            assert.equal((await requests()).at(-1), 'https://www.youtube.com/watch?v=e5CD_123-xY&t=2');

            // A manual handoff consumes the pending automatic one.
            await navigate('/watch?v=f6CD_123-xY');
            await reloadVideo(6.25);
            await userPlay();
            await delay(750);
            assert.equal((await requests()).length, 4);
            assert.equal((await requests()).at(-1), 'https://www.youtube.com/watch?v=f6CD_123-xY&t=6');
            await navigate('/watch?v=g7CD_123-xY');
            await inScript('autoPlayDeadline = performance.now() - 1');
            await reloadVideo(7);
            await delay(650);
            assert.equal(await inScript('pendingAutoPlay.length'), 0);
            assert.equal((await requests()).length, 4);
            await navigate('/watch?v=h8CD_123-xY');
            autoConfig.players[1].enable = false;
            await inScript(`GM_setValue('preferences', ${JSON.stringify(autoConfig)})`);
            await reloadVideo(8);
            await delay(650);
            assert.equal(await inScript('pendingAutoPlay.length'), 0);
            assert.equal((await requests()).length, 4);

            // Click the old button immediately after a URL change, before the next poll.
            autoConfig.players[1].enable = true;
            await inScript(`GM_setValue('preferences', ${JSON.stringify(autoConfig)})`);
            await navigate('/watch?v=i9CD_123-xY');
            await inScript("history.pushState({}, '', '/watch?v=j0CD_123-xY')");
            await userPlay();
            assert.equal(await inScript('currentPageKey'), 'j0CD_123-xY');
            assert.equal((await requests()).length, 4);
            await reloadVideo(12.25);
            await userPlay();
            await delay(650);
            assert.equal((await requests()).length, 5);
            assert.equal((await requests()).at(-1), 'https://www.youtube.com/watch?v=j0CD_123-xY&t=12');

            // Disable sync while a valid source time, playlist and index remain in the URL.
            autoConfig.players[1].presetEvent.playAuto = false;
            autoConfig.players[1].presetEvent.syncTime = false;
            await inScript(`GM_setValue('preferences', ${JSON.stringify(autoConfig)})`);
            const samples = [['42s',42],['1m2s',62],['42',42],['bad',0]];
            for (const [i,[stamp,seconds]] of samples.entries()) {
                const url = '/watch?v=' + i + 'sCD_123-xY&list=PLtest&index=3';
                await navigate(url + '&t=' + stamp);
                await userPlay();
                assert.equal((await requests()).at(-1), 'https://www.youtube.com' + url + (seconds ? '&t=' + seconds : ''));
            }
            assert.deepEqual(await inScript('bindings'), {
                loadedmetadata:1, keydown:1, fullscreenchange:1, click:1, mouseup:1, mousemove:1,
            });
            report.navigation = {siteKeys:0, typedName:'Pk', bindings:await inScript('bindings'),
                autoHandoffs:2, manualRace:1, timedOut:0, disabled:0, requests:await requests()};
        }
        report.cases.push({ name: item.name, ...state, decoded, buttonRect:expectedRect, panel });
    }
    await writeFile(join(destination, 'handoff.json'), JSON.stringify(report, null, 2) + '\n', { flag: 'wx' });
    console.log(`${report.cases.length} Chromium hand-off checks passed (${report.browser}).`);
} finally {
    socket?.close();
    if (browser.exitCode === null && browser.signalCode === null) browser.kill();
    await Promise.race([browserExit, delay(4000, null, { ref: false })]);
    assert(dirname(profile) === tmpRoot && basename(profile).startsWith('mpvnet-browser-fixture-'));
    await rm(profile, { recursive: true, force: true, maxRetries: 15, retryDelay: 100 });
}
