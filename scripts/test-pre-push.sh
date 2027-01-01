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
cat > scripts/preflight.sh <<'FIXTURE'
set -eu
test "$1" = release
test ! -e broken
test ! -e stale
if [[ ! -e incomplete ]]; then echo "Passed release in 1s"; fi
FIXTURE
git add scripts
git -c user.name=Fixture -c user.email=test@example.invalid commit -qm green
green=$(git rev-parse HEAD)
touch stale
echo "HEAD $green refs/heads/main 0" | bash "$hook"
retry=$(echo "HEAD $green refs/heads/main 0" | bash "$hook")
[[ $retry == *"Reusing completed release preflight"* ]]
fresh=$(echo "HEAD $green refs/heads/main 0" | bash "$hook")
[[ $fresh == *"Passed release"* ]]
changed=$(echo "HEAD $green refs/heads/main $green" | bash "$hook")
[[ $changed == *"Passed release"* ]]
touch broken
git add broken
git -c user.name=Fixture -c user.email=test@example.invalid commit -qm red
red=$(git rev-parse HEAD)
if echo "HEAD $red refs/heads/main 0" | bash "$hook"; then exit 1; fi
result=$(printf 'HEAD %s refs/heads/main 0\nHEAD %s refs/tags/v1 0\n' "$green" "$green" | bash "$hook")
[[ $(grep -c '^Passed release' <<< "$result") == 1 ]]
echo ": 000000 refs/tags/v1 $red" | bash "$hook"

annotated=$(printf 'object %s\ntype commit\ntag fixture\ntagger Fixture <test@example.invalid> 1700000000 +0000\n\nfixture\n' "$green" | git mktag)
echo "refs/tags/release-fixture $annotated refs/tags/v2 0" | bash "$hook"
echo "HEAD $green refs/heads/stable 0" | bash "$hook"
if printf 'HEAD %s refs/heads/feature 0\nHEAD %s refs/tags/test 0\n' "$green" "$red" | bash "$hook"; then exit 1; fi
git switch -q --detach "$green"
echo "HEAD $green refs/heads/feature 0" | bash "$hook"
touch incomplete
git add incomplete
git commit -qm incomplete
if echo "HEAD $(git rev-parse HEAD) refs/heads/main 0" | bash "$hook"; then exit 1; fi
