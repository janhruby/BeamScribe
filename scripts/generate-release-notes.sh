#!/usr/bin/env bash
set -euo pipefail

REPO="${GITHUB_REPOSITORY:-}"
EVENT_NAME=""
REF_TYPE=""
REF_NAME=""
TARGET_COMMITISH=""
INPUT_VERSION=""
INPUT_PUBLISH=""
INPUT_PREVIOUS_TAG=""
OUTPUT_PATH="release-notes.md"
GITHUB_OUTPUT_PATH="${GITHUB_OUTPUT:-}"
GITHUB_STEP_SUMMARY_PATH="${GITHUB_STEP_SUMMARY:-}"
RELEASES_FILE=""
NOTES_RESPONSE_FILE=""

usage() {
  cat <<'EOF'
Usage: ./scripts/generate-release-notes.sh [options]

Resolves release metadata and generates Markdown release notes using the
GitHub Release Notes API (POST /repos/{owner}/{repo}/releases/generate-notes).

Options:
  --repo <owner/repo>              GitHub repository (default: $GITHUB_REPOSITORY)
  --event-name <event>             GitHub event name (e.g. push, workflow_dispatch)
  --ref-type <type>                Git ref type (e.g. tag, branch)
  --ref-name <name>                Git ref name (e.g. v0.9.0, main)
  --target-commitish <sha>         Commit SHA or branch for untagged releases
  --input-version <ver>            SemVer input for workflow_dispatch events
  --input-publish <bool>           Publish flag for workflow_dispatch events (true/false)
  --input-previous-tag <tag>       Optional override for release-notes starting tag
  --output <path>                  Output Markdown path (default: release-notes.md)
  --github-output <path>           Path to $GITHUB_OUTPUT file
  --github-step-summary <path>     Path to $GITHUB_STEP_SUMMARY file
  --releases-file <path>           Offline JSON file matching `gh release list --json tagName`
  --notes-response-file <path>     Offline JSON file matching generate-notes API response
  -h, --help                       Show this help message
EOF
}

require_value() {
  local opt="$1"
  local count="$2"
  if [ "$count" -lt 2 ]; then
    echo "Error: option '$opt' requires a value." >&2
    exit 2
  fi
}

trim() {
  local value="$1"
  value="${value#"${value%%[![:space:]]*}"}"
  value="${value%"${value##*[![:space:]]}"}"
  printf '%s' "$value"
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --repo)
      require_value "$1" "$#"
      REPO="$2"
      shift 2
      ;;
    --event-name)
      require_value "$1" "$#"
      EVENT_NAME="$2"
      shift 2
      ;;
    --ref-type)
      require_value "$1" "$#"
      REF_TYPE="$2"
      shift 2
      ;;
    --ref-name)
      require_value "$1" "$#"
      REF_NAME="$2"
      shift 2
      ;;
    --target-commitish)
      require_value "$1" "$#"
      TARGET_COMMITISH="$2"
      shift 2
      ;;
    --input-version)
      require_value "$1" "$#"
      INPUT_VERSION="$2"
      shift 2
      ;;
    --input-publish)
      require_value "$1" "$#"
      INPUT_PUBLISH="$2"
      shift 2
      ;;
    --input-previous-tag)
      require_value "$1" "$#"
      INPUT_PREVIOUS_TAG="$2"
      shift 2
      ;;
    --output)
      require_value "$1" "$#"
      OUTPUT_PATH="$2"
      shift 2
      ;;
    --github-output)
      require_value "$1" "$#"
      GITHUB_OUTPUT_PATH="$2"
      shift 2
      ;;
    --github-step-summary)
      require_value "$1" "$#"
      GITHUB_STEP_SUMMARY_PATH="$2"
      shift 2
      ;;
    --releases-file)
      require_value "$1" "$#"
      RELEASES_FILE="$2"
      shift 2
      ;;
    --notes-response-file)
      require_value "$1" "$#"
      NOTES_RESPONSE_FILE="$2"
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if ! command -v jq >/dev/null 2>&1; then
  echo "Error: required command 'jq' not found in PATH." >&2
  exit 1
fi

