// Node test with mocked browser APIs. Never loads a browser or writes registry entries.
"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs"), path = require("node:path"), vm = require("node:vm");
const pack = path.join(__dirname, "便携组件");
const manifest = require("./便携组件/扩展/manifest.json");
const native = require("./便携组件/cn.pindo.selection.preview.json");
assert.deepEqual(manifest.permissions, ["contextMenus", "nativeMessaging"]);
for (const field of ["host_permissions", "content_scripts", "optional_permissions", "externally_connectable"])
  assert(!(field in manifest));
const key = Buffer.from(manifest.key, "base64");
const id = require("node:crypto").createHash("sha256").update(key).digest("hex").slice(0,32)
  .replace(/./g, x => String.fromCharCode(97 + parseInt(x,16)));
assert.deepEqual(native.allowed_origins, ["chrome-extension://" + id + "/"]);
assert(fs.readFileSync(path.join(__dirname, "SelectionHost.cs"), "utf8").includes(native.allowed_origins[0]));
assert(fs.existsSync(path.join(pack,native.path)));
assert(fs.existsSync(path.join(pack,"扩展",manifest.icons[96])));

let installed, click, menu, calls = [], popups = [], status = "accepted";
const chrome = {
  runtime: {
    onInstalled: {addListener(fn) { installed=fn; }},
    getURL: x => x,
    sendNativeMessage(target,data,cb) { calls.push([target,JSON.stringify(data)]); cb({status}); }
  },
  contextMenus: {
    onClicked: {addListener(fn) {click=fn;}},
    removeAll(fn) {menu = null; fn();},
    create(m) {menu=m;}
  },
  windows: {create(w) { popups.push(w.url); }}
};
vm.runInNewContext(fs.readFileSync(path.join(pack,"扩展",manifest.background.service_worker),"utf8"),{chrome});
installed();
installed();
assert.equal(menu.title, "添加到 PinDo");
assert.equal(menu.contexts.join(","),"selection");
const selectionText = "明天交材料🍀";
click({menuItemId:"wrong",selectionText});
assert.equal(calls.length,0);
const send = text => click({menuItemId:menu.id,selectionText:text, pageUrl:"不要发送",linkUrl:"不要发送"});
send(selectionText);
assert.deepEqual(calls,[[native.name,JSON.stringify({text:selectionText})]]);
assert.deepEqual(popups,[]);
send("  ");
send("字".repeat(4097));
assert.equal(calls.length,1);
assert.deepEqual(popups,["help.html#selection","help.html#selection"]);
for (const code of ["offline","busy","selection","unknown"]) {
  status=code;
  send(selectionText);
  assert.equal(popups.pop(),"help.html#"+(code==="unknown"?"setup":code));
}
chrome.runtime.lastError = {message:"native host unavailable"};
send(selectionText);
assert.equal(popups.pop(),"help.html#setup");
console.log("PASS fixed extension ID, minimal permissions, right click, selection only, error pages");
