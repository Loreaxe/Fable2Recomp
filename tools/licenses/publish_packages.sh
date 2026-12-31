#!/usr/bin/env bash
# Attaches packages to a release together with the source of their LGPL libraries, then removes the
# source archives no package of the release needs any more.
#
#   publish_packages.sh <release tag> <folder with the packages>
#
# A package's label on the release names its source archive, so the two are always replaced in one
# step. Needs GH_TOKEN and GH_REPO. DRY_RUN=1 only says what the clean-up would remove.
set -euo pipefail

tag=$1
packages=$2
here=$(dirname "${BASH_SOURCE[0]}")
prefix=lgpl-source-ffmpeg-libmspack-

if [ -z "${DRY_RUN:-}" ]; then
	sources=$(mktemp -d)
	trap 'rm -rf "$sources"' EXIT
	"$here/attach_lgpl_source.sh" "$sources" "$tag"
	hash=$(basename "$sources"/"$prefix"*.tar.xz .tar.xz)
	hash=${hash#"$prefix"}

	# A desktop package is a zip, the phone's an APK.
	shopt -s nullglob
	files=()
	for file in "$packages"/*.zip "$packages"/*.apk; do
		files+=("$file#$(basename "$file") (FFmpeg and libmspack source $hash)")
	done
	[ ${#files[@]} -gt 0 ] || { echo "No package in $packages" >&2; exit 1; }
	gh release upload "$tag" "${files[@]}" --clobber
	# Another platform's clean-up may have run in between.
	"$here/attach_lgpl_source.sh" "$sources" "$tag"
fi

old=$(gh release view "$tag" --json assets | python3 "$here/unneeded_lgpl_source.py")
for name in $old; do
	echo "No package needs $name any more"
	# Two platforms may remove the same archive at the same moment.
	[ -n "${DRY_RUN:-}" ] || gh release delete-asset "$tag" "$name" --yes || true
done