if [ -z "$RELEASES_FILE" ] || [ -z "$NOTES_RESPONSE_FILE" ]; then
  if ! command -v gh >/dev/null 2>&1; then
    echo "Error: required command 'gh' not found in PATH." >&2
    exit 1
  fi
fi

REPO="$(trim "$REPO")"
if [ -z "$REPO" ]; then
  echo "Error: --repo (or GITHUB_REPOSITORY) is required." >&2
  exit 1
fi

EVENT_NAME="$(trim "$EVENT_NAME")"
if [ -z "$EVENT_NAME" ]; then
  echo "Error: --event-name is required." >&2
  exit 1
fi

REF_TYPE="$(trim "$REF_TYPE")"
REF_NAME="$(trim "$REF_NAME")"
TARGET_COMMITISH="$(trim "$TARGET_COMMITISH")"
OUTPUT_PATH="$(trim "$OUTPUT_PATH")"
if [ -z "$OUTPUT_PATH" ]; then
  echo "Error: --output must not be empty." >&2
  exit 1
fi

# 1. Resolve version, tag, publish flag, and artifact names
if [ "$EVENT_NAME" = "workflow_dispatch" ]; then
  RAW_VERSION="$INPUT_VERSION"
  PUBLISH_RAW="$(trim "$INPUT_PUBLISH" | tr '[:upper:]' '[:lower:]')"
  if [ -z "$PUBLISH_RAW" ]; then
    SHOULD_PUBLISH="false"
  elif [ "$PUBLISH_RAW" = "true" ] || [ "$PUBLISH_RAW" = "false" ]; then
    SHOULD_PUBLISH="$PUBLISH_RAW"
  else
    echo "Error: invalid --input-publish value '$INPUT_PUBLISH' (expected 'true' or 'false')." >&2
    exit 1
  fi
else
  RAW_VERSION="$REF_NAME"
  SHOULD_PUBLISH="true"
fi

VERSION="$(trim "$RAW_VERSION")"
while [[ "$VERSION" == [vV]* ]]; do
  VERSION="${VERSION:1}"
done

SEMVER_REGEX='^[0-9]+\.[0-9]+\.[0-9]+([+-][0-9A-Za-z.-]+)?$'
if ! [[ "$VERSION" =~ $SEMVER_REGEX ]]; then
  echo "Error: invalid SemVer 2.0 version: '$RAW_VERSION'" >&2
  exit 1
fi

TAG="v${VERSION}"
ARTIFACT_NAME="BeamScribe-win-x64-${TAG}"
NOTES_ARTIFACT_NAME="release-notes-${TAG}"

# 2. Validate optional --input-previous-tag
INPUT_PREVIOUS_TAG="$(trim "$INPUT_PREVIOUS_TAG")"
if [ -n "$INPUT_PREVIOUS_TAG" ]; then
  TAG_REGEX='^[0-9A-Za-z][0-9A-Za-z._/+:-]*$'
  if ! [[ "$INPUT_PREVIOUS_TAG" =~ $TAG_REGEX ]] || [[ "$INPUT_PREVIOUS_TAG" == *".."* ]]; then
    echo "Error: invalid --input-previous-tag value: '$INPUT_PREVIOUS_TAG'" >&2
    exit 1
  fi
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

RELEASES_JSON="$TMP_DIR/releases.json"
NOTES_JSON="$TMP_DIR/notes.json"
NOTES_ERR="$TMP_DIR/notes.err"

# 3. Resolve published releases
if [ -n "$RELEASES_FILE" ]; then
  if [ ! -f "$RELEASES_FILE" ]; then
    echo "Error: releases file '$RELEASES_FILE' not found." >&2
    exit 1
  fi
  cp "$RELEASES_FILE" "$RELEASES_JSON"
else
  if ! gh release list \
    --repo "$REPO" \
    --exclude-drafts \
    --exclude-pre-releases \
    --limit 20 \
    --json tagName > "$RELEASES_JSON"; then
    echo "Error: gh release list failed for '$REPO'." >&2
    exit 1
  fi
fi

if [ ! -s "$RELEASES_JSON" ]; then
  echo "Error: release list output is empty." >&2
  exit 1
fi

