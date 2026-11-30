# SN30 Pro+ USB protocol

This is how 8BitDo's Ultimate Software talks to the SN30 Pro+ over USB.

## The SN30 Pro+ on USB

| Property | Value |
| --- | --- |
| USB ID in D-Input mode | `2DC8:6002` |
| HID interface | One interface, usage `0001:0005` (Game Pad), with 64-byte input, output and feature reports |
| Getting into D-Input mode | The Ultimate Software will instruct the controller to do this automatically. To do it yourself, hold B, tap Start, and keep holding B while you plug in the USB cable. |

In X-Input and Switch, modes the controller shows up under different USB IDs (it imitates an Xbox 360 and Switch Pro controller). The Ultimate Software sends it a "switch to D-Input" command, and about 10 to 15 seconds later it reconnects as `2DC8:6002`. If you hear a hardware disconnect and reconnect sound - this is the step that causes that behavior.

## Reports

Everything is a 64-byte HID report. The Ultimate Software writes them with `WriteHidAdvance` and reads them with `ReadHidAdvance`, both in `8BitDoAdvance.dll`. Each read waits about 30 ms.

| Report | Direction | Meaning |
| --- | --- | --- |
| `81 05 00 21 01 ...` | to the controller | Version request |
| `02 22 <lo> <hi> ...` | from the controller | Version reply. `0x025A` is 602, so firmware 6.02. |
| `81 <length+1> 04 <16-byte header> <payload>` | to the controller | Configuration command |
| `02 04 <16-byte header> <data>` | from the controller | Reply to a configuration command. The header echoes the request, and data starts at byte 18. |
| `03 0F 7F 7F 7F 7F ...` | from the controller | Button state (this is what it looks like with nothing pressed) |

## Configuration commands

The first byte of the header is the command.

| Command | Header fields | Reply | What it does |
| --- | --- | --- | --- |
| `0x02` Read block | `[8]` chunk length (up to 45), `[0A..0B]` total size, `[0C..0D]` offset | `[10]` length, then the data | Reads part of a record |
| `0x07` Reportstate | 32-bit value at `[4]`: 0 to pause, 1 to resume | Acknowledgement | Pauses or resumes the button-report stream |
| `0x0A` Set platform | 32-bit platform number at `[4]` | Acknowledgement | Switches between X-Input, D-Input, Switch and macOS |

## The profile record

All of the controller's custom settings live in one 1952-byte (`0x7A0`) record. The Ultimate Software reads it 45 bytes at a time with command `0x02` (`readNewSN30Plus` in `8BitDoAdvance.dll`) and writes it with `writeNewSN30Plus`.

The record starts with a 32-bit flag (`0xA2FFFFFF` on my controller) and a 16-bit length (1946). After that come the macros, four key maps (one per platform), the current platform, profile names, and the vibration, stick, trigger and special-feature settings.

## The firmware 6.02 handshake

Firmware 6.02 still carries out configuration commands, but it only *replies* to them after a version request that was sent while the button-report stream was paused:

1. Send Reportstate with 0 to pause the stream. This one may not be acknowledged yet.
1. Send the version request. The controller answers with the version.
1. Now reads, writes and platform changes all get their replies.

The classic Ultimate Software asks for the version once, early on, while the stream is still running. It then pauses the stream and goes straight to the read, so on 6.02 that read never gets an answer and the app sits on "Connect your device". Platform changes look broken for the same reason: the controller switches modes (you can see the profile LED change), but no acknowledgement arrives, so the app assumes it failed.

The fix runs Reportstate 0 and then the version request right before every SN30 Pro+ read, write and platform change.
