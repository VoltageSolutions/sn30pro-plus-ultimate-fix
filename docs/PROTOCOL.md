# SN30 Pro+ USB configuration protocol (as used by 8BitDo Ultimate Software)

What has been verified on real hardware (SN30 Pro+, firmware 6.02). `docs/FINDINGS.md` has the full
investigation log, including the dead ends.

## Device

| | |
|---|---|
| USB ID in D-Input mode | `2DC8:6002` |
| HID interface | one interface, usage page/usage `0001:0005` (Game Pad), 64-byte input/output/feature reports |
| Getting into D-Input | the Ultimate Software does it automatically (`AutoDinput`); by hand: hold **B**, press **Start**, keep holding B while plugging in USB |

X-Input and Switch modes show up under other USB IDs. The Ultimate Software sends "switch to D-Input"
commands, and the controller re-enumerates as `2DC8:6002` about 10-15 s later.

## Framing

All requests are 64-byte HID output reports written with `WriteHidAdvance` (in `8BitDoAdvance.dll`).

**Version request** (works at any time):

```
81 05 00 21 01 00 ...             ->   02 22 <ver lo> <ver hi> ...      (0x025A = 602 = v6.02)
```

**Configuration commands** ("class 04"):

```
81 <len+1> 04 | 16-byte header | payload (len - 16 bytes)
header: [0] = command, the rest depends on the command
```

**Replies** come back as input report `02`:

```
02 04 | 16-byte header echoing the request | data (from byte 18)
```

Button state streams as input report `03` (`03 0F 7F 7F 7F 7F ...` when idle).

| Command | Header | Reply | Meaning |
|---|---|---|---|
| `0x02` read block | `[8]` chunk length (<= 45), `[0A..0B]` total size, `[0C..0D]` offset | `[10]` length, data from byte 18 | read part of a record |
| `0x07` Reportstate | u32 at `[4]`: 0 = pause, 1 = resume | ack | pause/resume the button stream |
| `0x0A` set platform | u32 at `[4]`: platform | ack | switch X-Input / D-Input / Switch / macOS |

The SN30 Pro+ profile record is `0x7A0` = 1952 bytes. It is read in 45-byte chunks with command `0x02`
(`readNewSN30Plus`) and written with `writeNewSN30Plus`. Its layout is the managed struct
`new_user_custom_info_record_t` in the Ultimate Software: `flag`, `data_len`, macros, four per-platform key
maps, `gamepad_mode`, file names, rumble, joystick, trigger and special-feature settings.

## The firmware 6.02 handshake (the bug this project fixes)

On firmware 6.02 the controller **executes** configuration commands, but it only **replies** to them after a
version request that is sent **while the button stream is paused**:

```
Reportstate(0)   81 11 04 07 00 00 00 00 ...      (may not be acknowledged yet)
version          81 05 00 21 01 ...                -> 02 22 5A 02 ...
...then reads, writes and platform changes are acknowledged normally.
```

The classic Ultimate Software reads the version once, early, while the stream is still running, and then
sends `Reportstate(0)` and goes straight to the read. On 6.02 that read is never answered, so the app sits on
"connect your device". Mode changes still happen, because the controller executes them, but the app treats
them as failed because no reply arrives.

The fix runs `Reportstate(0)` and then the version request immediately before every SN30 Pro+ read, write and
platform change. Nothing else in the app changes.
