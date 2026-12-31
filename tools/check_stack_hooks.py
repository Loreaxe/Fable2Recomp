#!/usr/bin/env python3
"""Checks that every mid function hook reads the guest stack through refii::HookedFrame.

Codegen lowers r1 by rex::ppc::kRedZone around a mid function hook call, so ctx.r1 in a hook body
is not the hooked function's r1. Nothing warns when a body forgets that. This does, for:
  - a hook that lists "r1" as a register (codegen refuses it too),
  - a hook that takes ctx and uses ctx.r1 itself, or takes ctx and never asks for the frame,
  - a hook that reaches the context another way (ContextOf) and uses its r1.

Usage: check_stack_hooks.py [repository root] [--list]
"""
import pathlib
import re
import sys
import tomllib

ARGS = [a for a in sys.argv[1:] if not a.startswith("--")]
ROOT = pathlib.Path(ARGS[0] if ARGS else pathlib.Path(__file__).resolve().parent.parent)


def hooks():
    """Yields (config, name, address, registers) for every [[midasm_hook]] entry."""
    for path in sorted(ROOT.glob("Fable*/versions/*/*_config.toml")):
        for hook in tomllib.loads(path.read_text(encoding="utf-8")).get("midasm_hook", []):
            yield path.parent.name, hook["name"], f"0x{hook['address']:08X}", hook.get("registers", [])


def bodies():
    """Maps a hook name to its bodies as (file, line, text without comments)."""
    found = {}
    for game in ("Fable2/src", "Fable3/src", "src"):
        for path in sorted((ROOT / game).rglob("*.cpp")):
            text = path.read_text(encoding="utf-8", errors="replace")
            plain = re.sub(r"//[^\n]*", lambda m: " " * len(m.group()), text)
            for m in re.finditer(r"^\s*(?:extern \"C\" )?(?:void|bool) (Refii\w+?)(##\w+)?\(([^)]*)\)\s*\{", plain, re.M):
                at, depth = m.end(), 1
                while depth and at < len(plain):
                    depth += {"{": 1, "}": -1}.get(plain[at], 0)
                    at += 1
                line = text.count("\n", 0, m.start(1)) + 1
                entry = (str(path.relative_to(ROOT)), line, plain[m.start():at])
                if m.group(2):  # a body written by a macro, its name pasted from the macro's argument
                    macro = re.findall(r"#define (\w+)\(", plain[:m.start()])[-1]
                    for use in re.findall(rf"^{macro}\((\w+)\)", plain, re.M):
                        found.setdefault(m.group(1) + use, []).append(entry)
                else:
                    found.setdefault(m.group(1), []).append(entry)
    return found


def main():
    body_of, errors, stack, entries, names = bodies(), [], {}, 0, set()
    for config, name, address, regs in hooks():
        entries += 1
        names.add(name)
        where = f"{config} {address} {name}"
        if "r1" in regs:
            errors.append(f'{where}: lists "r1"; list "ctx" and use refii::HookedFrame(ctx)')
        if name not in body_of:
            errors.append(f"{where}: no body found")
            continue
        if "ctx" in regs:
            stack.setdefault(name, []).append(f"{config} {address}")
    for name in sorted(names & body_of.keys()):
        for file, line, text in body_of[name]:
            where = f"{file}:{line} {name}"
            if re.search(r"\b(ctx|ContextOf\(\w+\))\.r1\b", text):
                errors.append(f"{where}: uses the lowered r1; use refii::HookedFrame(ctx)")
            if name in stack and "HookedFrame(ctx)" not in text:
                target = re.search(r"\breturn (Refii\w+)\(ctx\b", text)
                if not target or target.group(1) not in stack:
                    errors.append(f"{where}: takes ctx but never asks for the hooked frame")
    if "--list" in sys.argv:
        for name in sorted(stack):
            file, line, text = body_of[name][0]
            print(f"{name}  {file}:{line}  {'; '.join(stack[name])}")
    for error in errors:
        print("error:", error)
    print(f"{entries} hook entries, {len(names)} bodies, {len(stack)} of them read the stack "
          f"({sum(map(len, stack.values()))} entries), {len(errors)} errors")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