if ! jq -e 'type == "array"' "$RELEASES_JSON" >/dev/null 2>&1; then
  echo "Error: release list output is not a valid JSON array." >&2
  exit 1
fi

RELEASE_COUNT="$(jq 'length' "$RELEASES_JSON")"
if [ "$RELEASE_COUNT" -eq 0 ]; then
  HAS_PREVIOUS_RELEASE="false"
  PREVIOUS_TAG=""
  AUTO_NOTES_PREVIOUS_TAG=""
  echo "No prior published release found for ${REPO}; treating as initial release."
else
  HAS_PREVIOUS_RELEASE="true"
  PREVIOUS_TAG="$(jq -r '.[0].tagName // ""' "$RELEASES_JSON")"
  if [ -z "$PREVIOUS_TAG" ]; then
    echo "Error: latest published release is missing a tagName." >&2
    exit 1
  fi
  AUTO_NOTES_PREVIOUS_TAG="$(jq -r --arg tag "$TAG" '[.[] | .tagName // "" | select(. != "" and . != $tag)] | .[0] // ""' "$RELEASES_JSON")"
fi

if [ -n "$INPUT_PREVIOUS_TAG" ]; then
  NOTES_PREVIOUS_TAG="$INPUT_PREVIOUS_TAG"
else
  NOTES_PREVIOUS_TAG="$AUTO_NOTES_PREVIOUS_TAG"
fi

echo "Preparing BeamScribe ${VERSION} (tag: ${TAG}, publish: ${SHOULD_PUBLISH}, delta baseline: ${PREVIOUS_TAG:-none}, notes start tag: ${NOTES_PREVIOUS_TAG:-none})"

# 4. Generate release notes via GitHub API (or offline fixture)
call_generate_notes() {
  local commitish="$1"
  jq -n \
    --arg tag_name "$TAG" \
    --arg target_commitish "$commitish" \
    --arg previous_tag_name "$NOTES_PREVIOUS_TAG" \
    '{ tag_name: $tag_name }
     + (if $target_commitish != "" then { target_commitish: $target_commitish } else {} end)
     + (if $previous_tag_name != "" then { previous_tag_name: $previous_tag_name } else {} end)' \
    | gh api \
        --method POST \
        -H "Accept: application/vnd.github+json" \
        -H "X-GitHub-Api-Version: 2022-11-28" \
        "repos/${REPO}/releases/generate-notes" \
        --input - > "$NOTES_JSON" 2> "$NOTES_ERR"
}

if [ -n "$NOTES_RESPONSE_FILE" ]; then
  if [ ! -f "$NOTES_RESPONSE_FILE" ]; then
    echo "Error: notes response file '$NOTES_RESPONSE_FILE' not found." >&2
    exit 1
  fi
  cp "$NOTES_RESPONSE_FILE" "$NOTES_JSON"
else
  if [ "$REF_TYPE" = "tag" ]; then
    if ! call_generate_notes ""; then
      cat "$NOTES_ERR" >&2
      echo "Error: GitHub generate-notes API call failed for tag '${TAG}'." >&2
      exit 1
    fi
  else
    if ! call_generate_notes "$TARGET_COMMITISH"; then
      if [ -n "$REF_NAME" ] && [ "$REF_NAME" != "$TARGET_COMMITISH" ] && grep -Eiq '(400|422|target_commitish)' "$NOTES_ERR"; then
        echo "Warning: generate-notes failed with target_commitish='${TARGET_COMMITISH}'; retrying with ref '${REF_NAME}'." >&2
        if ! call_generate_notes "$REF_NAME"; then
          cat "$NOTES_ERR" >&2
          echo "Error: GitHub generate-notes API call failed for ref '${REF_NAME}'." >&2
          exit 1
        fi
      else
        cat "$NOTES_ERR" >&2
        echo "Error: GitHub generate-notes API call failed." >&2
        exit 1
      fi
    fi
  fi
fi

if ! jq -e 'type == "object"' "$NOTES_JSON" >/dev/null 2>&1; then
  echo "Error: generate-notes response is not a valid JSON object." >&2
  exit 1
fi

