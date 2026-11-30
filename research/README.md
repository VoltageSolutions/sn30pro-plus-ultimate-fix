# Research material

These are the tools used to find the firmware 6.02 bug. You don't need them to use the patcher.

## probes/

Small standalone programs (C#, .NET Framework 4.5, **32-bit**) that talk to the controller through
8BitDo's `8BitDoAdvance.dll`. They only send the version request, `Reportstate` and read-block commands,
the same requests the official software sends. They never write settings.
Build one with `csc /platform:x86 /unsafe SN30ProbeN.cs` (or `mcs -platform:x86 ...`), put it next to
`8BitDoAdvance.dll`, and run it.

| Probe | Question it answered |
|---|---|
| 1 | Does 6.02 answer the classic or the newer (Pro 2) read framing? (No reply, but see Probe 3.) |
| 2 | Are replies delivered as feature reports instead? (No.) |
| 3 | Does the read work after `Reportstate(0)`? (Yes, but only when the stream was already off.) |
| 4-8 | Ruled out: the DLL request length, a second open handle, and the stream state at plug-in. |
| 9 | **Root cause:** `Reportstate(0)`, then the version request, then the commands, which all work. |

## analysis/

| Script | Purpose |
|---|---|
| `ildiff.py`, `show.py`, `dump.py` | compare two .NET assemblies method by method, with metadata tokens resolved so a dnSpy save doesn't show up as noise |
| `dis.py` | disassemble a function exported from `8BitDoAdvance.dll` (32-bit x86, capstone), following incremental-link thunks |
| `unbundle.py` | extract a .NET single-file bundle (used on Ultimate Software V2) |

Requirements: `pip install dnfile pefile capstone`.
