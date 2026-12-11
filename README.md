# Mypad

A lightweight Notepad-style text editor for Windows, built with WPF on .NET 10.

## Features

- Open, edit and save plain-text files (`.txt`, `.csv`, `.log`, `.md`, `.json`, `.xml`, …) up to 10 MB
- Encoding picker: UTF-8, UTF-8 with BOM, UTF-16 LE/BE, ANSI (Windows-1252)
- Drag-and-drop files onto the window
- Command-line launch: `mypad notes.txt` (a missing file is created on first save)
- Unsaved-changes prompt, undo/redo, and remembered window size/position

## Build and install

Requires the .NET 10 SDK. From the project folder:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
powershell -ExecutionPolicy Bypass -File install.ps1
```

`install.ps1` installs for the current user only (no admin rights): it copies `Mypad.exe` to `%LOCALAPPDATA%\Programs\Mypad`, adds that folder to your user PATH, and creates a Start menu shortcut.
