#!/usr/bin/env bash
# Nightly encrypted database backups. Installed at /opt/nexus/bin/backup.sh and run by
# /etc/cron.d/nexus-backup (see deploy/README.md).
#
# * pg_dump of each app database (custom format, compressed)
# * encrypted with 'age' to a PUBLIC key; the private key never lives on the server,
#   so someone who breaks into the server can't read old backups
# * 14 days kept locally; copied off the server if rclone is configured (strongly recommended)
set -euo pipefail

: "${BACKUP_AGE_RECIPIENT:=$(cat /opt/nexus/backups/age-recipient.txt)}"
dest=/opt/nexus/backups
stamp="$(date -u +%Y%m%dT%H%M%SZ)"

for db in ess shop; do
  out="$dest/$db-$stamp.dump.age"
  docker exec --user postgres nexus-postgres \
    pg_dump --username postgres --format=custom --compress=9 "$db" \
    | age --recipient "$BACKUP_AGE_RECIPIENT" --output "$out"
  chmod 600 "$out"
  echo "backup: $out ($(du -h "$out" | cut -f1))"
done

find "$dest" -name '*.dump.age' -mtime +14 -delete

# Off-site copy (configure once with 'rclone config' as root, remote name 'offsite').
if command -v rclone >/dev/null && rclone listremotes | grep -q '^offsite:'; then
  rclone copy "$dest" offsite:nexus-backups --include '*.dump.age' --max-age 25h
fi

logger -t nexus-backup "backups written for ess, shop"
