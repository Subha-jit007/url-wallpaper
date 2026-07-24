@echo off
REM Double-click to start the live wallpaper. Opens a small console you can close.
cd /d "%~dp0"
echo Starting url-wallpaper...
call ".\node_modules\.bin\electron.cmd" .
