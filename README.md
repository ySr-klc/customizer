# Customizer 2.0

Change the text that any Windows program shows: button captions, labels, menus, web pages and even text that is drawn as pixels. Customizer 2.0 is a modern rewrite of the 1990s tool "The Customiser", built so that it works with today's programs.

Drag a crosshair onto some text, type what it should say instead, and it changes. Saved rules apply again every time the program shows that text.

## Features

- **Crosshair picker:** drag it onto any text, button or window to see what it is and change it.
- **Three ways to change text**, picked automatically (see below), so it works with classic programs, browsers, Electron and WPF apps, and custom-drawn windows.
- **Matching:** exact text, "contains", wildcards (`*`, `?`) or regular expressions; replace the whole text, only the matching part, or add text before or after.
- **Scope:** limit a rule to one program, to windows with a certain title, to one control class or to one control id.
- **Window actions:** enable greyed-out controls, show, hide, minimise, maximise, close, keep on top, move or resize windows, and send window messages.
- **Rules tab:** keep rules for this session only or permanently; edit, duplicate, switch off or delete them, and restore the original text.
- **Old rules:** imports `MESSAGE.LST` and `EXCLUDE.LST` files from the original Customiser.
- **Exclusions:** list window classes Customizer must never touch.
- Runs from the tray, can start with Windows, and is portable: everything is stored next to `Customizer.exe`.
- No DLL injection and no network access: it only uses standard Windows APIs.

## How it changes text

| Method | Works on | What happens |
|---|---|---|
| **Native** | Classic Windows controls (dialogs, installers, older programs, WinForms) | The control's text is really changed. |
| **Accessibility** | Modern apps (Chrome, Edge, Electron, Qt, WPF, new Windows apps) | Windows' accessibility system (UI Automation) finds the text; Customizer paints the new text exactly over it. |
| **OCR** | Anything visible (games, custom-drawn apps) | The window's pixels are read with Windows' built-in text recognition; the new text is painted over. |

**Auto** tries Native, then Accessibility, then OCR. The painted methods change only what you see: copying the text, or a screen reader, still gets the original. Painted text follows its window, hides when another window covers it, and matches the original's colours and size.

## Download and run

1. Download `Customizer-2.0-win-x64.zip` from [Releases](../../releases) and unzip it into its own folder.
2. Run `Customizer.exe`. No installation is needed, and the .NET runtime is included.

Requirements: Windows 10 (version 2004) or Windows 11, 64-bit. OCR uses a Windows display language that has text recognition installed.

The release is signed with a self-signed certificate, not a commercial one, so Windows SmartScreen or Smart App Control may warn about or block it. If that happens, you can build it yourself (below) or allow it in Windows Security.

To change windows of programs that run as administrator, Customizer must run as administrator too (**Restart as administrator** button).

## Using it

1. Drag the crosshair onto any text, button or window.
2. Type the new text, check the suggested method, then choose **Apply now** (this session only) or **Save as permanent rule**.
3. Manage rules on the **Rules** tab, and import old `MESSAGE.LST` / `EXCLUDE.LST` files there.

`rules.json`, `settings.json` and `customizer.log` are stored next to `Customizer.exe`.

## Build

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
dotnet publish src\Customizer -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
```

This build needs the .NET 10 Desktop Runtime installed. For a build that runs without it, use `--self-contained true`.

After every build, `tools\sign.ps1` signs the `.exe` and `.dll` files in the output folder with a code-signing certificate named `CN=LocalDevCert` from your user certificate store, if you have one. Without it, the build just skips signing.

## Testing

- `tests\TestTarget.ps1` opens a test window with classic controls and custom-painted text.
- `tests\test-page.html` is a test page for the Accessibility method. Open it in Edge with `msedge --app=file:///...`.
- `tests\sample-rules.json` holds rules for both. Copy it next to `Customizer.exe` as `rules.json` to try them.
- Set `"DebugLog": true` in `settings.json` to log how each painted patch was measured.

## Project layout

| Folder | Contents |
|---|---|
| `src/Customizer/Core` | Rules, matching, the rule engine, Native / Accessibility / OCR text finding, window capture |
| `src/Customizer/UI` | Main window, crosshair picker, painted overlays, rule editor |
| `src/Customizer/Native` | Win32 declarations |
| `tools` | Icon generator and build signing script |
| `tests` | Test window, test page and sample rules |

## Credits

Inspired by "The Customiser" by Wanga International (1995–1999). Customizer 2.0 is a new program written from scratch and contains none of the original's code.

## License

[MIT](LICENSE)
