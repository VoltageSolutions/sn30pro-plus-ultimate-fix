# SN30 Pro+ 6.02 Fix for 8BitDo Ultimate Software

8BitDo provided **firmware 6.02** to the SN30 Pro+ controller to enable compatibility with the Nintendo Switch 2. Unfortunately, this broke compatibility with 8BitDo's own Ultimate Software on Windows, which makes it no longer possible to configure custom mappings, profiles, triggers, vibration, or macros on the controller.

The SN30 Pro+ uses version 1 of 8BitDo's [Ultimate Software](https://support.8bitdo.com/ultimate/sn30pro_plus.html) and is not compatible with their newer offerings.

This project patches **your own copy** of the classic Ultimate Software so that it works with firmware 6.02 again. Reading your profile, saving changes and switching platforms all work.

> This project is unofficial. Voltage Solutions is not affiliated with or endorsed by 8BitDo. Use at your own risk, and back up your profile first (see below). This repository does not contain or distribute any 8BitDo software.

<img src="./docs/app-example.png" width="750">

*8BitDo Ultimate Software connected to an SN30 Pro+ running Firmware 6.02.*

## What you need

- Windows 10 or 11 (.NET Framework 4.8 is built-in)
- An SN30 Pro+ on firmware 6.02 and a USB cable
- The classic **8BitDo Ultimate Software for SN30 Pro+**, from [8BitDo's SN30 Pro+ Ultimate Software page](https://support.8bitdo.com/ultimate/sn30pro_plus.html).
- The latest [release](https://github.com/VoltageSolutions/sn30pro-plus-ultimate-fix/releases) of this patch

## Quick start

1. Unzip the Ultimate Software somewhere (for example `C:\8BitDo Ultimate Software`).
1. Unzip this project's release into **the same folder**.
1. Double-click **`SN30Patcher.exe`**. It finds `8BitDo Ultimate Software.exe`. This patch leaves the original application untouched and writes a new **`8BitDo Ultimate Software (SN30 Pro+ 6.02 fix).exe`** next to it.
1. Plug in your controller over USB and run the new exe.

If Windows SmartScreen warns you about the patched exe, choose **More info, Run anyway**. The warning appears because the patched exe no longer carries 8BitDo's code signature.

## Back up your profile first (recommended)

`SN30ProfileManager.exe` reads and writes the controller's profile directly, using 8BitDo's own DLL:

| Do this | To |
| --- | --- |
| Double-click `SN30-backup.bat` | Save the controller's profile to `SN30Profile_<date>.bin` |
| Drag a `.bin` onto `SN30-verify.bat` | Check whether the controller's profile matches a backup (read-only) |
| Drag a `.bin` onto `SN30-restore.bat` | Write a profile backup to the controller, then read it back to confirm it matches |

The SN30 Pro+ must be in D-Input mode for `SN30ProfileManager`. To put the controller into this mode, first turn it completely off. Then hold B, tap the Start button, and continue holding B while you plug in your USB cable.

## How it works

To talk to a controller, the Ultimate Software checks the firmware version on a controller while the button-report stream is running. It can then send configuration commands.

On firmware 6.02, the SN30 Pro+ only replies to configuration commands after a firmware-version request that is sent **while its button-report stream is paused**.

This mismatch means a 6.02 firmware controller is carrying out commands from the Ultimate Software, but doesn't answer them. The Ultimate Software hangs, waiting for the answer.

The patcher adds one small method to the Ultimate Software, `SN30PlusAdvance.Handshake602()`. This pauses the stream and requests the version. It calls this method before every SN30 Pro+ profile read, profile write and platform change. The method does nothing for any other controller. The patch is made with [dnlib](https://github.com/0xd4d/dnlib) on your machine. See [docs/PROTOCOL.md](docs/PROTOCOL.md) for the protocol, and [docs/FINDINGS.md](docs/FINDINGS.md) for the full investigation.

## Troubleshooting

### Refusing to patch an unknown build.

I tested this on `8BitDo Ultimate Software.exe`, SHA-256 `56c50445ea8733e119bcc3e0bdfa02566972a47c63f4e4905ad93e5b9cd0a25e`. Your exe doesn't match.

`SN30Patcher --force` will try anyway; every patch target is checked by name, and the patcher stops if anything is missing. Please report an Issue here with the SHA-256 it prints.

### The patched app still hangs on 'Connect your device'

Unplug and replug the controller, then wait about 15 seconds for the mode switch. Close any other 8BitDo software first.

### Reporting a bug

Run `SN30Patcher --diag` to build a copy of the patched app with extra logging. Reproduce the problem with that copy, then attach the `SN30Diag.log` it writes next to itself to your Issue.

## Building from source

Open `SN30ProPlusFix.sln` in Visual Studio, or use the .NET 8 SDK from the command line:

```
dotnet build SN30ProPlusFix.sln -c Release
dotnet test SN30ProPlusFix.sln -c Release
pwsh build/Package.ps1
```

`Package.ps1` puts the release zip in `dist/`. Pull requests run the same build, a formatting check and the tests. Merges to `main` also publish a release for the version in `Directory.Build.props`.

## Repository layout

| Path | Contents |
|---|---|
| `src/SN30Patcher` | the patcher (.NET Framework 4.8) |
| `src/SN30Patcher.Core` | the patching logic, built with dnlib |
| `src/SN30ProfileManager` | the profile backup, verify and restore tool, and its `.bat` helpers |
| `src/SN30ProfileManager.Core` | the controller protocol and profile logic |
| `src/SN30Diag` | the logging hooks that `--diag` adds (embedded in `SN30Patcher.exe`) |
| `tests/` | unit tests, and a fake Ultimate Software for the patcher tests to patch |
| `build/` | the packaging script |
| `docs/` | protocol notes and the investigation log |
| `research/probes` | the standalone USB probes used to find the bug (read-only) |
| `research/analysis` | Python scripts used for IL diffing, x86 disassembly and unpacking .NET bundles |

## Credits

- [dnlib](https://github.com/0xd4d/dnlib) for reading and writing .NET assemblies
- [ILSpy](https://github.com/icsharpcode/ILSpy) and [dnSpyEx](https://github.com/dnSpyEx/dnSpy) for decompiling

## License

See the [License](LICENSE)). 8BitDo's software is not included in this license.
