#!/usr/bin/env bash
# Checks that what CI and the server fetch by name is pinned to content that can't be moved (D22, D26). A
# tag can be pointed at other code later, as happened to tj-actions/changed-files in 2025; a commit SHA or
# an image digest can't.
#
#   ./scripts/check-pins.sh               # check the repository's files
#   ./scripts/check-pins.sh --verify      # ...and check each action's SHA is its commented release (network)
#   ./scripts/check-pins.sh --self-test   # check the rules against known examples (network, for --verify's)
#
# Rules:
#   Actions (every *.yml / *.yaml under .github/), one `uses:` per line, in block style:
#     uses: owner/repo[/path]@<40-character commit SHA> # vX.Y.Z   (Dependabot keeps both current)
#     uses: ./path/to/local/action                                  (part of this repository)
#     uses: docker://image@sha256:<64 hex>
#   Images: every FROM in the Dockerfile and image: in deploy/compose.yaml ends in @sha256:<64 hex>. The
#     app's own image is the exception: deploy-budget fills in its digest.
#   --verify: the SHA is the commit the commented tag names in the action's own repository, so a commit that
#     only exists in a fork (GitHub resolves those too) or a comment that names the wrong release fails.
set -euo pipefail

q="[\"']"
uses_key="(^[[:space:]-]*|[{,][[:space:]]*)${q}?uses${q}?[[:space:]]*:"
pinned_action="^[[:space:]-]*uses: ([^./@[:space:]\"'][^@[:space:]\"']*)@([0-9a-f]{40}) # (v?[0-9]+(\.[0-9]+)*)$"
other_action="^[[:space:]-]*uses: (\./[^[:space:]\"']+|docker://[^@[:space:]\"']+@sha256:[0-9a-f]{64})$"
pinned_image="@sha256:[0-9a-f]{64}$"
own_image='^[[:space:]]*image: ghcr\.io/jhonathann/budgetmanager@\$\{BUDGET_IMAGE_DIGEST:\?'

