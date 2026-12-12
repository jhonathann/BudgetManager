# Deployment

How the production server is set up and run (D23, D24, D26, D27). The steps are in order, from a new
Oracle VM to a running, backed-up app. Automatic deploys (#15, part 3) are added in their own PR.

```text
 phones/browsers ──HTTPS──► Caddy (80/443) ──► API (8080, not published) ──► PostgreSQL
                  network "public"   network "edge" (internal)      network "data" (internal)
```

- `/opt/budget/` holds copies of [`deploy/`](../deploy): `compose.yaml`, `Caddyfile` and `initdb/`. They
  change only when you copy them over (step 6a). A deploy changes nothing but the image that runs.
- `/etc/budget/` holds the secrets (`db.env`, `api.env`, `admin.env`): root-owned, mode 0600, never in git.
- `/usr/local/sbin/deploy-budget` deploys an image by digest. It's the only thing the `deploy` user (and
  GitHub) can run.
- Only Caddy can reach the internet. The API and PostgreSQL have no route out, and the API connects to the
  database with a role that can read and write rows but not change the schema (D26).

Never paste a secret into a chat, an issue or a commit. `docker compose config` and `docker inspect`
print the secrets; don't share their output. Values like `<this>` in commands are placeholders.

## 1. Before you start

- **The VM:** Oracle Cloud, home region Bogotá. Shape VM.Standard.A1.Flex (Arm), 2 OCPU and 12 GB, with
  Ubuntu 24.04. Note its public IP.
- **DNS:** in Cloudflare, an `A` record `budget` → the VM's public IP, **DNS only** (grey cloud, D26). No
  `AAAA` record (D26).
- **On your PC:** the SSH key you gave Oracle when creating the VM, and Git Bash (or PowerShell 7) for the
  commands in step 7.

## 2. Open the ports in Oracle's network

In the Oracle console, open the VM's subnet → **Security List** → **Add Ingress Rules**, source
`0.0.0.0/0`:

| Protocol | Port | Why |
| --- | --- | --- |
| TCP | 80 | Let's Encrypt certificate checks, and the redirect to HTTPS |
| TCP | 443 | The app |
| UDP | 443 | HTTP/3 (optional, faster on phones) |

Port 22 (SSH) is already open. Nothing else is needed: the API and the database are never published.
Don't edit the VM's own firewall (`iptables`, `netfilter-persistent`): Docker manages the rules for its
published ports, and reloading the saved rules would drop Docker's until it restarts.

## 3. First login, time zone and automatic updates

```sh
ssh ubuntu@<vm-ip>
sudo timedatectl set-timezone America/Bogota
echo '$nrconf{restart} = "a";' | sudo tee /etc/needrestart/conf.d/50-budget.conf > /dev/null
sudo apt update && sudo apt full-upgrade -y
sudo apt install -y unattended-upgrades
```

Security updates install themselves, restart the services they touch (including SSH), and reboot at 4 a.m.
when the kernel needs it. Step 5 adds Docker's own updates.

```sh
sudo tee /etc/apt/apt.conf.d/52budget-upgrades > /dev/null <<'EOF'
Unattended-Upgrade::Automatic-Reboot "true";
Unattended-Upgrade::Automatic-Reboot-Time "04:00";
EOF
sudo dpkg-reconfigure -f noninteractive unattended-upgrades
```

The containers come back on their own after a reboot (`restart: unless-stopped`).

## 4. Lock down SSH

Port 22 stays open to the internet, because deploys come over SSH (D26). So it accepts keys only, and
only two users. The `deploy` user can run nothing but the deploy script, whatever its key says:

```sh
sudo tee /etc/ssh/sshd_config.d/10-budget.conf > /dev/null <<'EOF'
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
AuthenticationMethods publickey
AllowUsers ubuntu deploy
MaxAuthTries 3

Match User deploy
    ForceCommand sudo /usr/local/sbin/deploy-budget
    DisableForwarding yes
    PermitTTY no
EOF
sudo sshd -t && sudo systemctl reload ssh
sudo sshd -T -C user=deploy,host=x,addr=203.0.113.1 | grep -Ei 'forcecommand|disableforwarding|permittty'
sudo sshd -T -C user=ubuntu,host=x,addr=203.0.113.1 | grep -i forcecommand   # → forcecommand none
```

