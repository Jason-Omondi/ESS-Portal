# Deploying to one small VPS

ESS Portal and the shop API (EcommerceMiddleware) share one $10–15 Ubuntu 24.04 server
(2 vCPU, 2–4 GB RAM). This folder holds the server setup and the shared platform. The shop repo ships
only its own app stack, in its `deploy/shop/` folder.

```
Internet ──443──► Caddy (TLS, HTTP/3, security headers) ──nexus-edge──► ess:8080, shop:8080
                                                                          │
                                         nexus-data (internal, no internet) ▼
                                                                   PostgreSQL 18 (ess, shop databases)
```

| Piece | Memory limit |
|---|---|
| Caddy | 128 MB |
| PostgreSQL | 512 MB |
| ESS | 384 MB |
| Shop | 384 MB |
| OS + Docker | ~400 MB (plus 2 GB swap as a safety net) |

## What protects what

| Threat | Control |
|---|---|
| Password guessing on SSH | Key-only SSH, no root login, `ufw limit`, fail2ban |
| A stolen CI key | It can only run `deploy.sh <app> <sha>` (SSH forced command), never a shell |
| Exposed database | No published port, internal Docker network, one SCRAM role per app |
| Leaked secrets | Generated on the server, root-only files, mounted as Docker secrets (not env vars) |
| Container breakout | Non-root chiseled images (no shell), read-only root FS, all capabilities dropped, `no-new-privileges` |
| Unpatched OS / images | Unattended upgrades, Dependabot (NuGet, Actions, Docker), Trivy gate in CI |
| Tampered images | Images built only by CI, with signed build provenance (`gh attestation verify`) |
| Bad deploy | Health-checked deploy with automatic rollback; deploys need the code owner's approval |
| Data loss | Nightly `pg_dump`, encrypted with `age` to a key that is **not** on the server, copied off-site |

## 1. Server (once)

1. Create the VPS with your SSH key, and point both DNS A records (ESS and shop) at its IP.
2. Copy this repo's `deploy/` folder to the server, then run as root:
   ```bash
   ADMIN_USER=jason ADMIN_SSH_KEY="$(cat ~/.ssh/id_ed25519.pub)" bash deploy/server/bootstrap.sh
   ```
3. Before closing that session, open a **new** one as your admin user to confirm key login works.

## 2. Platform (once)

```bash
sudo cp -r deploy/platform/* /opt/nexus/platform/
sudo cp deploy/platform/.env.example /opt/nexus/platform/.env && sudo nano /opt/nexus/platform/.env
sudo install -m 755 deploy/server/deploy.sh deploy/server/backup.sh /opt/nexus/bin/
sudo bash deploy/server/make-secrets.sh
sudo docker compose --env-file /opt/nexus/platform/.env -f /opt/nexus/platform/compose.yml up -d
```

## 3. Apps

```bash
# ESS
sudo install -d /opt/nexus/apps/ess
sudo cp deploy/ess/compose.yml /opt/nexus/apps/ess/
sudo cp deploy/ess/ess.caddy /opt/nexus/caddy/sites/
# Shop: copy deploy/shop/* from the EcommerceMiddleware repo the same way (shop.caddy into caddy/sites)

sudo docker restart nexus-caddy      # pick up the new site files
sudo /opt/nexus/bin/deploy.sh ess <commit-sha-on-main>
sudo /opt/nexus/bin/deploy.sh shop <commit-sha-on-main>
```

CI pushes images to `ghcr.io/jason-omondi/ess-portal` and `ghcr.io/jason-omondi/ecommerce-middleware`.
If the packages are private, log the server in once with a read-only token:
`echo <token with read:packages> | sudo docker login ghcr.io -u Jason-Omondi --password-stdin`.

**First ESS login:** the admin is `EMP000`. Its one-time password is in
`/opt/nexus/secrets/ess_Bootstrap__AdminPassword`. Log in, call `POST /DataTransfer/ChangePassword`, then
`sudo truncate -s 0 /opt/nexus/secrets/ess_Bootstrap__AdminPassword`.

## 4. Deploys from GitHub (optional, recommended)

1. On your laptop: `ssh-keygen -t ed25519 -f nexus-deploy -C github-actions -N ""`.
2. On the server, add this line to `/home/deploy/.ssh/authorized_keys`:
   ```
   command="sudo /opt/nexus/bin/deploy.sh $SSH_ORIGINAL_COMMAND",restrict ssh-ed25519 AAAA...(nexus-deploy.pub)
   ```
3. In each repo, under **Settings → Environments → production**, require yourself as reviewer and add these secrets:
   - `DEPLOY_HOST`: the server's IP or hostname
   - `DEPLOY_SSH_KEY`: the private key `nexus-deploy`
   - `DEPLOY_KNOWN_HOSTS`: the output of `ssh-keyscan -t ed25519 <host>`, checked against the server console
4. Run **Actions → Deploy → Run workflow** with the commit SHA. Approve, and the script deploys, health-checks, and rolls back on failure.

Optionally verify an image before deploying: `gh attestation verify oci://ghcr.io/jason-omondi/ess-portal:<sha> -R Jason-Omondi/ESS-Portal`.

## 5. Backups

On your laptop (keep the private key off the server, e.g. in your password manager):

```bash
age-keygen -o nexus-backup.key        # prints the public key "age1..."
```

On the server:

```bash
echo "age1...public key..." | sudo tee /opt/nexus/backups/age-recipient.txt
echo "15 2 * * * root /opt/nexus/bin/backup.sh >> /var/log/nexus-backup.log 2>&1" | sudo tee /etc/cron.d/nexus-backup
sudo apt-get install -y rclone && sudo rclone config     # add a remote named 'offsite' (B2, S3, Drive...)
```

To restore: `age -d -i nexus-backup.key ess-....dump.age | docker exec -i --user postgres nexus-postgres pg_restore -d ess --clean`.
Test a restore once a month. A backup you've never restored isn't a backup.

## Day-to-day

- Logs: `sudo docker logs --since 1h ess` (also `shop` and `nexus-caddy`)
- Status: `sudo docker ps`, `free -m`
- Rotate a secret: delete its file, re-run `make-secrets.sh`, then restart the app. For database passwords, also `ALTER ROLE ... PASSWORD`.
