const { contextBridge, ipcRenderer } = require("electron");

contextBridge.exposeInMainWorld("wallpaperApi", {
  setUrl: (url) => ipcRenderer.send("set-url", url),
});
