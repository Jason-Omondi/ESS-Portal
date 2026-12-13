#!/usr/bin/env bash
# The ONLY thing the CI 'deploy' SSH key can run. Installed at /opt/nexus/bin/deploy.sh (root:root 0755).
# authorized_keys for the deploy user:
#   command="sudo /opt/nexus/bin/deploy.sh $SSH_ORIGINAL_COMMAND",restrict ssh-ed25519 AAAA... github-actions
#
# Usage (what CI sends):  <app> <image-tag>      e.g.  ess 3f2a9c1e...
# Pulls that image, restarts the app, waits for /health, and rolls back to the previous tag if it fails.
set -euo pipefail

app="${1:-}"; tag="${2:-}"

case "$app" in
  ess)  var=ESS_IMAGE_TAG ;;
  shop) var=SHOP_IMAGE_TAG ;;
  *) echo "unknown app '$app'" >&2; exit 2 ;;
esac
[[ "$tag" =~ ^[0-9a-f]{7,40}$ ]] || { echo "image tag must be a git commit sha" >&2; exit 2; }

dir="/opt/nexus/apps/$app"
state="$dir/.current-tag"
previous="$(cat "$state" 2>/dev/null || true)"

up() {
  env "$var=$1" docker compose -f "$dir/compose.yml" pull --quiet
  env "$var=$1" docker compose -f "$dir/compose.yml" up -d --remove-orphans
}

healthy() {
  # The app image has no shell, so probe it from the Caddy container over the internal network.
  for _ in $(seq 1 30); do
    if docker exec nexus-caddy wget -qO- --timeout=3 "http://$app:8080/health" 2>/dev/null | grep -q Healthy; then
      return 0
    fi
    sleep 2
  done
  return 1
}

echo "deploying $app:$tag (previous: ${previous:-none})"
up "$tag"
if healthy; then
  echo "$tag" > "$state"
  docker image prune -f --filter "until=168h" >/dev/null
  echo "OK: $app:$tag is healthy"
  logger -t nexus-deploy "deployed $app:$tag"
else
  echo "FAILED: $app:$tag did not become healthy" >&2
  logger -t nexus-deploy "FAILED $app:$tag, rolling back to ${previous:-nothing}"
  if [[ -n "$previous" ]]; then
    up "$previous"
    healthy && echo "rolled back to $app:$previous" >&2
  fi
  exit 1
fi
