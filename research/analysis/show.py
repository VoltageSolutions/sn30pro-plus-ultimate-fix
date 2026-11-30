import sys; sys.path.insert(0,'/home/claude/scripts')
from ildiff import Asm, norm
from collections import Counter
A, B = Asm(sys.argv[1]), Asm(sys.argv[2]); ma, mb = A.methods(), B.methods()
kinds = Counter(); real = []
for k in ma:
    if k not in mb: continue
    ba, bb = norm(A.body(ma[k])), norm(B.body(mb[k]))
    if ba == bb: continue
    if len(ba) != len(bb): real.append(k); continue
    d = [(x, y) for x, y in zip(ba, bb) if x != y]
    if all(x[0] == y[0] for x, y in d): kinds[(d[0][0][0], str(d[0][0][1])[:40], str(d[0][1][1])[:40])] += 1
    else: real.append(k)
print("operand-only diffs (top patterns):")
for p, c in kinds.most_common(8): print(c, p)
print("REAL:", real)
