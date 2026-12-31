#!/usr/bin/env python3
"""Names the LGPL source archives of a release that none of its packages needs any more.

    gh release view <tag> --json assets | unneeded_lgpl_source.py

publish_packages.sh labels each package with the source it was built from.
"""

import json
import re
import sys
from datetime import datetime, timedelta, timezone

ARCHIVE = re.compile(r"lgpl-source-ffmpeg-libmspack-([0-9a-f]{10})\.tar\.xz")
LABEL = re.compile(r"source ([0-9a-f]{10})\b")
# Another platform attaches its archive before its package, so a new archive is left alone.
SETTLED = timedelta(days=1)


def unneeded(assets, now):
    """The names of the archives to remove, oldest first."""
    came = {a["name"]: datetime.fromisoformat(a["createdAt"].replace("Z", "+00:00")) for a in assets}
    archives = sorted((name for name in came if ARCHIVE.fullmatch(name)), key=came.get)
    needed = set()
    for asset in assets:
        if not asset["name"].endswith((".zip", ".apk")):
            continue
        label = LABEL.search(asset.get("label") or "")
        if label:
            needed.add(label[1])
            continue
        # A package from before the labels: the newest archive that was there when it came.
        there = [name for name in archives if came[name] <= came[asset["name"]]]
        if there:
            needed.add(ARCHIVE.fullmatch(there[-1])[1])
    return [name for name in archives
            if ARCHIVE.fullmatch(name)[1] not in needed and now - came[name] > SETTLED]


if __name__ == "__main__":
    print("\n".join(unneeded(json.load(sys.stdin)["assets"], datetime.now(timezone.utc))))
