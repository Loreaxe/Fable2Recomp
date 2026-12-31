#!/usr/bin/env python3
"""python3 -m unittest discover -s tools/licenses/tests"""

import sys
import unittest
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from unneeded_lgpl_source import unneeded

A, B, C = "2c519190cd", "c305b8027e", "fba964bf60"
NOW = datetime(2026, 12, 31, 12, tzinfo=timezone.utc)


def archive(source, day):
    return {"name": f"lgpl-source-ffmpeg-libmspack-{source}.tar.xz", "createdAt": f"2026-12-{day:02}T09:00:00Z", "label": ""}


def package(platform, day, source=None):
    end = "apk" if platform == "android-arm64" else "zip"
    label = f"x.{end} (FFmpeg and libmspack source {source})" if source else ""
    return {"name": f"Fable.Return.to.Albion-{platform}.{end}", "createdAt": f"2026-12-{day:02}T10:00:00Z", "label": label}


class Unneeded(unittest.TestCase):
    def names(self, *assets):
        return [name.split("-")[-1].split(".")[0] for name in unneeded(list(assets), NOW)]

    def test_an_archive_no_package_names_goes(self):
        self.assertEqual(self.names(archive(A, 25), archive(B, 28), package("linux-arm64", 28, B)), [A])

    def test_a_platform_that_stayed_behind_keeps_its_archive(self):
        self.assertEqual(self.names(archive(A, 25), archive(B, 28), package("linux-arm64", 28, B),
                                    package("macos-arm64", 25, A)), [])

    def test_a_package_that_went_back_keeps_the_older_archive(self):
        self.assertEqual(self.names(archive(A, 25), archive(B, 28), package("android-arm64", 30, A)), [B])

    def test_a_new_archive_waits_for_its_package(self):
        self.assertEqual(self.names(archive(B, 28), archive(C, 31), package("linux-arm64", 28, B)), [])

    def test_packages_without_a_label_keep_the_archive_of_their_time(self):
        self.assertEqual(self.names(archive(A, 25), archive(B, 28), archive(C, 30), package("macos-arm64", 28),
                                    package("linux-arm64", 30)), [A])

    def test_a_package_older_than_every_archive_keeps_none(self):
        self.assertEqual(self.names(archive(B, 28), package("macos-arm64", 23)), [B])

    def test_other_files_are_never_named(self):
        self.assertEqual(self.names({"name": "notes.txt", "createdAt": "2026-12-01T00:00:00Z", "label": ""}), [])


if __name__ == "__main__":
    unittest.main()
