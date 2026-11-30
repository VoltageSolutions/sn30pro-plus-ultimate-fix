# Findings

## How the original Ultimate Software works

I added logging hooks to a copy of the original app (the `--diag` option does the same thing today) and ran it with the controller started in X-Input, D-Input and Switch modes. In every case:

- `AutoDinput()` switched the controller to `2DC8:6002` within about 15 seconds. That part works.
- Firmware 6.02 answered the request for version, and the app correctly treated the controller as an SN30 Pro+.
- The software attempted to read the controller's custom-profile. The profile read failed after about 5 seconds and returned an empty record.

The controller does not answer the read.

## Inside 8BitDoAdvance.dll

The Ultimate Software does all of its USB work through `8BitDoAdvance.dll`, a 32-bit native DLL. Disassembling its read function (`research/analysis/dis.py`) showed how a profile read works: request the 1952-byte record 45 bytes at a time, check each reply's header, and give up after 30 attempts. [PROTOCOL.md](PROTOCOL.md) has the packet formats. Each low-level read waits only 30 ms, and the DLL doesn't filter reports, so a reply that arrived would have been seen.

## The fix

On firmware 6.02, the SN30 Pro+ only replies to configuration commands after a firmware-version request that is sent **while its button-report stream is paused**.

The patcher adds one small method to the Ultimate Software, `SN30PlusAdvance.Handshake602()`. This pauses the stream and requests the version. It calls this method before every SN30 Pro+ profile read, profile write and platform change. 

## Verified on hardware

With the handshake fix applied:

- The patched app connects without any button tricks and shows the real profile from the controller.
- `SN30ProfileManager verify` on my backup reported a match, and `restore` wrote it back and read back identical data.
- Remapping a button in the app and saving worked in a game, and changing it back saved correctly too.