GENERATED_BODY="$(jq -r '
  (.body // "")
  | gsub("\r\n"; "\n")
  | gsub("\r"; "\n")
  | gsub("^([ \t]*\n)+"; "")
  | gsub("(\n[ \t]*)+$"; "")
  | if test("[^ \t\n]") then . else "" end
' "$NOTES_JSON")"

# 5. Synthesize fallback body if empty, then append Installation & Verification footer
if [ -z "$GENERATED_BODY" ]; then
  if [ -n "$NOTES_PREVIOUS_TAG" ]; then
    GENERATED_BODY="$(cat <<EOF
## What's Changed

No pull request changes recorded since \`${NOTES_PREVIOUS_TAG}\`.

**Full Changelog**: https://github.com/${REPO}/compare/${NOTES_PREVIOUS_TAG}...${TAG}
EOF
)"
  else
    GENERATED_BODY="$(cat <<EOF
## What's Changed

Initial release of BeamScribe \`${TAG}\`.
EOF
)"
  fi
fi

OUTPUT_DIR="$(dirname "$OUTPUT_PATH")"
if [ -n "$OUTPUT_DIR" ] && [ "$OUTPUT_DIR" != "." ]; then
  mkdir -p "$OUTPUT_DIR"
fi

{
  printf '%s\n\n---\n\n' "$GENERATED_BODY"
  cat <<EOF
### Installation & Verification

- **Windows Installer (x64):** Download and run \`BeamScribe-win-Setup.exe\` (Windows 10 build 19041+ / Windows 11 x64; installs the .NET 10 Desktop Runtime automatically if needed). Existing installations update automatically via **Help → Check for Updates...**.
- **Checksum Verification:** Verify downloaded files against \`SHA256SUMS.txt\`.
- **Build Provenance Attestation:**
  \`\`\`powershell
  gh attestation verify BeamScribe-win-Setup.exe --repo ${REPO}
  \`\`\`
EOF
} > "$OUTPUT_PATH"

if [ ! -s "$OUTPUT_PATH" ]; then
  echo "Error: generated release notes file '$OUTPUT_PATH' is empty." >&2
  exit 1
fi

# 6. Emit GitHub Actions outputs and step summary
if [ -n "$GITHUB_OUTPUT_PATH" ]; then
  OUTPUT_PARENT="$(dirname "$GITHUB_OUTPUT_PATH")"
  if [ -n "$OUTPUT_PARENT" ] && [ "$OUTPUT_PARENT" != "." ]; then
    mkdir -p "$OUTPUT_PARENT"
  fi
  {
    printf 'version=%s\n' "$VERSION"
    printf 'tag=%s\n' "$TAG"
    printf 'should_publish=%s\n' "$SHOULD_PUBLISH"
    printf 'artifact_name=%s\n' "$ARTIFACT_NAME"
    printf 'notes_artifact_name=%s\n' "$NOTES_ARTIFACT_NAME"
    printf 'has_previous_release=%s\n' "$HAS_PREVIOUS_RELEASE"
    printf 'previous_tag=%s\n' "$PREVIOUS_TAG"
    printf 'notes_previous_tag=%s\n' "$NOTES_PREVIOUS_TAG"
  } >> "$GITHUB_OUTPUT_PATH"
fi

if [ -n "$GITHUB_STEP_SUMMARY_PATH" ]; then
  SUMMARY_PARENT="$(dirname "$GITHUB_STEP_SUMMARY_PATH")"
  if [ -n "$SUMMARY_PARENT" ] && [ "$SUMMARY_PARENT" != "." ]; then
    mkdir -p "$SUMMARY_PARENT"
  fi
  {
    printf '## Release Notes Preview (`BeamScribe %s`)\n\n' "$TAG"
    printf -- '- **Version:** `%s` | **Tag:** `%s` | **Publish:** `%s` | **Delta Baseline:** `%s` | **Notes Start Tag:** `%s`\n\n' \
      "$VERSION" "$TAG" "$SHOULD_PUBLISH" "${PREVIOUS_TAG:-none}" "${NOTES_PREVIOUS_TAG:-none}"
    cat "$OUTPUT_PATH"
    printf '\n'
  } >> "$GITHUB_STEP_SUMMARY_PATH"
fi

echo "Generated release notes written to ${OUTPUT_PATH}."