is_uses() { [[ ! "$1" =~ ^[[:space:]]*# && "$1" =~ $uses_key ]]; }
action_ok() { [[ "$1" =~ $pinned_action || "$1" =~ $other_action ]]; }
from_ok() { [[ ! "$1" =~ ^FROM[[:space:]] ]] || [[ "${1% AS *}" =~ $pinned_image ]]; }
image_ok() { [[ ! "$1" =~ ^[[:space:]]*image: || "$1" =~ $own_image ]] || [[ "${1%%[[:space:]]#*}" =~ $pinned_image ]]; }

# Prints "file:line: problem" (or a GitHub annotation on the PR's diff) and remembers that it failed.
failed=0
report() {
  failed=1
  if [[ "${GITHUB_ACTIONS:-}" == "true" ]]; then
    echo "::error file=$1,line=$2::$3"
  else
    echo "$1:$2: $3" >&2
  fi
}

# Resolves owner/repo's tag to its commit (the peeled commit for an annotated tag).
tag_commit() {
  local refs
  refs=$(git ls-remote "https://github.com/$1" "refs/tags/$2" "refs/tags/$2^{}") || return 1
  awk -v peeled="refs/tags/$2^{}" '$2 == peeled { p = $1 } { a = $1 } END { print (p != "" ? p : a) }' <<< "$refs"
}

# Checks one pinned action line against GitHub; prints the reason when it doesn't match.
verify_action() {
  [[ "$1" =~ $pinned_action ]] || return 0
  local repo sha tag commit
  repo=$(cut -d/ -f1-2 <<< "${BASH_REMATCH[1]}")
  sha=${BASH_REMATCH[2]}
  tag=${BASH_REMATCH[3]}
  commit=$(tag_commit "$repo" "$tag") || { echo "can't reach github.com/$repo"; return 1; }
  [[ -n "$commit" ]] || { echo "$repo has no tag $tag"; return 1; }
  [[ "$commit" == "$sha" ]] || { echo "$repo $tag is commit $commit, not $sha"; return 1; }
}

check_actions() {
  local root=$1 verify=$2 file rel n line reason
  local -a files
  mapfile -t files < <(find "$root/.github" -type f \( -name '*.yml' -o -name '*.yaml' \) | sort)
  if ((${#files[@]} == 0)); then
    report ".github" 0 "No workflow files found; is this the repository's root?"
    return
  fi
  for file in "${files[@]}"; do
    rel=${file#"$root"/}
    n=0
    while IFS= read -r line || [[ -n "$line" ]]; do
      n=$((n + 1))
      is_uses "$line" || continue
      if ! action_ok "$line"; then
        report "$rel" "$n" "Pin it as: owner/action@<40-character commit SHA> # vX.Y.Z (D22)."
      elif [[ "$verify" == "true" ]] && ! reason=$(verify_action "$line"); then
        report "$rel" "$n" "The SHA isn't the commented release: $reason (D22)."
      fi
    done < "$file"
  done
}

check_images() {
  local root=$1 rel n line
  for rel in Dockerfile deploy/compose.yaml; do
    n=0
    while IFS= read -r line || [[ -n "$line" ]]; do
      n=$((n + 1))
      if ! from_ok "$line" || ! image_ok "$line"; then
        report "$rel" "$n" "Pin the image by digest: name:tag@sha256:<64 hex> (D26)."
      fi
    done < "$root/$rel"
  done
}

self_test() {
  local sha=3d3c42e5aac5ba805825da76410c181273ba90b1 digest line ok=1 dir
  digest="sha256:$(printf 'a%.0s' {1..64})"
  local -a good_actions=(
    "      - uses: actions/checkout@$sha # v7.0.1"
    "        uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0"
    "    uses: org/repo/.github/workflows/release.yml@$sha # v1.2.3"
    "      - uses: some/action@$sha # 2.0"
    "      - uses: ./.github/actions/setup"
    "      - uses: docker://alpine:3@$digest"
  )
  local -a bad_actions=(
    "      - uses: actions/checkout@v7"
    "      - uses: actions/checkout@$sha"
    "      - uses: actions/checkout@3d3c42e # v7.0.1"
    "      - uses: actions/checkout@$sha #v7.0.1"
    "      - uses: actions/checkout@$sha # v7.0.1 "
    "      - uses: actions/checkout@$sha # v8.0.0-beta.1"
    "      - uses: actions/checkout@$sha # latest"
    "      - uses: \"actions/checkout@$sha\" # v7.0.1"
    "      - uses: evil/x@v1 # uses: actions/checkout@$sha # v7.0.1"
    "      - { uses: evil/x@v1 }"
    "      - \"uses\": evil/x@v1"
    "      - uses: docker://alpine:3"
    "      - uses: @$sha # v1"
  )
  local -a not_uses=(
    "      # - uses: actions/checkout@v7"
    "        run: echo uses"
    "      - name: Check that workflow actions are pinned"
  )
  local -a good_images=(
    "FROM --platform=\$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@$digest AS build"
    "FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@$digest"
    "    image: caddy:2-alpine@$digest"
    "    image: postgres:18-alpine@$digest # comment"
    "  image: ghcr.io/jhonathann/budgetmanager@\${BUDGET_IMAGE_DIGEST:?set by deploy-budget}"
    "ENV DOTNET_NOLOGO=1"
  )
  local -a bad_images=(
    "FROM mcr.microsoft.com/dotnet/aspnet:10.0"
    "FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build"
    "    image: caddy:2-alpine"
    "    image: postgres:18-alpine@sha256:abc"
    "  image: ghcr.io/jhonathann/budgetmanager:latest"
  )
  for line in "${good_actions[@]}"; do
    if ! { is_uses "$line" && action_ok "$line"; }; then echo "should pass: $line" >&2; ok=0; fi
  done
  for line in "${bad_actions[@]}"; do
    if ! is_uses "$line" || action_ok "$line"; then echo "should fail: $line" >&2; ok=0; fi
  done
  for line in "${not_uses[@]}"; do
    ! is_uses "$line" || { echo "isn't a uses: line: $line" >&2; ok=0; }
  done
  for line in "${good_images[@]}"; do
    if ! { from_ok "$line" && image_ok "$line"; }; then echo "should pass: $line" >&2; ok=0; fi
  done
  for line in "${bad_images[@]}"; do
    ! { from_ok "$line" && image_ok "$line"; } || { echo "should fail: $line" >&2; ok=0; }
  done

  # --verify against GitHub: the real release passes; a wrong release, a missing tag and another commit fail.
  verify_action "      - uses: actions/checkout@$sha # v7.0.1" >/dev/null || { echo "should verify: v7.0.1" >&2; ok=0; }
  for line in "      - uses: actions/checkout@$sha # v7.0.0" "      - uses: actions/checkout@$sha # v0.0.999" \
    "      - uses: actions/checkout@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v7.0.1"; do
    ! verify_action "$line" >/dev/null || { echo "shouldn't verify: $line" >&2; ok=0; }
  done

  # The file scan reads .yaml files and nested folders too, and fails on an empty .github.
  dir=$(mktemp -d)
  trap 'rm -rf "$dir"' RETURN
  mkdir -p "$dir/.github/workflows" "$dir/.github/actions/setup"
  printf 'steps:\n  - uses: actions/checkout@v7\n' > "$dir/.github/workflows/release.yaml"
  printf 'runs:\n  steps:\n    - uses: actions/setup-dotnet@v6\n' > "$dir/.github/actions/setup/action.yml"
  # Each scan runs in a subshell, so its failures don't count as this run's; it prints its own result last.
  local out
  out=$(GITHUB_ACTIONS=false check_actions "$dir" false 2>&1; echo "failed=$failed")
  if [[ "$out" != *"release.yaml:2:"* || "$out" != *"action.yml:3:"* || "$out" != *"failed=1" ]]; then
    echo "scan missed: $out" >&2
    ok=0
  fi
  rm -rf "${dir:?}/.github"/*
  out=$(check_actions "$dir" false 2>&1; echo "failed=$failed")
  if [[ "$out" != *"failed=1" ]]; then echo "empty .github passed: $out" >&2; ok=0; fi

  if ((ok)); then echo "Self-test passed."; else echo "Self-test failed." >&2; exit 1; fi
}

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
case "${1:-}" in
  --self-test) self_test ;;
  --verify | "")
    check_actions "$root" "$([[ "${1:-}" == "--verify" ]] && echo true || echo false)"
    check_images "$root"
    if ((failed)); then exit 1; fi
    echo "Every action and image is pinned."
    ;;
  *) echo "Usage: $0 [--verify | --self-test]" >&2; exit 2 ;;
esac
