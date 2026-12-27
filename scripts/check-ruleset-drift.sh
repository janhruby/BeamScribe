#!/usr/bin/env bash
set -euo pipefail

REPO="${GITHUB_REPOSITORY:-janhruby/BeamScribe}"
BRANCH="main"
DEFAULT_RULESET_ID="30589878"
RULESET_ID="$DEFAULT_RULESET_ID"
RULESET_FILE=".github/rulesets/main.json"
WORKFLOW_FILES=".github/workflows/ci.yml,.github/workflows/format.yml"
LIVE_RULES_FILE=""

usage() {
  cat <<EOF
Usage: ./scripts/check-ruleset-drift.sh [options]

Compares live effective GitHub branch rules for ruleset Main against the
checked-in ruleset payload and validates required workflow guardrails.

Options:
  --repo <owner/repo>        GitHub repository (default: \$GITHUB_REPOSITORY or janhruby/BeamScribe)
  --branch <branch>          Target branch name (default: main)
  --ruleset-id <id>          Numeric GitHub ruleset ID (default: ${DEFAULT_RULESET_ID})
  --ruleset-file <path>      Checked-in ruleset JSON path (default: .github/rulesets/main.json)
  --workflows <csv>          Comma-separated workflow files to validate
                             (default: .github/workflows/ci.yml,.github/workflows/format.yml)
  --live-rules-file <path>   Read live branch rules JSON from a local file instead of the GitHub API
  -h, --help                 Show this help message
EOF
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --repo)
      REPO="$2"
      shift 2
      ;;
    --branch)
      BRANCH="$2"
      shift 2
      ;;
    --ruleset-id)
      RULESET_ID="$2"
      shift 2
      ;;
    --ruleset-file)
      RULESET_FILE="$2"
      shift 2
      ;;
    --workflows)
      WORKFLOW_FILES="$2"
      shift 2
      ;;
    --live-rules-file)
      LIVE_RULES_FILE="$2"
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

for cmd in jq ruby diff; do
  if ! command -v "$cmd" >/dev/null 2>&1; then
    echo "Error: required command '$cmd' not found in PATH." >&2
    exit 1
  fi
done

if [ -z "$LIVE_RULES_FILE" ] && ! command -v curl >/dev/null 2>&1; then
  echo "Error: required command 'curl' not found in PATH." >&2
  exit 1
fi

if ! [[ "$RULESET_ID" =~ ^[0-9]+$ ]]; then
  echo "Error: --ruleset-id must be numeric, got '$RULESET_ID'." >&2
  exit 2
fi

if [ ! -f "$RULESET_FILE" ]; then
  echo "Error: ruleset file '$RULESET_FILE' not found." >&2
  exit 1
fi

TMP_DIR=$(mktemp -d)
trap 'rm -rf "$TMP_DIR"' EXIT

LIVE_RAW="$TMP_DIR/live_raw.json"
EXPECTED_NORM="$TMP_DIR/expected_rules.json"
LIVE_NORM="$TMP_DIR/live_rules.json"
RULES_DIFF="$TMP_DIR/rules.diff"
WORKFLOW_ERRORS="$TMP_DIR/workflow_errors.txt"
: > "$WORKFLOW_ERRORS"

# 1. Fetch live effective rules for the target branch
if [ -n "$LIVE_RULES_FILE" ]; then
  if [ ! -f "$LIVE_RULES_FILE" ]; then
    echo "Error: live rules file '$LIVE_RULES_FILE' not found." >&2
    exit 1
  fi
  cp "$LIVE_RULES_FILE" "$LIVE_RAW"
else
  API_URL="https://api.github.com/repos/${REPO}/rules/branches/${BRANCH}"
  TOKEN="${GITHUB_TOKEN:-${GH_TOKEN:-}}"
  CURL_ARGS=(
    -sS
    -H "Accept: application/vnd.github+json"
    -H "X-GitHub-Api-Version: 2022-11-28"
    -w $'\n%{http_code}'
  )
  if [ -n "$TOKEN" ]; then
    CURL_ARGS+=(-H "Authorization: Bearer ${TOKEN}")
  fi

  HTTP_RESPONSE=$(curl "${CURL_ARGS[@]}" "$API_URL")
  HTTP_CODE=$(printf '%s' "$HTTP_RESPONSE" | tail -n 1)
  HTTP_BODY=$(printf '%s' "$HTTP_RESPONSE" | sed '$d')

  if [ "$HTTP_CODE" -lt 200 ] || [ "$HTTP_CODE" -ge 300 ]; then
    echo "Error: GET ${API_URL} failed with HTTP ${HTTP_CODE}." >&2
    printf '%s\n' "$HTTP_BODY" >&2
    exit 1
  fi

  printf '%s\n' "$HTTP_BODY" > "$LIVE_RAW"
fi

if ! jq -e 'type == "array"' "$LIVE_RAW" >/dev/null 2>&1; then
  echo "Error: expected JSON array from branch rules endpoint, got:" >&2
  cat "$LIVE_RAW" >&2
  exit 1
fi

