"use strict";

const menuId = "pindo-selection";
const host = "cn.pindo.selection.preview";

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({
      id: menuId,
      title: "添加到 PinDo",
      contexts: ["selection"]
    });
  });
});

// The only data leaving this extension is the explicit selection, via native messaging.
function showHelp(reason) {
  chrome.windows.create({
    type: "popup",
    url: chrome.runtime.getURL("help.html#" + reason),
    width: 430,
    height: 320
  });
}

chrome.contextMenus.onClicked.addListener(info => {
  if (info.menuItemId !== menuId) return;
  const text = info.selectionText;
  if (typeof text !== "string" || !text.trim() || text.length > 4096) {
    showHelp("selection");
    return;
  }
  chrome.runtime.sendNativeMessage(host, { text }, response => {
    if (chrome.runtime.lastError || !response) return showHelp("setup");
    if (response.status === "accepted") return;
    showHelp(["offline", "busy", "selection"].includes(response.status)
      ? response.status : "setup");
  });
});
