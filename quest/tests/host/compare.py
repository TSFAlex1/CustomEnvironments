"""Compares the C# and C++ digests line by line; numbers may differ by a small tolerance."""
import re
import sys

TOLERANCE = 0.002
NUMBER = re.compile(r"-?\d+\.\d+")


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return [line.rstrip("\r\n") for line in f]


def close(a, b):
    if a == b:
        return True
    ta, tb = NUMBER.split(a), NUMBER.split(b)
    if ta != tb:
        return False
    na, nb = [float(x) for x in NUMBER.findall(a)], [float(x) for x in NUMBER.findall(b)]
    return len(na) == len(nb) and all(abs(x - y) <= TOLERANCE * max(1.0, abs(x)) for x, y in zip(na, nb))


cs, cpp = read(sys.argv[1]), read(sys.argv[2])
bad = 0
for i in range(max(len(cs), len(cpp))):
    a = cs[i] if i < len(cs) else "<missing>"
    b = cpp[i] if i < len(cpp) else "<missing>"
    if not close(a, b):
        bad += 1
        if bad <= 12:
            print(f"line {i + 1}:\n  C#  : {a}\n  C++ : {b}")
print(f"{len(cs)} C# lines, {len(cpp)} C++ lines, {bad} differ")
sys.exit(1 if bad else 0)
