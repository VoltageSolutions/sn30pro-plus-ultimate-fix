# Findings: what the July 2026 dnSpy patch actually changed

Target: `8BitDo Ultimate Software.exe` (assembly 1.0.0.0, MVID 57c149d0-096f-4a74-a38c-303228431e03,
MD5 20ae682cfecb85021deb25aa6d136f3f). `8BitDoAdvance.dll` (native) is unchanged by the patch.

Compared with a token-normalising IL diff (`tools/analysis/show.py`). Exactly three methods changed.

## 1. `Advance.HomeController.readCof()`
`this.AutoDinput()` removed; an extra `S_Const.writeLog("Attempting to connect!")` added.
`AutoDinput()` sends "switch to DInput" commands over XInput, Switch, DS4 and USB2 paths.

## 2. `Advance.HomeController.findSN30PlusDevice()`
Original:
```csharp
S_ReadKey.s_swichReport(0);
AdvanceManage.Instance.setBasicAdvance(SN30PlusAdvance.Instance);
AdvanceManage.Instance.setBasicAdvanceUIData(SN30PlusAdvanceUI.Instance);
if (AdvanceManage.Instance.readReadconfigure(null))
    setselectPlatformSN30PlusVisible(true);
```
Patched: the `readReadconfigure` call is deleted entirely and `setselectPlatformSN30PlusVisible(true)` runs unconditionally.

## 3. `Advance.Advances.SN30PlusAdvance.isPlusOpenCloseProfile()`
Body replaced with `return true;`.

## What this means
* Reaching `findSN30PlusDevice()` at all requires `VIDPID.PID_Current == VIDPID.PID_SN30Plus`, so on
  firmware 6.02 the controller's USB ID is still recognised. The PID theory from the Gemini chat is wrong.
* `HIDManage.isSN30PlusOldHid()` is only true for version <= 3.02, so 6.02 takes the "new" path correctly.
  No version check blocks 6.02.
* The real failure in the unpatched app: `readReadconfigure` -> `SN30PlusAdvance.readAdvance` ->
  `SHid.open_Hid()` + native `readNewSN30Plus(ref new_user_custom_info_record_t)` returns false.
* In the patched build, **the controller's profile is never read**. `readNewSN30Plus` is only reached via
  `readReadconfigure`, which the patch removed from the SN30 Pro+ path. Profile data seen in the UI must come
  from a local INI profile file (`readConfigNew`) or defaults, not from the controller.
* **Writing from the patched build is unsafe.** `writeReadconfigure` would send `read_info_record_t`, which was
  never populated from the device.

## Open question
Why does `readNewSN30Plus` (or `SHid.open_Hid`) fail on 6.02? Candidates: the config HID interface needs the
DInput switch (`AutoDinput`); the native DLL checks `flag`/`data_len` and 6.02 changed the record layout or
magic value; or a USB report ID changed. Next step: a diagnostic build that logs each return value.

## Diagnostic run (2026-11-29): diag build, three start modes (X-Input, D-Input, Switch)
* X-Input and Switch modes: no VID 2DC8 HID device until `AutoDinput()` runs; after ~10-15 s the
  controller re-enumerates as **2DC8:6002**, one HID interface, usage 0001:0005 (Game Pad), 64-byte in/out/feature
  reports. D-Input mode: already 6002 at start. **So `AutoDinput()` is required.** It is how the app gets the
  controller into the mode it can talk to. This is why the July build (which removed it) only works if the
  controller happens to be started in D-Input mode.
* Version request `81 05 00 21 01` is answered; `gamePadVersion = 6.02` parsed correctly.
* `findDevice` -> `findSN30PlusDevice` -> `SN30PlusAdvance.readAdvance` all reached; `isSN30PlusOldHid()` = false.
* `readReadconfigure` returns **false** after ~5 s; record stays zeroed (`flag=0`, `data_len=0`).
* Raw probe: write of the profile-read request `81 11 04 02 00.. 2D 00 A0 07 00 00 ..` succeeds (rc=1), but
  every read afterwards times out (rc=258 = WAIT_TIMEOUT). **Firmware 6.02 does not answer the classic
  SN30 Pro+ profile-read command at all.**

## Native protocol notes (8BitDoAdvance.dll, 32-bit, incremental-link MSVC build)
* `readNewSN30Plus`: total record 0x7A0 (1952) bytes, chunks of <= 45 bytes, up to 30 attempts.
* Output report: `81 <len+1> 04` + 16-byte header + payload, written with `WriteHidAdvance` (64-byte report).
* Classic header: `[0]=cmd(2=read)`, `[8]=chunk`, `[A..B]=total`, `[C..D]=offset`.
  Expected reply: `02 04 | 04 .. .. .. 02 00 00 00 <len> ..` with data from byte 18.
