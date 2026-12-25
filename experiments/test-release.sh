#!/bin/bash
# Run "bash experiments/test-release.sh dist" on Linux to simulate publication.
set -eu
dir=$(mktemp -d)
trap 'rm -rf "$dir"' EXIT
sed -n '/^          sha256sum/,$s/^          //p' .github/workflows/release.yml > "$dir/publish.sh"
TAG=v$(python package.py --version)
GITHUB_SHA=$(git rev-parse HEAD)
export TAG GITHUB_SHA
cp "$1"/ANCadXDataLuaWeb-external-http-"$TAG".zip "$1"/ANCadXDataLuaWeb-manual-install-"$TAG".zip "$1"/release-manifest.txt "$dir"
cd "$dir"
gh() {
    case "$1 $2" in
        "release view")
            test -f published.json || return 1
            cat published.json
            ;;
        "release create")
            test ! -f published.json
            test "$3" = "$TAG"
            test -s "$4"
            test -s "$5"
            test -s "$6"
            test "$7" = '--target'
            test "$8" = "$GITHUB_SHA"
            grep -qF "$4" notes.md
            grep -qF '%APPDATA%\Autodesk\ApplicationPlugins' notes.md
            jq -n --arg zip "$4" '{assets:[{name:$zip}]}' >published.json
            ;;
        *) exit 2 ;;
    esac
}
(. ./publish.sh)
test -s published.json
cat notes.md
(. ./publish.sh)
echo invalid >> ANCadXDataLuaWeb-manual-install-"$TAG".zip
set +e
(set -e; . ./publish.sh)
status=$?
set -e
if [ "$status" = 0 ]; then echo 'Accepted a corrupt archive'; exit 1; fi
echo 'Verified new publication, repeat and checksum failure with mock gh'
