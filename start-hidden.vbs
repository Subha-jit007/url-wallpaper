' Launches the wallpaper with NO visible console window.
' Used for the desktop shortcut and for "Start with Windows".
Set sh = CreateObject("WScript.Shell")
here = Left(WScript.ScriptFullName, InStrRev(WScript.ScriptFullName, "\"))
sh.CurrentDirectory = here
sh.Run """" & here & "node_modules\.bin\electron.cmd"" .", 0, False
