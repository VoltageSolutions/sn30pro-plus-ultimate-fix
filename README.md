# SN30 Pro+ 6.02 Fix for 8BitDo Ultimate Software

8BitDo provided **firmware 6.02** to the SN30 Pro+ controller to enable compatibility with the Nintendo Switch 2. Unfortunately, this broke compatibility with 8BitDo's own Ultimate Software on Windows, which makes it no longer possible to configure custom mappings, profiles, triggers, vibration, or macros on the controller.

The SN30 Pro+ uses the verison 1 of 8BitDo's [Ultimate Software](https://support.8bitdo.com/ultimate/sn30pro_plus.html) and is not compatible with their newer offerings.

This project patches **your own copy** of the classic Ultimate Software so that it works with firmware 6.02
again. Reading your profile, saving changes and switching platforms all work.

> This project is unofficial. Voltage Solutions is not affiliated with or endorsed by 8BitDo. Use at your own risk, and back up your profile first (see below). This repository does not contain or distribute any 8BitDo software.

## What you need

- Windows 10 or 11 (.NET Framework 4.8 is built-in)
- An SN30 Pro+ on firmware 6.02 and a USB cable
- The classic **8BitDo Ultimate Software for SN30 Pro+**, from
  [8BitDo's SN30 Pro+ Ultimate Software page](https://support.8bitdo.com/ultimate/sn30pro_plus.html).
- The latest [release](https://github.com/VoltageSolutions/sn30pro-plus-ultimate-fix/releases) of this patch

## Quick start

1. Unzip the Ultimate Software somewhere (for example `C:\8BitDo Ultimate Software`).
1. Unzip this project's release into **the same folder**.
1. Double-click **`SN30Patcher.exe`**. It finds `8BitDo Ultimate Software.exe`. This patch leaves the original application untouched and writes a new **`8BitDo Ultimate Software (SN30 Pro+ 6.02 fix).exe`** next to it.
1. Plug in your controller over USB and run the new exe.

If Windows SmartScreen warns you about the patched exe, choose **More info, Run anyway**. The warning appears
because the patched exe no longer carries 8BitDo's code signature.

## Back up your profile first (recommended)

`SN30Tool.exe` reads and writes the controller's profile directly, using 8BitDo's own DLL:

| Do this | To |
| --- | --- |
| Double-click `SN30-backup.bat` | Save the controller's profile to `SN30Profile_<date>.bin` |
| Drag a `.bin` onto `SN30-verify.bat` | Check whether the controller's profile matches a backup (read-only) |
| Drag a `.bin` onto `SN30-restore.bat` | Write a profile backup to the controller, then read it back to confirm it matches |

The SN30 Pro+ must be in D-Input mode for `SN30Tool`. To put the controller into this mode, first turn it completely off. Then hold B, tap the Start button, and continue holding B while you plug in your USB cable.

## How it works

To talk to a controller, the Ultimate Software checks the firmware version on a controller while the button-report stream is running. It can then send configuration commands.

On firmware 6.02, the SN30 Pro+ only replies to configuration commands after a firmware-version request that is sent **while its button-report stream is paused**. 

This mismatch means a 6.02 firmware controller is carrying out commands from the Ultimate Software, but doesn't answer them. The Ultimate Software hangs, waiting for the answer.

The patcher adds one small method to the Ultimate Software, `SN30PlusAdvance.Handshake602()`. This pauses the stream and requests the version. It calls this method before every SN30 Pro+ profile read, profile write
and platform change. The method does nothing for any other controller. The patch is made with [dnlib](https://github.com/0xd4d/dnlib) on your machine. See [docs/PROTOCOL.md](docs/PROTOCOL.md) for the protocol, and [docs/FINDINGS.md](docs/FINDINGS.md) for the full investigation.

## Troubleshooting

### Refusing to patch an unknown build.

I tested this on `8BitDo Ultimate Software.exe`, SHA-256 `56c50445ea8733e119bcc3e0bdfa02566972a47c63f4e4905ad93e5b9cd0a25e`. Your exe doesn't match.

`SN30Patcher --force` will try anyway; every patch target is checked by name, and the patcher stops if anything is missing. Please report an Issue here with the SHA-256 it prints.

### The patched app still hangs on 'Connect your device'

Unplug and replug the controller, then wait about 15 seconds for the mode switch. Close any other 8BitDo software first.

## Building from source

```
dotnet build src/SN30Patcher/SN30Patcher.csproj -c Release
dotnet build src/SN30Tool/SN30Tool.csproj -c Release
dotnet build src/SN30Diag/SN30Diag.csproj -c Release
```

## Repository layout

| Path | Contents |
|---|---|
| `src/SN30Patcher` | the patcher (.NET Framework 4.8, dnlib) |
| `src/SN30Tool` | profile backup / verify / restore tool and its `.bat` helpers |
| `src/SN30Diag` | optional logging helper loaded by `--diag` builds |
| `docs/` | protocol notes and the investigation log |
| `research/probes` | the standalone USB probes used to find the bug (read-only) |
| `research/analysis` | Python scripts used for IL diffing, x86 disassembly and unpacking .NET bundles |

## Credits

- [dnlib](https://github.com/0xd4d/dnlib) for reading and writing .NET assemblies
- [ILSpy](https://github.com/icsharpcode/ILSpy) and [dnSpyEx](https://github.com/dnSpyEx/dnSpy) for decompiling
- [fwupd/8bitdo-firmware](https://github.com/fwupd/8bitdo-firmware) for the archive of firmware versions

## License

MIT for the code in this repository (see [LICENSE](LICENSE)). 8BitDo Ultimate Software and `8BitDoAdvance.dll`
belong to 8BitDo and are not included.