# 2. Normalize both expected (.rules from ruleset file) and live rules (filtered by ruleset_id)
NORMALIZE_JQ='
  def normalize_rule:
    del(.ruleset_id, .ruleset_source, .ruleset_source_type)
    | if .parameters == null then del(.parameters) else . end
    | if (.parameters | type) == "object" then
        .parameters |= (
          if (.required_status_checks | type) == "array" then
            .required_status_checks |= sort_by(.context, (.integration_id // 0))
          else . end
          | if (.allowed_merge_methods | type) == "array" then
            .allowed_merge_methods |= sort
          else . end
          | if (.required_reviewers | type) == "array" then
            .required_reviewers |= sort_by(tojson)
          else . end
        )
      else . end;
  map(normalize_rule) | sort_by(.type, tojson)
'

jq -S --argjson id "$RULESET_ID" \
  "[.[] | select(.ruleset_id == \$id)] | ${NORMALIZE_JQ}" \
  "$LIVE_RAW" > "$LIVE_NORM"

jq -S \
  "(.rules // []) | ${NORMALIZE_JQ}" \
  "$RULESET_FILE" > "$EXPECTED_NORM"

LIVE_RULE_COUNT=$(jq 'length' "$LIVE_NORM")
EXPECTED_RULE_COUNT=$(jq 'length' "$EXPECTED_NORM")

RULESET_DRIFT=0
if ! diff -u \
  --label "expected (${RULESET_FILE})" \
  --label "live (ruleset ${RULESET_ID} on ${BRANCH})" \
  "$EXPECTED_NORM" "$LIVE_NORM" > "$RULES_DIFF"; then
  RULESET_DRIFT=1
fi

# 3. Verify workflow job display names and absence of paths/paths-ignore filters
WORKFLOW_DRIFT=0
if ! ruby -ryaml -rjson -e '
  ruleset_path = ARGV[0]
  branch = ARGV[1]
  workflow_paths = ARGV[2].split(",").map(&:strip).reject(&:empty?)

  ruleset = JSON.parse(File.read(ruleset_path))
  status_rules = (ruleset["rules"] || []).select { |r| r["type"] == "required_status_checks" }
  expected_checks = status_rules.flat_map { |r| (r.dig("parameters", "required_status_checks") || []).map { |c| c["context"] } }

  errors = []
  if expected_checks.empty?
    errors << "No required_status_checks contexts found in #{ruleset_path}."
  end

  defined_job_names = {}

  workflow_paths.each do |wf_path|
    unless File.file?(wf_path)
      errors << "Required workflow file #{wf_path} does not exist."
      next
    end

    doc = YAML.load_file(wf_path)
    unless doc.is_a?(Hash)
      errors << "Workflow #{wf_path} did not parse as a YAML mapping."
      next
    end

    # YAML 1.1 parsers (including Ruby Psych) parse unquoted `on:` as boolean true.
    triggers = doc.key?("on") ? doc["on"] : doc[true]
    if triggers.nil?
      errors << "Workflow #{wf_path} is missing an `on:` trigger definition."
    elsif triggers.is_a?(String)
      if triggers != "pull_request"
        errors << "Workflow #{wf_path} does not trigger on `pull_request`."
      end
    elsif triggers.is_a?(Array)
      unless triggers.include?("pull_request")
        errors << "Workflow #{wf_path} does not trigger on `pull_request`."
      end
    elsif triggers.is_a?(Hash)
      unless triggers.key?("pull_request")
        errors << "Workflow #{wf_path} does not trigger on `pull_request`."
      end

      triggers.each do |event_name, event_cfg|
        next unless event_cfg.is_a?(Hash)
        if event_cfg.key?("paths")
          errors << "Workflow #{wf_path} defines forbidden `paths` filter on `#{event_name}` trigger."
        end
        if event_cfg.key?("paths-ignore")
          errors << "Workflow #{wf_path} defines forbidden `paths-ignore` filter on `#{event_name}` trigger."
        end
        if event_name.to_s == "pull_request"
          if event_cfg["branches"].is_a?(Array) && !event_cfg["branches"].include?(branch)
            errors << "Workflow #{wf_path} `pull_request.branches` does not include `#{branch}`."
          end
          if event_cfg["branches-ignore"].is_a?(Array) && event_cfg["branches-ignore"].include?(branch)
            errors << "Workflow #{wf_path} `pull_request.branches-ignore` excludes `#{branch}`."
          end
        end
      end
    else
      errors << "Workflow #{wf_path} has unsupported `on:` trigger structure."
    end

    jobs = doc["jobs"]
    unless jobs.is_a?(Hash) && !jobs.empty?
      errors << "Workflow #{wf_path} defines no jobs."
      next
    end

    jobs.each do |job_id, job_cfg|
      next unless job_cfg.is_a?(Hash)
      display_name = job_cfg["name"]
      next if display_name.nil? || display_name.to_s.strip.empty?
      if defined_job_names.key?(display_name)
        errors << "Duplicate job display name `#{display_name}` found in #{defined_job_names[display_name]} and #{wf_path}."
      else
        defined_job_names[display_name] = wf_path
      end
    end
  end

  expected_checks.each do |context|
    unless defined_job_names.key?(context)
      errors << "Required status check `#{context}` from #{ruleset_path} is not defined as a job `name:` in #{workflow_paths.join(" or ")}."
    end
  end

  unless errors.empty?
    errors.each { |e| puts e }
    exit 1
  end
' "$RULESET_FILE" "$BRANCH" "$WORKFLOW_FILES" > "$WORKFLOW_ERRORS"; then
  WORKFLOW_DRIFT=1
fi

ADMIN_APPLY_CMD=$(cat <<EOF
gh api --method PUT \\
  -H "Accept: application/vnd.github+json" \\
  -H "X-GitHub-Api-Version: 2022-11-28" \\
  repos/${REPO}/rulesets/${RULESET_ID} \\
  --input ${RULESET_FILE}
EOF
)

write_summary() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    cat >> "$GITHUB_STEP_SUMMARY"
  fi
}

if [ "$RULESET_DRIFT" -eq 0 ] && [ "$WORKFLOW_DRIFT" -eq 0 ]; then
  CHECK_LIST=$(jq -r '.rules[] | select(.type == "required_status_checks") | .parameters.required_status_checks[] | "- `\(.context)` (integration_id: `\(.integration_id)`)"' "$RULESET_FILE")

  echo "Ruleset drift check passed."
  echo "  Repository: ${REPO}"
  echo "  Branch:     ${BRANCH}"
  echo "  Ruleset ID: ${RULESET_ID} (${LIVE_RULE_COUNT} rules match ${RULESET_FILE})"
  echo "  Workflows:  ${WORKFLOW_FILES} (job display names match; no paths/paths-ignore filters)"

  write_summary <<EOF
## Ruleset Drift Check Passed

Live effective rules on \`${BRANCH}\` for ruleset \`${RULESET_ID}\` match \`${RULESET_FILE}\` (${LIVE_RULE_COUNT} rules), and required status check workflows (\`${WORKFLOW_FILES}\`) match with no \`paths\` or \`paths-ignore\` filters.

### Verified Required Status Checks
${CHECK_LIST}
EOF
  exit 0
fi

# Report failures clearly to stdout/stderr, annotations, and GitHub Step Summary
echo "ERROR: Ruleset drift or workflow guardrail violation detected!" >&2
echo "" >&2

if [ "$RULESET_DRIFT" -ne 0 ]; then
  echo "=== Ruleset Drift (expected ${EXPECTED_RULE_COUNT} rules in ${RULESET_FILE}, found ${LIVE_RULE_COUNT} live rules for ruleset ${RULESET_ID} on ${BRANCH}) ===" >&2
  cat "$RULES_DIFF" >&2
  echo "" >&2
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::error file=${RULESET_FILE},title=Ruleset Drift Detected::Live ruleset ${RULESET_ID} on ${BRANCH} differs from ${RULESET_FILE}. See job summary for unified diff and admin apply command."
  fi
fi

if [ "$WORKFLOW_DRIFT" -ne 0 ]; then
  echo "=== Workflow Guardrail Violations ===" >&2
  while IFS= read -r line; do
    echo "- ${line}" >&2
    if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
      echo "::error title=Workflow Guardrail Violation::${line}"
    fi
  done < "$WORKFLOW_ERRORS"
  echo "" >&2
fi

echo "To apply ${RULESET_FILE} to live ruleset ${RULESET_ID} (requires repository admin permissions):" >&2
echo "" >&2
printf '%s\n' "$ADMIN_APPLY_CMD" >&2

{
  echo "## Ruleset Drift Check Failed"
  echo ""
  if [ "$RULESET_DRIFT" -ne 0 ]; then
    echo "### Live Ruleset Drift"
    echo ""
    echo "Live effective rules on \`${BRANCH}\` for ruleset \`${RULESET_ID}\` (${LIVE_RULE_COUNT} rule(s)) do not match \`${RULESET_FILE}\` (${EXPECTED_RULE_COUNT} rule(s))."
    echo ""
    if [ "$LIVE_RULE_COUNT" -eq 0 ]; then
      echo "> **Note:** No active rules were returned for ruleset \`${RULESET_ID}\` on \`${BRANCH}\`. The ruleset may be disabled, retargeted, or deleted."
      echo ""
    fi
    echo '```diff'
    cat "$RULES_DIFF"
    echo '```'
    echo ""
  fi

  if [ "$WORKFLOW_DRIFT" -ne 0 ]; then
    echo "### Workflow Guardrail Violations"
    echo ""
    while IFS= read -r line; do
      echo "- ${line}"
    done < "$WORKFLOW_ERRORS"
    echo ""
  fi

  echo "### How to Reconcile (Repository Admin)"
  echo ""
  echo "Apply \`${RULESET_FILE}\` to live ruleset \`${RULESET_ID}\` using a repository administrator account (from \`AGENTS.md\`):"
  echo ""
  echo '```sh'
  printf '%s\n' "$ADMIN_APPLY_CMD"
  echo '```'
} | write_summary

exit 1
