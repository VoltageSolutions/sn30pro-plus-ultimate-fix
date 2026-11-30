import sys, dnfile, struct
from collections import defaultdict
# operand kinds: 0 none,1 i8,2 i32/tok-less int32,3 i64,4 r4,5 r8,6 tok,7 br8,8 br32,9 switch,10 u16(var),11 u8(var),12 string tok
OP = {}
def r(a,b,k):
    for i in range(a,b+1): OP[i]=k
r(0x00,0x0D,0); r(0x0E,0x13,11); r(0x14,0x1E,0); OP[0x1F]=1; OP[0x20]=2; OP[0x21]=3; OP[0x22]=4; OP[0x23]=5
OP[0x25]=0; OP[0x26]=0; OP[0x27]=6; OP[0x28]=6; OP[0x29]=6; OP[0x2A]=0
r(0x2B,0x37,7); r(0x38,0x44,8); OP[0x45]=9; r(0x46,0x6E,0); OP[0x6F]=6; OP[0x70]=6; OP[0x71]=6; OP[0x72]=12; OP[0x73]=6
OP[0x74]=6; OP[0x75]=6; r(0x76,0x78,0); OP[0x79]=6; OP[0x7A]=0; r(0x7B,0x81,6); r(0x82,0x8B,0); OP[0x8C]=6; OP[0x8D]=6
OP[0x8E]=0; OP[0x8F]=6; r(0x90,0xA2,0); OP[0xA3]=6; OP[0xA4]=6; OP[0xA5]=6; r(0xB3,0xBA,0); OP[0xC2]=6; OP[0xC3]=0; OP[0xC6]=6
OP[0xD0]=6; r(0xD1,0xDC,0); OP[0xDD]=8; OP[0xDE]=7; r(0xDF,0xE0,0)
OP2 = {0x00:0,0x01:0,0x02:0,0x03:0,0x04:0,0x05:0,0x06:6,0x07:6,0x09:10,0x0A:10,0x0B:10,0x0C:10,0x0D:10,0x0E:10,
       0x0F:0,0x11:0,0x12:1,0x13:0,0x14:0,0x15:6,0x16:6,0x17:0,0x18:0,0x19:1,0x1A:0,0x1C:6,0x1D:0,0x1E:0}
SZ = {0:0,1:1,2:4,3:8,4:4,5:8,6:4,7:1,8:4,10:2,11:1,12:4}
class Asm:
    def __init__(s,p):
        s.pe = pe = dnfile.dnPE(p); s.data = pe.__data__; t = s.t = pe.net.mdtables
        s.owner = {}
        for ty in t.TypeDef.rows:
            n = f"{ty.TypeNamespace}.{ty.TypeName}"
            for m in ty.MethodList: s.owner[m.row_index] = n
        s.fowner = {}
        for ty in t.TypeDef.rows:
            for f in ty.FieldList: s.fowner[f.row_index] = f"{ty.TypeNamespace}.{ty.TypeName}"
    def us(s, idx):
        try: return repr(s.pe.net.user_strings.get(idx).value)
        except Exception: return f"us#{idx}"
    def tok(s, tk):
        tbl, row = tk >> 24, tk & 0xFFFFFF
        t = s.t
        try:
            if tbl == 0x06: return f"{s.owner.get(row)}::{t.MethodDef.rows[row-1].Name}"
            if tbl == 0x04: return f"{s.fowner.get(row)}::{t.Field.rows[row-1].Name}"
            if tbl == 0x02: x=t.TypeDef.rows[row-1]; return f"{x.TypeNamespace}.{x.TypeName}"
            if tbl == 0x01: x=t.TypeRef.rows[row-1]; return f"{x.TypeNamespace}.{x.TypeName}"
            if tbl == 0x0A:
                x=t.MemberRef.rows[row-1]; c=x.Class
                cn = c.row.TypeName if hasattr(c.row,'TypeName') else c.table
                return f"{getattr(c.row,'TypeNamespace','')}.{cn}::{x.Name}"
            if tbl == 0x1B: return f"typespec#{s.t.TypeSpec.rows[row-1].Signature.hex()}"
            if tbl == 0x2B: x=t.MethodSpec.rows[row-1]; return f"spec({s.tok(x.Method.table.number<<24|x.Method.row_index) if hasattr(x.Method,'table') else x.Method})"
        except Exception as e: return f"tok{tk:08x}?"
        return f"tok{tk:08x}"
    def body(s, row):
        m = s.t.MethodDef.rows[row-1]
        if not m.Rva: return None
        off = s.pe.get_offset_from_rva(m.Rva); d = s.data; b = d[off]
        if b & 3 == 2: code = d[off+1:off+1+(b>>2)]
        else:
            flags, maxst, size, ltok = struct.unpack_from('<HHII', d, off)
            code = d[off+(flags>>12)*4: off+(flags>>12)*4+size]
        return s.dis(code)
    def dis(s, c):
        i = 0; out = []
        while i < len(c):
            st = i; o = c[i]; i += 1
            if o == 0xFE: o2 = c[i]; i += 1; k = OP2.get(o2, 0); name = f"FE{o2:02X}"
            else: k = OP.get(o, 0); name = f"{o:02X}"
            if k == 9:
                n = struct.unpack_from('<I', c, i)[0]; i += 4
                tg = struct.unpack_from(f'<{n}i', c, i); i += 4*n
                out.append((st, name, ('sw', tg, i))); continue
            sz = SZ[k]; raw = c[i:i+sz]; i += sz
            if k == 6: arg = s.tok(struct.unpack('<I', raw)[0])
            elif k == 12: arg = s.us(struct.unpack('<I', raw)[0] & 0xFFFFFF)
            elif k == 7: arg = ('br', i + struct.unpack('<b', raw)[0])
            elif k == 8: arg = ('br', i + struct.unpack('<i', raw)[0])
            else: arg = raw.hex()
            out.append((st, name, arg))
        # normalize branch targets to instruction indexes
        idx = {st: n for n, (st, _, _) in enumerate(out)}
        res = []
        for st, name, arg in out:
            if isinstance(arg, tuple) and arg[0] == 'br': arg = f"->@{idx.get(arg[1], '?')}"
            elif isinstance(arg, tuple) and arg[0] == 'sw': arg = "sw" + str([idx.get(arg[2]+t,'?') for t in arg[1]])
            # normalize short/long branch forms (dnSpy may re-optimize)
            res.append((name, arg))
        return res
    def methods(s):
        cnt = defaultdict(int); out = {}
        for i, m in enumerate(s.t.MethodDef.rows, 1):
            k = f"{s.owner.get(i)}::{m.Name}"; cnt[k] += 1
            out[f"{k}[{cnt[k]}]"] = i
        return out
BRMAP = {f"{0x2B+j:02X}": f"{0x38+j:02X}" for j in range(13)}
BRMAP["DE"] = "DD"
def norm(b): return [(BRMAP.get(n, n), a) for n, a in b] if b else b
if __name__ == "__main__":
    A, B = Asm(sys.argv[1]), Asm(sys.argv[2])
    ma, mb = A.methods(), B.methods()
    print("only in orig:", [k for k in ma if k not in mb][:20]); print("only in patched:", [k for k in mb if k not in ma][:20])
    n = 0
    for k in ma:
        if k in mb:
            ba, bb = norm(A.body(ma[k])), norm(B.body(mb[k]))
            if ba != bb: n += 1; print("DIFF", k, len(ba or []), len(bb or []))
    print("total diffs", n)