**Keep this session open** and check from a second terminal that `ssh ubuntu@<vm-ip>` still works before
closing it.

## 5. Install Docker

From Docker's own repository (Ubuntu's package is older):

```sh
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
sudo apt update && sudo apt install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
```

Container logs are rotated, so they can't fill the disk:

```sh
sudo tee /etc/docker/daemon.json > /dev/null <<'EOF'
{
  "log-driver": "local",
  "log-opts": { "max-size": "10m", "max-file": "5" }
}
EOF
sudo systemctl restart docker && sudo docker run --rm hello-world
```

Docker's updates install themselves too: they include the parts that keep containers apart (`runc`,
`containerd`), whose security fixes matter most here (D26). When Docker updates, the containers restart
on the new version within seconds (at about 6 a.m.). `apt-cache policy docker-ce` shows the origin and
label used below:

```sh
sudo tee /etc/apt/apt.conf.d/53budget-docker-upgrades > /dev/null <<'EOF'
Unattended-Upgrade::Origins-Pattern { "origin=Docker,label=Docker CE"; };
EOF
sudo unattended-upgrade --dry-run --debug 2>&1 | grep -i "docker" | head -5
```

Don't add anyone to the `docker` group: it's the same as root (D26). Use `sudo docker`.

## 6a. The app's files

Copy the deploy files from the repository. Use a commit SHA, not `main`, so you know exactly what you
install. The same steps update them later, whenever `deploy/` changes (see "Everyday operations").

Download them to a temporary folder first, and read the deploy script before installing it: it runs as
root.

```sh
sha=<commit sha from GitHub>
base=https://raw.githubusercontent.com/jhonathann/BudgetManager/$sha/deploy
tmp=$(mktemp -d)
for f in compose.yaml Caddyfile deploy-budget backup-budget initdb/10-roles.sh systemd/budget-backup.service \
  systemd/budget-backup.timer systemd/budget-backup-check.service systemd/budget-backup-check.timer; do
  curl -fsSLo "$tmp/${f##*/}" "$base/$f"
done
less "$tmp/deploy-budget"
```

Then install them, holding the deploy lock so no deploy runs meanwhile. `cp` keeps the Caddyfile the same
file (Caddy's container follows it); `install` gives the script a new file (a running copy isn't touched).

```sh
sudo mkdir -p /opt/budget/initdb
sudo flock /run/deploy-budget.lock sh -c "
  cp '$tmp/compose.yaml' '$tmp/Caddyfile' /opt/budget/ &&
  install -m 0755 '$tmp/10-roles.sh' /opt/budget/initdb/10-roles.sh &&
  install -m 0755 '$tmp/deploy-budget' /usr/local/sbin/deploy-budget &&
  install -m 0755 '$tmp/backup-budget' /usr/local/sbin/backup-budget &&
  echo '$sha' > /opt/budget/deploy-files.sha"
```

Keep `$tmp` for step 9 (the backup units); remove it afterwards with `rm -r "$tmp"`.

`deploy-files.sha` records which commit the server's files come from; every deploy prints it. Compare it
with the latest change to `deploy/` on GitHub to see whether the server is behind.

## 6b. The secrets (once)

These commands generate the secrets on the server, so they never leave it. Run them **once**: generating
new ones later doesn't change the database's passwords and would break the app (see "Changing a secret").

```sh
sudo install -d -m 0700 /etc/budget
superuser=$(openssl rand -hex 24); owner=$(openssl rand -hex 24); app=$(openssl rand -hex 24)
pairing_key=$(openssl rand -base64 32)
for f in db api admin; do sudo install -m 0600 /dev/null /etc/budget/$f.env; done
sudo tee /etc/budget/db.env > /dev/null <<EOF
POSTGRES_PASSWORD=$superuser
BUDGET_OWNER_PASSWORD=$owner
BUDGET_APP_PASSWORD=$app
EOF
sudo tee /etc/budget/api.env > /dev/null <<EOF
ConnectionStrings__Budget=Host=db;Database=budget;Username=budget_app;Password=$app
Auth__PairingCodeKey=$pairing_key
Auth__AccessTokenKey=$(openssl rand -base64 32)
EOF
sudo tee /etc/budget/admin.env > /dev/null <<EOF
ConnectionStrings__Budget=Host=db;Database=budget;Username=budget_owner;Password=$owner
Auth__PairingCodeKey=$pairing_key
EOF
unset superuser owner app pairing_key
```