* Newer header (Pro 2 / Ultimate family, `readPro2` etc., 0x674-byte record): `u16 cmd, u16 0, u32 chunk,
  u32 total, u32 offset`; for PIDs 6006/3010/3011/6007/3109/9023/9024 a CRC16 of the payload goes in the
  high half of the chunk field.
* `ReadHidAdvance`: plain overlapped `ReadFile` of 64 bytes with a 30 ms wait; no report-ID filtering.

## SN30Probe run (2026-11-29)
* Entering D-Input reliably: hold **B**, press **Start**, and **keep holding B while plugging in USB**.
* Version reply: `02 22 5A 02 00 00 01 01 A0 05 ...` -> 0x025A = 602 = v6.02.
* Gamepad state streams continuously as input report id `03` (`03 0F 7F 7F 7F 7F ...`).
* No reply (report id 02) to any read: classic framing (19- or 64-byte write), classic 4-byte flag read,
  new framing with 0x7A0 and 0x674 totals. Version request still answered afterwards.
* (False lead, see SN30Probe2) the stale tail of the version reply changes between requests; it is just
  leftover firmware RAM, not a hidden reply.
* July patched build in D-Input: platform screen appears; Windows/Android -> mode-change dialog, "yes" does
  nothing (`setChangePlat` is another config command with no reply); Switch -> crash (profile record never
  read, arrays null).

## V2 software (Ultimate Software V2 1.16.0.0, .NET single-file bundle)
* Has `VIDPID.PID_SN30Plus = 0x6002` in its tables, but **no SN30PlusAdvance class**: nothing reads/writes
  an SN30 Pro+ profile. Its "SN30 Pro" is a different product (PID 0x207C / USB 0x207A).
* Its `8BitDoAdvance.dll` is newer (402 exports) but `readNewSN30Plus` is byte-for-byte the same logic as the
  classic DLL. So 8BitDo has not shipped any 6.02-aware SN30 Pro+ configuration code.

## SN30Probe2 run (2026-11-29)
* Feature reports: `HidD_GetFeature` fails with error 87 for report ids 00/01/02/04/81 (the descriptor
  exposes no usable feature report). `HidD_GetInputReport` returns only `06 00 00 ..` before and after every
  request. No profile data on any side channel.
* The version reply's tail this time contained `22 03 38 00 42 00 69 00 74 00 44 00 6F 00 ...`, the USB
  string descriptor "8BitDo SN30 Pro+". This confirms the tail bytes are uninitialised buffer contents.
* ~~Conclusion: firmware 6.02 ignores the configuration protocol~~ **Corrected below:** it executes at least
  the platform-change command; what is missing is the replies.

## Correction (2026-11-29): 6.02 executes commands, it just doesn't acknowledge them
* With the July build in D-Input, clicking Windows/Android toggles the controller's profile LED, so
  `setChangePlat` (cmd `0x0A`) **is executed** by 6.02.
* `setChangePlat` = send `81 11 04 0A 00 00 00 <platform> ..`, then a *single* 30 ms `ReadHidAdvance`
  expecting `02 04 | 04 .. .. .. 0A 00 00 00`; up to 3 tries; returns false otherwise. The app shows
  nothing because the call reports failure even though the controller changed mode.
* Simple-command packet (DLL helper at 0x103c62e0): `81 11 04` + 16-byte header `[0]=cmd, u32 arg at [4]`.
* `Reportstate(state)` = cmd `0x07`, arg `state`, no reply expected (called with 0 before every profile read;
  presumably pauses the gamepad input stream). SN30Probe3 tests whether 6.02 obeys it and whether reads
  answer once the stream is paused.
* Firmware files (5.04, 6.02 from fwupd/8bitdo-firmware): header `u16 version (0x01F8 / 0x025A), u16 0,
  u32 load address 0x08003400, u32 size (0x16E00 / 0x18600)`, payload from 0x1C. Payload is encrypted
  (entropy 7.998); first 16 bytes XOR-compatible between versions but they diverge after that (feedback
  cipher?). No public decryption for 8BitDo firmware found.

## SN30Probe3 run (2026-11-29): 6.02 DOES answer the profile read
* Controller idle (no buttons held): no gamepad reports at baseline.
* `Reportstate(0)` (cmd 07 arg 0) acknowledged: `02 04 04 00 00 00 07 00 ..`.
* Classic flag read acknowledged with data: `02 04 04 00 00 00 02 00 00 00 04 00 04 00 00 00 00 00 FF FF FF A2`.
* Classic record read, chunk 0, acknowledged in exactly the format the DLL expects:
  `02 04 04 00 00 00 02 00 00 00 2D 00 A0 07 00 00 00 00 | FF FF FF A2 9A 07 00 00 FF ..`
  (header echoes the request; data from byte 18; flag=0xA2FFFFFF, data_len=0x079A).
