#!/usr/bin/env bash
# GitHub-runner helper: send the EC2-side staging deploy/rollback script via SSM.
set -euo pipefail

: "${INSTANCE_ID:?INSTANCE_ID is required}"
: "${APP_NAME:?APP_NAME is required}"
: "${AWS_REGION:?AWS_REGION is required}"
: "${DEPLOY_MODE:?DEPLOY_MODE is required}"

case "$DEPLOY_MODE" in
  deploy|rollback) ;;
  *) echo "::error::DEPLOY_MODE must be deploy or rollback." >&2; exit 2 ;;
esac

DEPLOY_IMAGE="${DEPLOY_IMAGE:-}"
DEPLOY_TAG="${DEPLOY_TAG:-$DEPLOY_MODE}"
COMMIT_SHA="${COMMIT_SHA:-unknown}"
ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Staging}"
BLUE_PORT="${BLUE_PORT:-5013}"
GREEN_PORT="${GREEN_PORT:-5014}"
SSM_COMMENT="${SSM_COMMENT:-${DEPLOY_MODE} ${APP_NAME} ${DEPLOY_TAG}}"

if [[ "$DEPLOY_MODE" == deploy && "$DEPLOY_IMAGE" != *@sha256:* ]]; then
  echo "::error::DEPLOY_IMAGE must be an immutable sha256 digest for deploy mode." >&2
  exit 2
fi

command -v aws >/dev/null 2>&1 || { echo "::error::AWS CLI is required." >&2; exit 127; }
command -v jq >/dev/null 2>&1 || { echo "::error::jq is required." >&2; exit 127; }
test -f .github/scripts/staging-deploy.sh || {
  echo "::error::EC2 staging deployment script is missing." >&2
  exit 1
}

script_b64="$(gzip -9 -c .github/scripts/staging-deploy.sh | base64 -w0)"
remote_command="$(jq -nr \
  --arg payload "$script_b64" \
  --arg image "$DEPLOY_IMAGE" \
  --arg app "$APP_NAME" \
  --arg mode "$DEPLOY_MODE" \
  --arg region "$AWS_REGION" \
  --arg commit "$COMMIT_SHA" \
  --arg environment "$ASPNETCORE_ENVIRONMENT" \
  --arg blue "$BLUE_PORT" \
  --arg green "$GREEN_PORT" \
  '"printf %s " + ($payload|@sh) + " | base64 -d | gzip -d | APP_NAME=" + ($app|@sh) + " DEPLOY_MODE=" + ($mode|@sh) + " DEPLOY_IMAGE=" + ($image|@sh) + " AWS_REGION=" + ($region|@sh) + " COMMIT_SHA=" + ($commit|@sh) + " ASPNETCORE_ENVIRONMENT=" + ($environment|@sh) + " BLUE_PORT=" + ($blue|@sh) + " GREEN_PORT=" + ($green|@sh) + " bash"')"
parameters="$(jq -n --arg command "$remote_command" '{commands: [$command]}')"

command_id="$(aws ssm send-command \
  --instance-ids "$INSTANCE_ID" \
  --document-name AWS-RunShellScript \
  --comment "$SSM_COMMENT" \
  --timeout-seconds 900 \
  --parameters "$parameters" \
  --query Command.CommandId \
  --output text)"
echo "SSM command: ${command_id}"

status=Pending
for _ in $(seq 1 180); do
  status="$(aws ssm get-command-invocation \
    --command-id "$command_id" \
    --instance-id "$INSTANCE_ID" \
    --query Status \
    --output text 2>/dev/null || echo Pending)"
  case "$status" in
    Pending|InProgress|Delayed) sleep 5 ;;
    *) break ;;
  esac
done

aws ssm get-command-invocation \
  --command-id "$command_id" \
  --instance-id "$INSTANCE_ID" \
  --query '[StandardOutputContent, StandardErrorContent]' \
  --output text || true

if [[ "$status" != Success ]]; then
  echo "::error::SSM ${DEPLOY_MODE} command ended with status ${status}." >&2
  exit 1
fi

echo "SSM ${DEPLOY_MODE} command completed successfully."
