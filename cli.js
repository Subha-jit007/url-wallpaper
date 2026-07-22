#!/usr/bin/env node
const { spawn } = require("child_process");
const path = require("path");

const url = process.argv[2];

if (!url) {
  console.log("Usage: url-wallpaper <website-url>");
  console.log("Example: url-wallpaper https://subhajitmahata.vercel.app");
  process.exit(1);
}

const electronBin = require("electron");
const child = spawn(electronBin, [path.join(__dirname, "main.js"), `--url=${url}`], {
  detached: true,
  stdio: "ignore",
});
child.unref();

console.log(`url-wallpaper: setting ${url} as your live desktop wallpaper...`);
console.log("A tray icon will appear, right-click it any time to change the URL, reload, or quit.");