* `Reportstate(1)` acknowledged; afterwards the gamepad stream runs at ~100 reports/s even when idle.
* Earlier probes that got no replies: no `Reportstate(0)` sent, and B was held (stream active).
  SN30Probe4 separates the two by calling the DLL's own readNewSN30Plus with no Reportstate, with
  Reportstate(1), and with Reportstate(0).

## SN30Probe4 run (2026-11-29): the DLL's own read fails even with the stream paused
* readNewSN30Plus = false in all three cases (no Reportstate; Reportstate(1); Reportstate(0) with the stream
  confirmed stopped). readXcloudFlag returns 0x0A (its failure default).
* Theory: the DLL's request length is wrong. The read helper passes `chunk + 16` as the length even though
  a read carries no payload, so it sends `81 3E 04 <hdr> <45 bytes of uninitialised stack>` where a
  correct request is `81 11 04 <hdr>`. Probe3's hand-built `81 11 04` requests were answered. Older firmware
  presumably ignored the length byte; 6.02 appears to validate it. SN30Probe5 sends both side by side.

## Probes 5-7 (2026-11-29): replies stop after the stream has been turned on
* Probe5/6/7 (same packets as Probe3) got no acks and no read replies, though commands still executed
  (Reportstate(0) stopped the stream). A second open read/write handle (Probe7 phase B) made no difference.
* Pattern: replies appeared only in runs whose stream was OFF at start (Probe3: 0 reports at baseline).
  Every probe ends with Reportstate(1), and the stream state persists until the controller is unplugged.
  Theory: after Reportstate(1) in a session, 6.02 stops sending command replies. Probe8 tests this in one
  fresh session, together with the wrong-length theory and the DLL's own readNewSN30Plus.

## Probe8 (2026-11-29, fresh plug-in): stream-on theory wrong; handshake ordering suspected
* Fresh plug-in started with the stream ON (31 reports / 300 ms), so "fresh = stream off" is false.
* Nothing answered until the very end: `version` sent while the stream was OFF, then `Reportstate(1)` -> ack.
* Every acknowledged command so far came after a version request sent while the stream was off
  (Probe3 started with the stream off; Probe8's final pair). Version requests sent while streaming
  (Probe6/7/8 phase 1) were followed by silence. Probe9 tests: Reportstate(0) -> version -> read.

## ROOT CAUSE FOUND (Probe9, 2026-11-29)
* Sequence that works on 6.02: **Reportstate(0) (pause stream) -> version request -> commands**. After that,
  reads are answered, and 8BitDo's own `readNewSN30Plus` returns true in ~350 ms (so the DLL request length is
  fine; the wrong-length theory was wrong). Final Reportstate(1) acknowledged.
* Full 1952-byte profile read and saved (`SN30Profile_backup_20261129_204308.bin`, flag 0xA2FFFFFF,
  data_len 1946, sha256 684d09bd870817017f22527196f980acf86e93cf04b617dadea1f1d9084ff95c).
* Why the app fails: it reads the version early (`HIDManage.readGamePadVersion`, cached once) while the
  stream is running, then sends Reportstate(0) and immediately reads. On 6.02 no version-after-pause
  handshake has happened, so nothing is acknowledged. Older firmware didn't need this ordering.

## Fix v1 (patcher `fix`)
* Injects `SN30PlusAdvance.Handshake602()`: if `VIDPID.PID_Current == PID_SN30Plus`:
  `S_ReadKey.s_swichReport(0); DinputHid.loadVersion(ref new byte[64]);`
* Called at the entry of `SN30PlusAdvance.readAdvance`, `SN30PlusAdvance.writeAdvance`, and every
  `SelectPlatformFor*.setChangePlatform` (no-op for other controllers).
* No other changes: `AutoDinput()`, `readReadconfigure()` and `isPlusOpenCloseProfile()` stay original.

## Fix v1 verified on hardware (2026-11-29)
* Patched app (`fix --diag`) connects normally (no B-hold needed; `AutoDinput()` switches the controller),
  `readReadconfigure` returns true in ~450 ms, and the real custom profile ("Digital Triggers") is shown.
* `SN30Tool verify <backup>` -> MATCH. `SN30Tool restore <backup>` (identical data) -> RESTORE VERIFIED.
* Remapped a button in the patched app and saved: works in-game. Reverted it in the app and saved: also
  correct. **Reads, writes and platform changes all work on firmware 6.02 with the handshake fix.**
