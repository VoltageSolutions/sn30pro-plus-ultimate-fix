# Extract files from a .NET single-file bundle (apphost with embedded bundle).
import sys, os, struct, zlib
SIG = bytes.fromhex("8b1202b96a6120387 27b9302 14d7a032 13f5b9e6 efae3318 ee3b2dce 24b36aae".replace(" ", ""))
exe, out = sys.argv[1], sys.argv[2]
data = open(exe, "rb").read()
i = data.find(SIG)
if i < 0: sys.exit("bundle signature not found")
hdr_off = struct.unpack_from("<q", data, i - 8)[0]
p = hdr_off
major, minor, count = struct.unpack_from("<IIi", data, p); p += 12
def rstr(p):
    n = 0; shift = 0
    while True:
        b = data[p]; p += 1; n |= (b & 0x7F) << shift; shift += 7
        if b < 0x80: break
    return data[p:p+n].decode("utf-8"), p + n
bundle_id, p = rstr(p)
if major >= 2: p += 8*4 + 8   # deps.json & runtimeconfig offsets/sizes + flags
print(f"bundle v{major}.{minor}, {count} files, id {bundle_id}")
os.makedirs(out, exist_ok=True)
for _ in range(count):
    off, size = struct.unpack_from("<qq", data, p); p += 16
    csize = 0
    if major >= 6: csize = struct.unpack_from("<q", data, p)[0]; p += 8
    ftype = data[p]; p += 1
    name, p = rstr(p)
    blob = data[off:off + (csize or size)]
    if csize: blob = zlib.decompress(blob, -15)
    dest = os.path.join(out, name.replace("\\", "/"))
    os.makedirs(os.path.dirname(dest) or out, exist_ok=True)
    open(dest, "wb").write(blob)
    print(f"  {ftype} {size:>10} {name}")
