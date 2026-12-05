#!/usr/bin/env python3
"""Fails on a line of docs/**/*.md or README.md, outside fenced code, that starts with '#' followed by a character
other than '#' or a space (a wrapped "#123" issue reference, for instance).

Python-Markdown, which MkDocs runs, reads "#123); ..." at the start of a line as a level-1 heading: its hash-header
rule does not require a space after the hashes, and a lazy continuation line of a paragraph or list item takes it too.
Such a line became an <h1> inside the release notes of 11.2.0, under which every later version nested, so the page's
table of contents showed 11.2.0 alone. Rewrap the line so that it does not start with '#'.

Run from anywhere: paths are resolved from the repository root.
"""
import pathlib
import re
import sys

root = pathlib.Path(__file__).resolve().parents[2]
files = sorted((root / "docs").rglob("*.md")) + [root / "README.md"]

fence_open = re.compile(r"^\s*(`{3,}|~{3,})")
faulty = re.compile(r"^#{1,6}[^#\s]")

faults = []
for path in files:
    fence = None
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        match = fence_open.match(line)
        if match:
            marker = match.group(1)
            if fence is None:
                fence = marker
            elif marker[0] == fence[0] and len(marker) >= len(fence) and line.strip() == marker:
                fence = None  # a closing fence: the opening's character, at least as long, nothing after it
            continue
        if fence is None and faulty.match(line):
            faults.append(f"{path.relative_to(root)}:{number}: {line[:80]}")

if faults:
    print("Lines that Python-Markdown reads as headings (a '#' followed by neither '#' nor a space); rewrap them:")
    print("\n".join(faults))
    sys.exit(1)
print(f"No line starts with '#' followed by a character other than '#' or a space ({len(files)} files).")
