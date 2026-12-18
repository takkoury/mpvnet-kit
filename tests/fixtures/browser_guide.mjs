// node tests/fixtures/browser_guide.mjs <Chromium executable> <new evidence directory>
import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { copyFile, mkdir, readFile, writeFile } from 'node:fs/promises';
import { dirname, join, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';

const [executable, evidence] = process.argv.slice(2);
assert(executable && evidence, 'Supply a Chromium executable and a new evidence directory.');
const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const output = resolve(evidence);
const target = join(output, '测试 配置');
const templates = join(target, 'browser');
const profile = join(output, 'browser-profile');
await mkdir(output);
await mkdir(templates, { recursive: true });
for (const name of ['external-player.user.js', 'guide.html']) {
    await copyFile(join(root, 'config', 'browser', name), join(templates, name));
}

const generator = [
    "$ErrorActionPreference = 'Stop'",
    "$ProgressPreference = 'SilentlyContinue'",
    '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)',
    'Import-Module $env:MPVNET_GUIDE_MODULE',
    '$root = $env:MPVNET_GUIDE_TARGET',
    'Get-KitBrowserGuide $root @{bilibili=$true;youtube=$true}',
    'Get-KitBrowserGuide $root @{bilibili=$true;youtube=$false}',
    'Get-KitBrowserGuide $root @{bilibili=$false;youtube=$true}',
    'Get-KitBrowserGuide $root @{bilibili=$false;youtube=$true}',
].join('\n');
const generated = execFileSync('powershell.exe', [
    '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-EncodedCommand',
    Buffer.from(generator, 'utf16le').toString('base64'),
], {
    encoding: 'utf8',
    env: { ...process.env, MPVNET_GUIDE_TARGET: target, MPVNET_GUIDE_MODULE: join(root, 'tools', 'browser-connection.psm1') },
    windowsHide: true, timeout: 20000,
}).trim().split(/\r?\n/);
assert.equal(generated.length, 4);
assert.equal(generated[3], generated[2]);
assert.equal(new Set(generated.slice(0, 3)).size, 3);
assert.equal(await readFile(join(target, 'kit-tools', 'browser', 'selected.txt'), 'utf8'),
    dirname(generated[2]).split(/[\\/]/).at(-1));
for (const [index, selected] of [['bilibili', 'youtube'], ['bilibili'], ['youtube']].entries()) {
    const script = await readFile(join(dirname(generated[index]), 'external-player.user.js'), 'utf8');
    const matches = [...script.matchAll(/^\/\/ @match +https:\/\/www\.(bilibili|youtube)\.com\/\*$/gm)]
        .map(match => match[1]);
    assert.deepEqual(matches, selected);
}

const browser = spawn(resolve(executable), [
    '--headless=new', '--disable-background-networking', '--disable-extensions', '--disable-sync',
    '--no-first-run', '--no-default-browser-check', '--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--remote-debugging-port=0', '--window-size=1100,800', '--user-data-dir=' + profile,
    'about:blank',
], { stdio: 'ignore', windowsHide: true });
const exited = new Promise(resolveExit => browser.once('exit', resolveExit));
let failure;
browser.once('error', error => { failure = error; });

async function until(read, description) {
    const deadline = Date.now() + 12000;
    while (Date.now() < deadline) {
        if (failure) throw failure;
        const value = await read();
        if (value) return value;
        await delay(50);
    }
    throw new Error('Waiting for ' + description);
}

let socket;
try {
    const port = await until(async () => {
        try { return (await readFile(join(profile, 'DevToolsActivePort'), 'utf8')).split(/\r?\n/)[0]; }
        catch (error) {
            // On Windows the new file can still be locked by Chromium's writer.
            if (error.code === 'ENOENT' || error.code === 'EBUSY') return null;
            throw error;
        }
    }, 'Chromium debugging port');
    const endpoint = 'http://127.0.0.1:' + port;
    const targets = await (await fetch(endpoint + '/json/list')).json();
    socket = new WebSocket(targets.find(item => item.type === 'page').webSocketDebuggerUrl);
    await new Promise((done, rejected) => {
        socket.addEventListener('open', done, { once: true });
        socket.addEventListener('error', rejected, { once: true });
    });
    const pending = new Map();
    const errors = [];
    const network = [];
    let sequence = 0;
    socket.addEventListener('message', event => {
        const reply = JSON.parse(event.data);
        if (reply.method === 'Runtime.exceptionThrown') errors.push(reply.params.exceptionDetails.text);
        if (reply.method === 'Network.requestWillBeSent') network.push(reply.params.request.url);
        const callback = pending.get(reply.id);
        if (!callback) return;
        pending.delete(reply.id);
        if (reply.error) callback.reject(new Error(reply.error.message));
        else callback.resolve(reply.result);
    });
    function command(method, params = {}) {
        const id = ++sequence;
        return new Promise((resolve, reject) => {
            pending.set(id, { resolve, reject });
            socket.send(JSON.stringify({ id, method, params }));
        });
    }
    async function evaluate(expression) {
        const reply = await command('Runtime.evaluate', { expression, returnByValue: true });
        if (reply.exceptionDetails) throw new Error(reply.exceptionDetails.exception?.description || reply.exceptionDetails.text);
        return reply.result.value;
    }
    async function open(path, hash = '') {
        const url = pathToFileURL(path).href + hash;
        await command('Page.navigate', { url });
        await until(() => evaluate('location.href === ' + JSON.stringify(url) + ' && document.readyState === "complete"'), url);
    }
    async function shown(id, focus = false) {
        await until(() => evaluate('document.querySelector("nav a[aria-current]")?.hash === ' + JSON.stringify('#' + id)), id + ' navigation');
        const heading = await evaluate('document.getElementById(' + JSON.stringify(id + '-title') + ').getBoundingClientRect().toJSON()');
        const nav = await evaluate('document.querySelector("nav").getBoundingClientRect().toJSON()');
        assert(heading.top >= nav.bottom && heading.top < await evaluate('innerHeight'), id + ' heading must be visible below the navigation');
        if (focus) assert.equal(await evaluate('document.activeElement.id'), id);
        assert(await evaluate('document.documentElement.scrollWidth <= document.documentElement.clientWidth'));
    }
    async function click(selector) {
        const point = await evaluate('(() => { const link = document.querySelector(' + JSON.stringify(selector) +
            '); link.scrollIntoView({block:"center"}); const r = link.getBoundingClientRect();' +
            'const x = r.left + r.width/2, y = r.top + r.height/2; ' +
            'return link.contains(document.elementFromPoint(x,y)) ? {x,y} : null; })()');
        assert(point, selector + ' is clickable');
        await command('Input.dispatchMouseEvent', { ...point, type: 'mousePressed', button: 'left', clickCount: 1 });
        await command('Input.dispatchMouseEvent', { ...point, type: 'mouseReleased', button: 'left', clickCount: 1 });
    }
    async function key(key, code, windowsVirtualKeyCode) {
        for (const type of ['rawKeyDown', 'keyUp']) {
            await command('Input.dispatchKeyEvent', { type, key, code, windowsVirtualKeyCode });
        }
    }
    async function capture(name) {
        const shot = await command('Page.captureScreenshot', { format: 'png' });
        await writeFile(join(output, name + '.png'), Buffer.from(shot.data, 'base64'));
    }
    async function sites() {
        return evaluate('[...document.querySelectorAll("[data-site]")]' +
            '.filter(el => getComputedStyle(el).display !== "none").map(el => el.dataset.site)');
    }

    async function checkSites(expected) {
        assert.deepEqual(await sites(), expected);
        const intro = await evaluate('document.querySelector("header p").innerText');
        assert.equal(intro.includes('B 站'), expected.includes('bilibili'));
        assert.equal(intro.includes('YouTube'), expected.includes('youtube'));
    }

    await command('Page.enable');
    await command('Runtime.enable');
    await command('Network.enable');
    const reducedMotion = { name: 'prefers-reduced-motion', value: 'reduce' };
    await command('Emulation.setEmulatedMedia', { features: [reducedMotion, { name: 'prefers-color-scheme', value: 'light' }] });
    await command('Emulation.setDeviceMetricsOverride', { width: 1100, height: 800, deviceScaleFactor: 1, mobile: false });

    await open(generated[1]);
    await shown('extension');
    // The shipped MPVNET preset uses the purple MPV icon, not its legacy blue icon.
    const source = await readFile(join(dirname(generated[1]), 'external-player.user.js'), 'utf8');
    const purpleIcon = /name: 'MPV',\s*system: 'windows',\s*icon: '([^']+)'/.exec(source)[1];
    assert.equal(await evaluate('document.querySelector("#try image").getAttribute("href")'), purpleIcon);
    assert(await evaluate('document.querySelector("#try image").getBoundingClientRect().width > 0'));
    const stores = await evaluate('[...document.querySelectorAll("#extension a[target=_blank]")].map(a => a.href)');
    assert.deepEqual(stores, [
        'https://microsoftedge.microsoft.com/addons/detail/tampermonkey/iikmkjmpaadaobahmlepeloendndfphd',
        'https://chromewebstore.google.com/detail/tampermonkey/dhdgffkkebhmkfjojejmpbldmpobfkfo',
    ]);
    await capture('01-extension');
    await evaluate('window.outgoing = []; document.addEventListener("click", event => {' +
        'const link = event.target.closest("a[target=_blank]"); if (!link) return;' +
        'event.preventDefault(); outgoing.push({href:link.href, trusted:event.isTrusted}); })');
    await click('#extension a[href^="https://microsoftedge"]');
    await click('#extension a[href^="https://chromewebstore"]');
    assert.deepEqual(await evaluate('outgoing'), stores.map(href => ({href, trusted: true})));
    await open(generated[1]);
    await key('Tab', 'Tab', 9);
    assert.equal(await evaluate('document.activeElement.hash'), '#extension');
    assert(await evaluate('document.activeElement.matches(":focus-visible")'));
    await key('Tab', 'Tab', 9);
    await key('Enter', 'Enter', 13);
    await shown('permission', true);
    await capture('02-permission');
    await click('#permission summary');
    assert.equal(await evaluate('document.querySelector("#permission details a").href'), 'https://www.tampermonkey.net/faq.php?locale=zh&q=Q209');
    await capture('02-permission-help');
    await click('nav a[href="#import"]');
    await shown('import', true);
    await capture('03-import');
    const expectedFolder = dirname(generated[1]) + sep;
    assert.equal(await evaluate("scriptFolderPath('file:///D:/guide.html#import')"), 'D:\\');
    assert.equal(await evaluate("scriptFolderPath('file://server/share/guide.html')"), '\\\\server\\share\\');
    // Exercise trusted clicks while keeping the system clipboard outside the fixture.
    await evaluate('Object.defineProperty(navigator.clipboard, "writeText", {' +
        'configurable:true, value:async value => {window.copiedPath=value;}})');
    await click('#copy-path');
    assert.equal(await evaluate('window.copiedPath'), expectedFolder);
    assert.equal(await evaluate('document.getElementById("copy-status").textContent'), '已复制文件夹路径。');
    assert(await evaluate('document.getElementById("manual-path").hidden'));
    await capture('03-clipboard-success');
    await evaluate('Object.defineProperty(navigator.clipboard, "writeText", {' +
        'configurable:true, value:async () => {throw new DOMException("Denied", "NotAllowedError");}})');
    await click('#copy-path');
    assert.equal(await evaluate('document.getElementById("script-path").value'), expectedFolder);
    assert.equal(await evaluate('document.querySelector("nav a[aria-current]").hash'), '#import');
    assert(await evaluate('(() => { const field=document.getElementById("script-path"); ' +
        'return document.activeElement === field && field.selectionStart === 0 && field.selectionEnd === field.value.length; })()'));
    await capture('03-clipboard-fallback');
    await click('nav a[href="#try"]');
    await shown('try', true);
    await checkSites(['bilibili']);
    await capture('04-bilibili');
    await evaluate('history.back()');
    await shown('import');
    await open(generated[2], '#try');
    await shown('try');
    await checkSites(['youtube']);
    await open(generated[0], '#import');
    await shown('import');
    assert.equal(await evaluate('document.querySelector("#import details").open'), false);
    await click('#import summary');
    assert.equal(await evaluate('document.querySelector("#import details").open'), true);
    await capture('03-original-player');
    await click('#import details a[href="#try"]');
    await shown('try', true);
    await checkSites(['bilibili', 'youtube']);
    const homepages = await evaluate('[...document.querySelectorAll("[data-site] a")].map(a => a.href)');
    assert.deepEqual(homepages, ['https://www.bilibili.com/', 'https://www.youtube.com/']);
    await capture('04-both');
    await evaluate('window.outgoing = []; document.addEventListener("click", event => {' +
        'const link = event.target.closest("[data-site] a"); if (!link) return;' +
        'event.preventDefault(); outgoing.push({href:link.href, trusted:event.isTrusted}); })');
    await click('[data-site="bilibili"] a');
    await click('[data-site="youtube"] a');
    assert.deepEqual(await evaluate('outgoing'), homepages.map(href => ({href, trusted: true})));
    await click('#try summary');
    assert.equal(await evaluate('document.querySelector("#try details").open'), true);
    const help = await evaluate('document.querySelector("#try details").innerText');
    assert.match(help, /Ctrl\+Alt\+E.*「启用」.*「按钮坐标」.*「重置」.*「保存」/);
    await evaluate('document.querySelector("#try details").scrollIntoView({block:"center"})');
    await capture('04-troubleshooting');

    const steps = ['extension', 'permission', 'import', 'try'];
    for (const [name, width, height] of [['wide', 1100, 800], ['narrow', 650, 773]]) {
        await command('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
        for (const [i, selection] of ['both', 'bilibili', 'youtube'].entries()) {
            for (const id of steps) {
                await open(generated[i], id === 'extension' ? '' : '#' + id);
                await shown(id);
                await capture(name + '-' + selection + '-' + id);
            }
        }
    }
    await command('Emulation.setDeviceMetricsOverride', { width: 320, height: 780, deviceScaleFactor: 1, mobile: false });
    for (const id of steps) {
        await open(generated[0], '#' + id);
        await shown(id);
    }
    assert.deepEqual(await sites(), ['bilibili', 'youtube']);
    await capture('04-both-narrow');
    await command('Emulation.setEmulatedMedia', { features: [reducedMotion, { name: 'prefers-color-scheme', value: 'dark' }] });
    await open(generated[0], '#permission');
    await shown('permission');
    await capture('02-permission-narrow-dark');
    await command('Emulation.setScriptExecutionDisabled', { value: true });
    // Load a different generated guide so the browser parses <noscript> from scratch.
    await open(generated[1], '#import');
    assert(await evaluate('document.getElementById("import").innerText.includes("手动打开本指南所在文件夹")'));
    assert.equal(await evaluate('document.getElementById("copy-path").getClientRects().length'), 0);
    assert.deepEqual(await sites(), ['bilibili']);
    await capture('03-offline-no-js');
    await command('Emulation.setScriptExecutionDisabled', { value: false });
    assert.deepEqual(errors, []);
    assert(network.every(url => url.startsWith('file:') || url.startsWith('data:image/')));
    const version = await command('Browser.getVersion');
    const report = { browser: version.product, stores, homepages, sites: ['both', 'bilibili', 'youtube', 'fallback'],
        keyboard: 'Tab and Enter with visible focus, then focus on the selected section',
        scriptFolder: expectedFolder, clipboardFallback: 'focused input with the folder path selected',
        narrowWidth: 320, requests: network.length };
    await writeFile(join(output, 'guide-test.json'), JSON.stringify(report, null, 2) + '\n');
    console.log(JSON.stringify(report));
} finally {
    socket?.close();
    if (browser.exitCode === null && browser.signalCode === null) browser.kill();
    await Promise.race([exited, delay(4000, null, { ref: false })]);
}
