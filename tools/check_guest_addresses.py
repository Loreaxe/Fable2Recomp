#!/usr/bin/env python3
"""Checks that no source adds a guest address to the guest memory base by hand.

`base + address` and `base[address]` are 0x1000 short from 0xE0000000 up in a build that adds the
physical offset in code (ARM64 Linux and Android, macOS on arm64). They compile everywhere and only
read the wrong bytes there. refii::GuestAt and refii::GuestByte (core/guest_address.h) or
rex::memory::GuestPtr are right in every build.

It goes by names: a variable called base, base_, t_base, g_base, step_base, membase, guest_base or
remote_base, a cast of one, and a call of the SDK's or the bridge's membase getter.

Usage: check_guest_addresses.py [repository root]
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else pathlib.Path(__file__).resolve().parent.parent)

# Third-party code (the asset browser's submodule too), code without guest memory, and tests that lay
# out their own memory.
SKIPPED = re.compile(
    r"/thirdparty/|/tests/|^/Fable2/src/lua/|^/src/(?:xmadecode|shader|extractor|assetbrowser/assetbrowser-sdk)/")

# Files that refuse every address from 0xE0000000 up before the addition, and that plain tests
# compile without the SDK.
GATED = {
    "src/runtime/include/core/guest_memory.h",
    "src/runtime/include/core/guest_span.h",
}

NAME = r"(?:base_?|[tg]_base|step_base|membase|guest_base|remote_base)"
RAW = re.compile(
    rf"(?<![\w:]){NAME}(?:\s*\))*\s*(?:\[|\+(?![+=]))"  # base[at], base + at, (base) + at, cast(base)[at]
    r"|\b\w*(?:M|_m)embase\(\)\s*(?:\[|\+)"             # GetVirtualMembase() + at
)
# A closing bracket after the name also ends a call that takes the base: Gui(base) + 28u.
CAST = re.compile(r"_cast<[^;(]*>\($|(?:^|[^\w>\])])\($")
BLANK = re.compile(
    r'R"(\w*)\((?:.|\n)*?\)\1"|//[^\n]*|/\*(?:.|\n)*?\*/'
    r'|"(?:\\.|[^"\\\n])*"|(?<![0-9A-Fa-f])\'(?:\\.|[^\'\\\n])+\''
)


def raw_uses(text):
    """Yields the line of every hand-made translation, comments and literals left out."""
    plain = BLANK.sub(lambda m: re.sub(r"[^\n]", " ", m.group()), text)
    for m in RAW.finditer(plain):
        closing = m.group().count(")")
        if closing and "embase()" not in m.group():
            head = plain[:m.start()]
            if closing > 1 or not CAST.search(head[-120:]):
                continue
            if re.search(r"(?:size_t|u?int(?:ptr|32|64)?_t|double|float)>\($", head[-120:]):
                continue  # a number, not a pointer
        yield text.count("\n", 0, m.start()) + 1


def main():
    errors = files = 0
    for top in ("src", "Fable2/src", "Fable3/src"):
        for path in sorted((ROOT / top).rglob("*")):
            name = path.relative_to(ROOT).as_posix()
            if path.suffix not in (".cpp", ".h", ".inl") or SKIPPED.search("/" + name) or name in GATED:
                continue
            files += 1
            text = path.read_text(encoding="utf-8", errors="replace")
            for line in raw_uses(text):
                errors += 1
                print(f"error: {name}:{line}: {text.splitlines()[line - 1].strip()[:120]}")
    if errors:
        print("Use refii::GuestAt(base, address) or refii::GuestByte(base, address) (core/guest_address.h).")
    print(f"{files} files, {errors} raw guest addresses")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
