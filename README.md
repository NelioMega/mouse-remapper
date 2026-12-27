# Mouse Remapper

**Turn your mouse's side buttons into any key.** [Version française](README.fr.md)

Windows 10 / 11. One portable `.exe`: no installer, no driver, no account. Free and open source (MIT).

> Your mouse has thumb buttons that half your software ignores? Put `Space` on M4 and
> `Ctrl + Z` on M5, and they work everywhere.

## Get it

1. Download `MouseRemapper.exe` from the [Releases](../../releases) page.
2. Double-click it.

Windows SmartScreen may warn you because the file is not signed: choose **More info**, then **Run anyway**.

## Use it

| | |
|---|---|
| **Assign…** | press the key you want, or click the grey zone with a mouse button |
| **✕** | restores the button |
| **Block the button** | the button does nothing |
| **Remapping on** | turns all remaps off or on |

**Emergency shortcut: `Ctrl + Alt + Shift + P`** turns remapping off or on from any application.

## How it works

A low-level mouse hook (`WH_MOUSE_LL`) sees each click before the active application does.
A remapped button is swallowed and replaced with `SendInput`. Keys are sent as scancodes, so
games that read DirectInput see them, and holding the button holds the key.

## Limits

- No effect inside windows running as administrator, unless Mouse Remapper runs as administrator too.
- Some anti-cheat systems dislike any input hook. Check a game's rules before using it online.
- Windows knows five mouse buttons; extra buttons handled by vendor drivers are not visible.
- The wheel cannot be remapped yet.

## Build

With the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

    dotnet publish -c Release -o publish

## License

[MIT](LICENSE)
