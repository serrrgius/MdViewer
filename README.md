# MdViewer

A lightweight Markdown viewer for Windows. Double-click a `.md` file and it opens nicely typeset in your default browser — table of contents on the side, dark theme, syntax-highlighted code, tables, Mermaid diagrams and math.

No background processes, no file locks, no temp-file mess: the program renders the page and exits. Move or rename the folder immediately after opening.

![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-blue)
![C#](https://img.shields.io/badge/C%23-.NET%204.8-purple)
![Pandoc](https://img.shields.io/badge/Pandoc-3.x-green)
![License](https://img.shields.io/badge/License-MIT-lightgrey)

## Features

- **Table of contents** on the left with the current section highlighted (on narrow windows it becomes a ☰ button).
- **Light and dark theme** (defaults to the Windows setting), font size A− / A+.
- **Syntax highlighting** for code blocks, a Copy button on every block.
- **Tables, task lists, footnotes, GitHub alerts** (`> [!NOTE]`), **Mermaid** diagrams, **math** (`$...$`).
- **Edit** button opens the file in VS Code if installed, otherwise in Notepad; **PDF** prints or saves to PDF.
- Clicking the file path in the header copies it to the clipboard.
- Links to other `.md` files open through MdViewer too.

## Usage

| Action | How |
|---|---|
| Open a file | Double-click a `.md` file (or right-click → "Open with MdViewer") |
| Make it the default | Once: right-click a `.md` → "Open with" → "Choose another app" → MdViewer → "Always" |
| Register `.md` association | `MdViewer.exe /register` |
| Unregister | `MdViewer.exe /unregister` |
| Diagnostics | `MdViewer.exe /check` |
| Rebuild after editing `MdViewer.cs` | `.\build.ps1` (uses the built-in Windows C# compiler, nothing to install) |
| Run tests | `.\test.ps1` (build + `/test`: headings, tables, task lists, alerts, code, Cyrillic, front matter, footnotes) |
| Change the look | Edit `template.html` — picked up immediately, no rebuild needed |

## Requirements

- Windows 10 or 11 (64-bit)
- [Pandoc](https://pandoc.org/installing.html) 3.8+ — the Markdown-to-HTML converter. MdViewer itself does not parse Markdown; it hands the file to pandoc and wraps the result in a template. Install it once with `winget install JohnMacFarlane.Pandoc`, or just drop `pandoc.exe` next to `MdViewer.exe` (a single 231 MB file, no dependencies). Older pandoc versions also work (the `--no-highlight` fallback is used).
- A default browser (any Chromium browser works)

Nothing else. No .NET runtime to install separately (the built-in .NET Framework 4.8 is used), no admin rights needed.

## Install on another PC

1. Copy the whole folder (at minimum `MdViewer.exe`, `template.html`, `Установить.cmd`).
2. Install pandoc (see Requirements) — or drop `pandoc.exe` into the folder.
3. Run `Установить.cmd` — it unblocks the files, registers the program and shows diagnostics.
4. If diagnostics show ✗, the fix is written right there. The dialog text can be copied with Ctrl+C.

Errors go to `%TEMP%\MdViewer\error.log`.

## How it works

1. `MdViewer.exe` reads the file and hands it to [pandoc](https://pandoc.org), which converts Markdown to HTML.
2. The HTML is injected into the `template.html` template, saved to `%TEMP%\MdViewer`, and opened in the default browser.
3. There are no background processes: the program renders the page and exits. Refresh the page manually (F5) or open the file again to see changes.

Code highlighting, diagrams and formulas load from the internet (jsDelivr / cdnjs). Without internet everything else still works, just without code coloring.

## Project structure

```
MdViewer.cs      program (rendering, registration, diagnostics)
template.html    page layout and styles
build.ps1        build script (built-in csc.exe)
icon.ico         application icon
Установить.cmd   one-click setup
```

## License

MIT (see `LICENSE`). MdViewer is a small shell around [pandoc](https://github.com/jgm/pandoc), which is licensed under GPL-2.0 and is used as a separate program, not embedded in the code.
