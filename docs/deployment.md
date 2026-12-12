# Deployment

How the production server is set up and run (D23, D24, D26, D27). The steps are in order, from a new
Oracle VM to a running, backed-up app that deploys itself on every merge to `main`.

```text
 phones/browsers ──HTTPS──► Caddy (80/443) ──► API (8080, not published) ──► PostgreSQL
                  network "public"   network "edge" (internal)      network "data" (internal)
```

- `/opt/budget/` holds copies of [`deploy/`](../deploy): `compose.yaml`, `Caddyfile` and `initdb/`. They
  change only when you copy them over (step 6a). A deploy changes nothing but the image that runs.
- `/etc/budget/` holds the secrets (`db.env`, `api.env`, `admin.env`): root-owned, mode 0600, never in git.
- `/usr/local/sbin/deploy-budget` deploys an image by digest. It's the only thing the `deploy` user (and
  GitHub) can run.
- Backups (step 9): `/usr/local/sbin/backup-budget` and `restore-budget`, systemd timers, restic, and
  `/etc/budget/backup.env` and `restic-password` (keep a copy of the password in your password manager:
  without it no backup can be read).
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

Download them to a temporary folder first, and read the scripts before installing them: they run as root.

```sh
sha=<commit sha from GitHub>
base=https://raw.githubusercontent.com/jhonathann/BudgetManager/$sha/deploy
tmp=$(mktemp -d)
for f in compose.yaml Caddyfile deploy-budget backup-budget restore-budget initdb/10-roles.sh \
  systemd/budget-backup.service systemd/budget-backup.timer \
  systemd/budget-backup-check.service systemd/budget-backup-check.timer; do
  curl -fsSLo "$tmp/${f##*/}" "$base/$f"
done
less "$tmp/deploy-budget" "$tmp/backup-budget" "$tmp/restore-budget"
```

Then install them, holding the deploy lock so no deploy or backup runs meanwhile. `cp` keeps the Caddyfile
the same file (Caddy's container follows it); `install` gives each script a new file (a running copy isn't
touched).

```sh
sudo mkdir -p /opt/budget/initdb
sudo flock /run/deploy-budget.lock sh -c "
  cp '$tmp/compose.yaml' '$tmp/Caddyfile' /opt/budget/ &&
  install -m 0755 '$tmp/10-roles.sh' /opt/budget/initdb/10-roles.sh &&
  install -m 0755 '$tmp/deploy-budget' '$tmp/backup-budget' '$tmp/restore-budget' /usr/local/sbin/ &&
  install -m 0644 '$tmp'/budget-backup*.service '$tmp'/budget-backup*.timer /etc/systemd/system/ &&
  systemctl daemon-reload &&
  echo '$sha' > /opt/budget/deploy-files.sha"
rm -r "$tmp"
```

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

GitHub will deploy as `deploy` (step 10). That user can't log in or open a shell, and whatever it
sends, the server only runs `deploy-budget`, which accepts nothing but an image digest (D26).

On your PC (Git Bash), create a key just for deploys, outside the repository:

```sh
ssh-keygen -t ed25519 -f ~/.ssh/budget-deploy -C "budget deploys from GitHub" -N ""
```

`budget-deploy.pub` goes on the server. `budget-deploy`, the private key, goes into GitHub in step 10; never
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

Every merge to `main` publishes the image (`ghcr.io/jhonathann/budgetmanager`) once CI passes; step 10
makes GitHub deploy it too. For this first deploy, by hand:

