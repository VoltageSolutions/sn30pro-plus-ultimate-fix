import sys; sys.path.insert(0,'/home/claude/scripts')
from ildiff import Asm
A, B = Asm(sys.argv[1]), Asm(sys.argv[2]); ma, mb = A.methods(), B.methods()
for k in sys.argv[3:]:
    for lab, X, m in (("ORIG", A, ma), ("PATCHED", B, mb)):
        print(f"===== {lab} {k}")
        for n, (op, arg) in enumerate(X.body(m[k])): print(f"  @{n:<3} {op:5} {arg}")