The database creates its two roles from these passwords on its first start (D26): `budget_owner` for the
admin tool (migrations and admin commands), `budget_app` for the API. The admin tool needs the same
pairing-code key as the API, or the codes it prints won't work.

## 7. The deploy user

GitHub will deploy as `deploy` (#15, part 3). That user can't log in or open a shell, and whatever it
sends, the server only runs `deploy-budget`, which accepts nothing but an image digest (D26).

On your PC (Git Bash), create a key just for deploys, outside the repository:

```sh
ssh-keygen -t ed25519 -f ~/.ssh/budget-deploy -C "budget deploys from GitHub" -N ""
```

`budget-deploy.pub` goes on the server. `budget-deploy`, the private key, goes into GitHub in part 3; never
commit it, and delete it from your PC afterwards. (In Windows PowerShell 5.1, write `-N '""'`.)

On the server:

```sh
sudo adduser --disabled-password --gecos "" deploy
sudo install -d -m 0700 -o deploy -g deploy /home/deploy/.ssh
echo 'restrict,command="sudo /usr/local/sbin/deploy-budget" <contents of budget-deploy.pub>' \
  | sudo tee /home/deploy/.ssh/authorized_keys > /dev/null
sudo chown deploy:deploy /home/deploy/.ssh/authorized_keys && sudo chmod 0600 /home/deploy/.ssh/authorized_keys

sudo tee /etc/sudoers.d/deploy-budget > /dev/null <<'EOF'
Defaults!/usr/local/sbin/deploy-budget env_keep += "SSH_ORIGINAL_COMMAND"
deploy ALL=(root) NOPASSWD: /usr/local/sbin/deploy-budget
EOF
sudo chmod 0440 /etc/sudoers.d/deploy-budget && sudo visudo -c
```

Check from your PC: it must refuse anything but a digest.

```sh
ssh -i ~/.ssh/budget-deploy deploy@<vm-ip> 'ls /'   # → Usage: deploy-budget sha256:<64 hex digits>
```

## 8. First deploy and the first admin

Deploys come from GitHub once part 3 is in place: every merge to `main` publishes the image
(`ghcr.io/jhonathann/budgetmanager`, a public package, D26) and runs `deploy-budget` with its digest. No
image is published before that. Once one is, you can also deploy a specific one by hand:

```sh
sudo deploy-budget sha256:<digest>
```

It pulls the image, runs the migrations, starts everything and checks that the API answers through Caddy
and reaches the database. The first deploy also gets the HTTPS certificate, which takes a few seconds. If
the pull or the migrations fail, nothing running is replaced. If the new version fails after replacing the
old one, the output says how to roll back.

Then create the first admin and pair your phone (D15). The command prints a pairing code valid for
10 minutes:

```sh
cd /opt/budget
sudo docker compose run --rm admin bootstrap-admin "<your name>"
```

`add-member "<name>"` and `pair-device "<name>"` work the same way.

## 9. Backups

Every night at 3 a.m., and before every deploy's migrations, `backup-budget` stores an encrypted copy of
the database with restic (D27). restic is a backup program: it encrypts with a password only you hold,
stores only what changed since the last backup, and keeps each backup as a dated snapshot you can restore.
Each snapshot is tagged with the app version that was running.

**Where the backups go.** D27's destination is Backblaze B2, off the server. Until that account exists
(#48), use a repository on the VM's own disk: it protects against mistakes (a bad migration, deleted data)
but not against losing the VM, so don't put the family's real data in before B2 is set up.

Install restic from its official release (Ubuntu's package is too old), checking its published checksum:

```sh
v=0.20.0
curl -fsSLo /tmp/restic.bz2 "https://github.com/restic/restic/releases/download/v$v/restic_${v}_linux_arm64.bz2"
curl -fsSL "https://github.com/restic/restic/releases/download/v$v/SHA256SUMS" | grep linux_arm64.bz2 \
  | sed 's|restic_.*|/tmp/restic.bz2|' | sha256sum -c -
bunzip2 -c /tmp/restic.bz2 | sudo install -m 0755 /dev/stdin /usr/local/bin/restic && rm /tmp/restic.bz2
restic version
```

The repository's password, generated on the server. **Copy it into your password manager now**: without
it, no backup can ever be read, by anyone.

```sh
sudo install -m 0600 /dev/null /etc/budget/restic-password
openssl rand -base64 32 | sudo tee /etc/budget/restic-password > /dev/null
sudo cat /etc/budget/restic-password   # → into your password manager, then clear the screen
```

Point restic at the repository and create it. For now, the local folder:

```sh
sudo install -d -m 0700 /var/backups/budget-restic
sudo install -m 0600 /dev/null /etc/budget/backup.env
sudo tee /etc/budget/backup.env > /dev/null <<'EOF'
RESTIC_REPOSITORY=/var/backups/budget-restic
RESTIC_PASSWORD_FILE=/etc/budget/restic-password
EOF
sudo sh -c 'set -a; . /etc/budget/backup.env; restic init'
```

**Later, with Backblaze B2 (#48)**, replace those two lines of `backup.env` and run `restic init` again:

- In Backblaze: a private bucket; **Lifecycle Settings → keep prior versions for 30 days**; a daily
  spending cap of $0 under **Caps & Alerts**.
- An application key for that bucket only, **without delete rights** (`listBuckets`, `listFiles`,
  `readFiles`, `writeFiles`): a compromised server can't destroy the backups; what it "deletes" stays
  recoverable for 30 days (D27). A second key with delete rights is for pruning from your PC only.
- `backup.env`: `RESTIC_REPOSITORY=s3:https://<the bucket's S3 endpoint>/<bucket>/budget`,
  `AWS_ACCESS_KEY_ID=<keyID>`, `AWS_SECRET_ACCESS_KEY=<applicationKey>`, and the same password file.

Install the script and the timers:

```sh
sudo install -m 0755 "$tmp/backup-budget" /usr/local/sbin/backup-budget   # downloaded in step 6a
for u in budget-backup.service budget-backup.timer budget-backup-check.service budget-backup-check.timer; do
  sudo install -m 0644 "$tmp/$u" /etc/systemd/system/$u
done
sudo systemctl daemon-reload
sudo systemctl enable --now budget-backup.timer budget-backup-check.timer
systemctl list-timers 'budget-*'
```

After the first deploy, take a backup by hand and look at it:

```sh
sudo systemctl start budget-backup.service && journalctl -t backup-budget -n 5
sudo sh -c 'set -a; . /etc/budget/backup.env; restic snapshots'
```

Until `backup.env` exists, deploys still work but print a warning that they ran without a backup.

## Restore

The same steps work on this server (to undo a bad migration or lost data) and on a new one (after losing
the VM: do steps 1 to 7 and 9 first, with the same restic password).

```sh
cd /opt/budget
sudo sh -c 'set -a; . /etc/budget/backup.env; restic snapshots'      # pick one; note its image-<hex> tag
snapshot=<snapshot id>; digest=sha256:<hex from that tag>

sudo flock /run/deploy-budget.lock sh -c "
  set -e
  echo BUDGET_IMAGE_DIGEST=$digest > .env
  docker compose stop api 2> /dev/null || true
  docker compose up -d --wait db
  set -a; . /etc/budget/backup.env; set +a
  restic dump $snapshot budget.sql \
    | docker compose exec -T db psql --quiet -U postgres -d budget --single-transaction --set ON_ERROR_STOP=1"
sudo deploy-budget $digest
```

The dump replaces everything in the database (it drops and recreates each table), and runs as one
transaction: if anything fails, nothing changes. Deploying the snapshot's own image keeps the code and the
schema in step. To move forward again, deploy the newer version afterwards: its migrations run as usual.

## Pruning old backups (from your PC)

The server's key can't delete, so old snapshots are removed from your PC every few months, with the
delete-capable key (D27): keep 7 daily, 4 weekly and 12 monthly snapshots.

```sh
winget install restic.restic          # once
# In Git Bash, with RESTIC_REPOSITORY, the delete-capable key and RESTIC_PASSWORD set for this shell only:
restic forget --host budget --keep-daily 7 --keep-weekly 4 --keep-monthly 12 --prune
```

What it deletes stays in B2 as hidden versions for 30 days (the lifecycle rule), then goes for good.

## Everyday operations

All from `/opt/budget`:

| Task | Command |
| --- | --- |
| What's running | `sudo docker compose ps` |
| Logs | `sudo docker compose logs --tail 100 -f api` (or `caddy`, `db`) |
| Deploy history | `journalctl -t deploy-budget` |
| Backup history | `journalctl -t backup-budget` and `systemctl list-timers 'budget-*'` |
| Roll back | `sudo deploy-budget $(sudo sed -n 's/^BUDGET_IMAGE_DIGEST=//p' .env.rollback)` |
| Restart everything | `sudo docker compose restart` |
| New `deploy/` files | Step 6a with the new SHA, then `sudo deploy-budget $(sudo sed -n 's/^BUDGET_IMAGE_DIGEST=//p' .env)` and `sudo docker compose exec -w /etc/caddy caddy caddy reload` |

`.env.rollback` always holds the version to go back to: the one before the last good deploy, or, if the
last deploy failed after replacing the running version, the one that was running. A rollback is an
ordinary deploy. If the newer version changed the database, it stops at the migrations (exit code 4, see
Troubleshooting) and the newer version keeps running: fix forward, or restore the backup the deploy took
before migrating (see Restore).

### Changing a secret

- **`Auth__AccessTokenKey`** (in `api.env`): everyone is signed out for up to 15 minutes, then signs in
  again on their own.
- **`Auth__PairingCodeKey`** (in both `api.env` and `admin.env`, the same value): unused pairing codes
  stop working.
- **A database password:** the database keeps its passwords; the env files only tell it the first time.
  Change it in the database first, then in the files. For the API's role:

  ```sh
  sudo docker compose exec db psql -U postgres -d postgres  # then type: \password budget_app
  sudoedit /etc/budget/api.env /etc/budget/db.env            # the new password in both
  ```

  Same for `budget_owner` (`admin.env` and `db.env`). Connect to the `postgres` database, as above, and
  never run other SQL as the superuser inside `budget`: its owner could have planted functions there.

After editing `api.env`, apply it (holding the deploy lock):
`sudo flock /run/deploy-budget.lock docker compose up -d --force-recreate api`.

## Troubleshooting

- **The site doesn't load.** Check the DNS record (`nslookup budget.jhonathann.com`), the Security List
  (step 2) and `sudo docker compose logs caddy`. Caddy logs why a certificate failed, usually DNS not
  pointing here yet, or port 80 closed.
- **`deploy-budget` stops at migrate.** Its output shows the one-line reason, and the running version
  keeps serving.
  - **Exit code 3:** a database problem. Is `db` healthy (`sudo docker compose ps`)? Do the passwords in
    `admin.env` and `db.env` match? On a new server, do the roles exist (next item)?
  - **Exit code 4:** the database is ahead of the image being deployed, typically after a rollback past a
    migration. Deploy that newer version (or a newer one) instead.
- **The roles are missing** (`sudo docker compose exec db psql -U postgres -d postgres -c '\du'` lists
  neither `budget_owner` nor `budget_app`): the database's first start failed during setup, for example a
  password missing from `db.env`, and a restart doesn't retry it. **Only on a new server with no data:** fix
  `db.env`, then `sudo docker compose down -v` (this deletes the database) and deploy again.
- **The health check fails after a deploy.** The new version is running but unhealthy; the output prints
  the rollback command. `sudo docker compose logs api` shows why. If `/health` works but the deploy still
  failed, the API can't reach the database: check `budget_app`'s password in `api.env` and `db.env`.
- **The API refuses to start** with a message about `ReverseProxy:Network`, a key or the connection string:
  `compose.yaml` or `/etc/budget/api.env` is incomplete. The message names the setting.
