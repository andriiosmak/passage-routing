#!/usr/bin/env bash
set -euo pipefail
hook="$PWD/.githooks/pre-push"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_COMMON_DIR GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES
git -c init.templateDir= init -q "$tmp/space here"
cd "$tmp/space here"
git config --local core.hooksPath /dev/null
git config --local user.name Fixture
git config --local user.email test@example.invalid
git config --local commit.gpgsign false
mkdir scripts
echo 'test "$1" = routes && test ! -e broken && test ! -e stale' > scripts/preflight.sh
git add scripts
git -c user.name=Fixture -c user.email=test@example.invalid commit -qm green
green=$(git rev-parse HEAD)
touch stale
echo "HEAD $green refs/heads/main 0" | bash "$hook"
touch broken
git add broken
git -c user.name=Fixture -c user.email=test@example.invalid commit -qm red
red=$(git rev-parse HEAD)
if echo "HEAD $red refs/heads/main 0" | bash "$hook"; then exit 1; fi
if printf 'HEAD %s refs/heads/main 0\nHEAD %s refs/tags/v1 0\n' "$green" "$green" | bash "$hook"; then exit 1; fi
echo ": 000000 refs/tags/v1 $red" | bash "$hook"

annotated=$(printf 'object %s\ntype commit\ntag fixture\ntagger Fixture <test@example.invalid> 1700000000 +0000\n\nfixture\n' "$green" | git mktag)
if echo "refs/tags/release-fixture $annotated refs/tags/v2 0" | bash "$hook"; then exit 1; fi
git config --local passage.releaseRef refs/heads/stable
if echo "HEAD $green refs/heads/stable 0" | bash "$hook"; then exit 1; fi
if printf 'HEAD %s refs/heads/feature 0\nHEAD %s refs/tags/test 0\n' "$green" "$red" | bash "$hook"; then exit 1; fi
git switch -q --detach "$green"
echo "HEAD $green refs/heads/feature 0" | bash "$hook"