1. **Make the image public** (D26: the server pulls it without a login). On GitHub: your profile →
   **Packages** → `budgetmanager` → **Package settings** → **Change visibility** → **Public**. (A public
   package can't be made private again, which is fine: the code is public too.) While there, check under
   **Manage Actions access** that only `BudgetManager` can write to it.
2. **Find the digest** of the latest image: Actions → **Deploy** → the latest run → its summary says
   "Published `ghcr.io/jhonathann/budgetmanager@sha256:…`".
3. **Deploy it:**

   ```sh
   sudo deploy-budget sha256:<digest>
   ```

It pulls the image, runs the migrations, starts everything and checks that the API answers through Caddy
and reaches the database. The first deploy also gets the HTTPS certificate, which takes a few seconds. If
the pull or the migrations fail, nothing running is replaced. If the new version fails after replacing the
old one, the output says how to roll back. Don't interrupt a deploy that's running (Ctrl-C, or cancelling
it in GitHub): let it finish, then roll back if needed.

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
Each snapshot is tagged with the app version that was running. Once a version is deployed, **a deploy
stops if its backup fails**, including when backups aren't set up yet: do this step before the second
deploy.

**Where the backups go.** D27's destination is Backblaze B2, off the server. Until that account exists
(#48), use a repository on the VM's own disk: it protects against mistakes (a bad migration, deleted data)
but not against losing the VM, so don't put the family's real data in before B2 is set up.

Install restic from its official release (Ubuntu's package is too old). The checksum is pinned here, so the
install stops if the download isn't exactly the reviewed release:

```sh
v=0.20.0; sum=1188daded239bccb5952a01d2ad33e77a0d3dc34f9d9fc1e7fdda618d44938ef   # restic_0.20.0_linux_arm64.bz2
curl -fsSLo /tmp/restic.bz2 "https://github.com/restic/restic/releases/download/v$v/restic_${v}_linux_arm64.bz2" \
  && echo "$sum  /tmp/restic.bz2" | sha256sum -c - \
  && bunzip2 -c /tmp/restic.bz2 | sudo install -m 0755 /dev/stdin /usr/local/bin/restic \
  && rm /tmp/restic.bz2 && restic version
sudo install -d -m 0700 /var/cache/restic
```

Later, `sudo restic self-update` updates it (it checks the release's signature).

**The repository's password.** Without it, no backup can ever be read, by anyone.

- A new repository: generate it on the server, then **copy it into your password manager**:

  ```sh
  [ -e /etc/budget/restic-password ] || {
    sudo install -m 0600 /dev/null /etc/budget/restic-password
    openssl rand -base64 32 | sudo tee /etc/budget/restic-password > /dev/null
  }
  sudo cat /etc/budget/restic-password   # → into your password manager, then clear the screen
  ```

- A new server restoring an existing repository: put the saved password in with an editor, so it never
  touches the shell's history: `sudo install -m 0600 /dev/null /etc/budget/restic-password && sudoedit
  /etc/budget/restic-password`.

**Where the repository is.** For now, the local folder:

```sh
sudo install -d -m 0700 /var/backups/budget-restic
sudo install -m 0600 /dev/null /etc/budget/backup.env
sudo tee /etc/budget/backup.env > /dev/null <<'EOF'
RESTIC_REPOSITORY=/var/backups/budget-restic
RESTIC_PASSWORD_FILE=/etc/budget/restic-password
EOF
```

Later, with Backblaze B2 (#48), edit it with `sudoedit /etc/budget/backup.env` (never typed into the shell:
it would hold the key):

- In Backblaze: a private bucket; **Lifecycle Settings → keep prior versions for 30 days**; a daily
  spending cap of $0 under **Caps & Alerts**.
- An application key for that bucket only, **without delete rights** (`listBuckets`, `listFiles`,
  `readFiles`, `writeFiles`): a compromised server can't destroy the backups; what it "deletes" stays
  recoverable for 30 days (D27). Pruning uses a separate, temporary key (see Pruning).
- In `backup.env`: `RESTIC_REPOSITORY=s3:https://<the bucket's S3 endpoint>/<bucket>/budget`,
  `AWS_ACCESS_KEY_ID=<keyID>`, `AWS_SECRET_ACCESS_KEY=<applicationKey>`, and the same password line.

**Create the repository** (only for a new one, not when restoring an existing one), and turn on the
timers installed in step 6a:

```sh
sudo sh -c 'set -a; . /etc/budget/backup.env; RESTIC_CACHE_DIR=/var/cache/restic restic init'
sudo systemctl enable --now budget-backup.timer budget-backup-check.timer
systemctl list-timers 'budget-*'
```

After the first deploy, take a backup by hand and look at it:

```sh
sudo systemctl start budget-backup.service && journalctl -t backup-budget -n 20
sudo sh -c 'set -a; . /etc/budget/backup.env; RESTIC_CACHE_DIR=/var/cache/restic restic snapshots'
```

## 10. Automatic deploys from GitHub

Once this is set up, every merge to `main` deploys itself: after CI passes, the **Deploy** workflow
(`.github/workflows/deploy.yml`) builds the Arm image from that commit, publishes it, and runs
`deploy-budget <digest>` on the server over SSH. It only deploys the latest commit on `main` (re-running an
old CI run won't put an older version back), one deploy at a time.

**When a merge changed `deploy/`, it isn't deployed automatically:** the run publishes the image, warns,
and stops, because the server needs those files first. Copy them (step 6a), then Actions → **Deploy** →
**Run workflow** (see "Everyday operations").

On your PC (Git Bash, with `gh` signed in):

1. **The `production` environment** holds the deploy secrets (D26). It exists: Settings → Environments →
   `production`, with **Deployment branches: Selected branches → `main`** and no required reviewers (every
   merge deploys, the user's choice). If it's ever recreated, set it up exactly so: without the branch rule,
   any branch's workflow could read the deploy key.
2. **Pin the server's identity.** Get its fingerprint from a source independent of the network: in the
   Oracle console, the instance → **Console connection** → **Console history**, where the first boot prints
   `BEGIN SSH HOST KEY FINGERPRINTS` (the `ED25519` line). Then read the key over the network and compare:

   ```sh
   ssh-keyscan -t ed25519 <vm-ip> > /tmp/budget-known-hosts
   ssh-keygen -lf /tmp/budget-known-hosts   # must match the console's ED25519 fingerprint
   ```

3. **Give the environment its secrets**, straight from the files (never through the terminal), and tell
   GitHub where the server is. `DEPLOY_HOST` is a *repository* variable, not an environment one: the
   workflow checks it before the environment is opened, and until it's set nothing is deployed.

   ```sh
   gh secret set DEPLOY_SSH_KEY --env production < ~/.ssh/budget-deploy
   gh secret set DEPLOY_KNOWN_HOSTS --env production < /tmp/budget-known-hosts
   gh variable set DEPLOY_HOST --body "<vm-ip>"
   rm ~/.ssh/budget-deploy /tmp/budget-known-hosts   # the key now lives only in GitHub
   ```

4. **Try it:** Actions → **Deploy** → **Run workflow** (on `main`). The deploy job's log shows
   `deploy-budget`'s output; the server's journal has the rest (`journalctl -t deploy-budget`).

If the server is ever rebuilt, its host key changes: repeat 2 and 3 for `DEPLOY_KNOWN_HOSTS`, or deploys
are refused (as they should be).

## Restore

`restore-budget` restores a snapshot, on this server (to undo a bad migration or lost data) or on a new
one (after losing the VM: do steps 1 to 7 and 9 first, with your saved restic password and no `restic
init`). List the snapshots, then restore one:

```sh
sudo sh -c 'set -a; . /etc/budget/backup.env; RESTIC_CACHE_DIR=/var/cache/restic restic snapshots'
sudo restore-budget <snapshot id>
```

It checks the snapshot's dump is complete before touching anything, backs up the current database first
(so a wrong choice can be undone: that backup is tagged `before-restore`), and restores in one
transaction: the database ends up exactly as in the snapshot, including removing whatever a later
migration added, or nothing changes at all. Then it deploys the image the snapshot was taken with, so the
code and the schema match. To move forward again, deploy the newer version afterwards; its migrations run
as usual.

If a future migration ever needs a superuser (for example `CREATE EXTENSION`), the restore, which runs as
the schema owner, has to be revisited.

## Pruning old backups (from your PC)

Applies from #48 (the interim local repository isn't pruned). The server's key can't delete, so every few
months you remove old snapshots from your PC: keep 7 daily, 4 weekly and 12 monthly (D27).

1. In Backblaze, create an application key **with** delete rights for the bucket, just for this session.
2. Install restic on the PC once, the same checked way: from the GitHub release
   (`restic_<version>_windows_amd64.zip`), comparing its SHA256 with the release's `SHA256SUMS`.
3. In PowerShell, type the secrets at prompts (they don't go into the command history):

   ```powershell
   $env:RESTIC_REPOSITORY = "s3:https://<the bucket's S3 endpoint>/<bucket>/budget"
   $env:AWS_ACCESS_KEY_ID = Read-Host "Temporary B2 key ID"
   $env:AWS_SECRET_ACCESS_KEY = [Net.NetworkCredential]::new('', (Read-Host "Temporary B2 key" -AsSecureString)).Password
   restic forget --host budget --keep-daily 7 --keep-weekly 4 --keep-monthly 12 --prune   # asks for the password
   Remove-Item Env:AWS_ACCESS_KEY_ID, Env:AWS_SECRET_ACCESS_KEY
   ```

4. **Delete the temporary key in Backblaze.** A key that can delete doesn't exist between prunes.

What the prune deletes stays in B2 as hidden versions for 30 days (the lifecycle rule), then goes for good.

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
| New `deploy/` files | Step 6a with the new SHA, then Actions → **Deploy** → **Run workflow** (or `sudo deploy-budget $(sudo sed -n 's/^BUDGET_IMAGE_DIGEST=//p' .env)`), and `sudo docker compose exec -w /etc/caddy caddy caddy reload` |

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
