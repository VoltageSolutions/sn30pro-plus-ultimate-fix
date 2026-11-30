import sys, pefile, capstone
pe = pefile.PE(sys.argv[1]); base = pe.OPTIONAL_HEADER.ImageBase
exp = {s.name.decode(): s.address for s in pe.DIRECTORY_ENTRY_EXPORT.symbols}
imp = {}
for e in pe.DIRECTORY_ENTRY_IMPORT:
    for i in e.imports: imp[i.address] = f"{e.dll.decode()}!{i.name.decode() if i.name else i.ordinal}"
inv = {base+v: k for k, v in exp.items()}
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
def dis(rva, n=400, stop_ret=True):
    data = pe.get_data(rva, 0x2000)
    for ins in md.disasm(data, base + rva):
        s = f"{ins.address:08x}  {ins.mnemonic:6} {ins.op_str}"
        for a, nm in list(imp.items()):
            if f"0x{a:x}" in ins.op_str: s += f"   ; {nm}"
        for a, nm in inv.items():
            if f"0x{a:x}" in ins.op_str: s += f"   ; {nm}"
        print(s); n -= 1
        if n <= 0 or (stop_ret and ins.mnemonic == 'ret'): break
target = sys.argv[2]
dis(exp[target] if target in exp else int(target, 16) - base, int(sys.argv[3]) if len(sys.argv) > 3 else 400)
