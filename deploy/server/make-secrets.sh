#!/usr/bin/env bash
# Generates every secret ON the server (nothing is typed, emailed or committed). Safe to re-run:
# existing files are kept, so running it again never rotates a password out from under a database.
#
#   sudo bash make-secrets.sh
#
# Each file holds one value. Containers receive them as Docker secrets (files under /run/secrets),
# so they never show up in environment variables, 'docker inspect' or process listings.
# Ownership matters: PostgreSQL reads as uid 70, the .NET apps as uid 1654 (the chiseled image's 'app').
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "run with sudo"; exit 1; }

S=/opt/nexus/secrets
install -d -m 700 "$S"

rand() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }

# new_secret <file> <owner-uid> <value>
new_secret() {
  local file="$S/$1"
  if [[ -e "$file" ]]; then echo "keep   $1"; return; fi
  umask 077
  printf '%s' "$3" > "$file"
  chown "$2:$2" "$file"
  chmod 400 "$file"
  echo "create $1"
}

# PostgreSQL superuser (only used by the init script and backups) and one role per app.
new_secret postgres_password 70 "$(rand 40)"
ESS_DB_PW=$( [[ -s $S/ess_db_password ]] && cat $S/ess_db_password || rand 40 )
SHOP_DB_PW=$( [[ -s $S/shop_db_password ]] && cat $S/shop_db_password || rand 40 )
new_secret ess_db_password 70 "$ESS_DB_PW"
new_secret shop_db_password 70 "$SHOP_DB_PW"

# ESS (employee self-service)
new_secret ess_ConnectionStrings__EssDb 1654 "Host=postgres;Database=ess;Username=ess;Password=$ESS_DB_PW;Maximum Pool Size=20"
new_secret ess_JwtSettings__SecretKey 1654 "$(rand 64)"
new_secret ess_Bootstrap__AdminPassword 1654 "$(rand 24)"

# Shop (EcommerceMiddleware)
new_secret shop_ConnectionStrings__DefaultConnection 1654 "Host=postgres;Database=shop;Username=shop;Password=$SHOP_DB_PW;Maximum Pool Size=20"
new_secret shop_JwtSettings__SecretKey 1654 "$(rand 64)"

cat <<EOF

Secrets are in $S (root-only directory).
The ESS admin (EMP000) first-login password is in ess_Bootstrap__AdminPassword:
  sudo cat $S/ess_Bootstrap__AdminPassword
Log in once, change it with POST /DataTransfer/ChangePassword, then empty that file:
  sudo truncate -s 0 $S/ess_Bootstrap__AdminPassword
(The app only uses it when the admin has no password yet. Keep the empty file: Compose expects it to exist.)
EOF
