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

## 1. Before you start: the VM

**An SSH key for you.** On your PC (Git Bash), with a passphrase kept in your password manager:

```sh
mkdir -p ~/.ssh && chmod 700 ~/.ssh
ssh-keygen -t ed25519 -f ~/.ssh/budget-admin -C "budget admin"
```

**The account.** Upgrade it to **Pay As You Go** first (D23). A free-tier account usually can't get an Arm
machine ("Out of capacity for shape VM.Standard.A1.Flex in AD-1"), and the upgrade can take a day or two to
go through. It still costs $0 within the Always Free limits; set the $1 budget alert (D23).

**The network**, before the instance: **Networking → Virtual cloud networks → Start VCN Wizard → Create VCN
with Internet Connectivity**, defaults (e.g. name `home-vcn`). The instance form's own "create new network"
leaves the public IP switch disabled.

**The instance:** **Compute → Instances → Create instance**:

- A generic name, if the VM may host other projects later (it can be renamed any time).
- **Image** Canonical Ubuntu 24.04. **Shape** Ampere → **VM.Standard.A1.Flex**, marked "Always
  Free-eligible": **2 OCPU and 12 GB** (the free limit is 4 OCPU / 24 GB across all Arm machines; the
  "80 max" shown is the paid maximum). Burstable performance off. Not AMD or Intel: they aren't free, and the
  image is built for Arm. 1 OCPU / 6 GB also works and is easier to place; resize later (stop, **Edit →
  Shape**, start: the disk, the data and the public IP stay).
- **Security:** Shielded instance **off** (once on, only the name can change, so no resizing). Advanced
  options and the Oracle Cloud Agent: the defaults.
- **Networking:** the existing VCN, its **public subnet**, **Automatically assign public IPv4 address** on,
  IPv6 off. **SSH keys:** paste or upload `~/.ssh/budget-admin.pub` (not Oracle's generated pair).
- **Storage:** the defaults (about 47 GB; Always Free covers 200 GB in total). The cost estimate shows the
  boot volume at about $2/month because it ignores the free allowance; the compute line is absent (free).

When it's **Running**, note its public IP, and keep the **ED25519** line from the instance's **Console
history** (Capture console history; search for `BEGIN SSH HOST KEY FINGERPRINTS`): step 10 pins the
server's identity against it, and your first `ssh` should show the same fingerprint.

**DNS:** in Cloudflare, an `A` record `budget` → the VM's public IP, **DNS only** (grey cloud, D26). No
`AAAA` record (D26).

## 2. Open the ports in Oracle's network

In the Oracle console: **Networking → Virtual cloud networks → `home-vcn` → Security Lists → Default Security
List** (the one the public subnet uses) → **Security rules → Add Ingress Rules**, source CIDR `0.0.0.0/0`,
stateful, source port empty:

| Protocol | Port | Why |
| --- | --- | --- |
| TCP | 80 | Let's Encrypt certificate checks, and the redirect to HTTPS |
| TCP | 443 | The app |
| UDP | 443 | HTTP/3 (optional, faster on phones) |

Port 22 (SSH) is already open. Nothing else is needed: the API and the database are never published.
**Easy to miss:** without 80 and 443 the server works from inside but Caddy can't get its certificate, and
the first deploy fails its health check (see Troubleshooting).
Don't edit the VM's own firewall (`iptables`, `netfilter-persistent`): Docker manages the rules for its
published ports, and reloading the saved rules would drop Docker's until it restarts.

## 3. First login, time zone and automatic updates

```sh
ssh ubuntu@<vm-ip>
sudo timedatectl set-timezone America/Bogota
echo '$nrconf{restart} = "a";' | sudo tee /etc/needrestart/conf.d/50-budget.conf > /dev/null
sudo apt update && sudo apt full-upgrade -y
sudo apt install -y unattended-upgrades bzip2
```

The first upgrade usually installs a new kernel ("Pending kernel upgrade": press Enter). Finish the block
below, then `sudo reboot` and log in again. (`bzip2` unpacks restic's download in step 9; this image
lacks it.)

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

1. **Make the image public** (D26: the server pulls it without a login), if it isn't already. Its settings
   page is https://github.com/users/jhonathann/packages/container/budgetmanager/settings (not the
   repository's settings) → **Danger Zone → Change visibility → Public**. (A public package can't be made
   private again, which is fine: the code is public too.) While there, check under **Manage Actions
   access** that only `BudgetManager` can write to it.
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

The deploy after this one stops at its backup until step 9 is done ("failed during backup; nothing running
was replaced"): that's the rule, not a fault.

Then create the first admin and pair your phone (D15). The command prints a pairing code valid for
10 minutes:

```sh
cd /opt/budget
sudo docker compose run --rm admin bootstrap-admin "<your name>"
```

`add-member "<name>"` and `pair-device "<name>"` work the same way. `set-role "<name>" admin|member` makes a
member an admin (or not); it never demotes the last admin. Admins can also do this from Familia.

## 9. Backups

Every night at 3 a.m., and before every deploy's migrations, `backup-budget` stores an encrypted copy of
the database with restic (D27). restic is a backup program: it encrypts with a password only you hold,
stores only what changed since the last backup, and keeps each backup as a dated snapshot you can restore.
Each snapshot is tagged with the app version that was running. Once a version is deployed, **a deploy
stops if its backup fails**, including when backups aren't set up yet: do this step before the second
deploy.

**Where the backups go.** Backblaze B2, off the server (D27). Its setup is below. A repository on the VM's
own disk works for a test, but it doesn't survive losing the VM: real data goes in only once B2 is set up.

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

**The bucket** (Backblaze web console, B2 Cloud Storage):

- **Create a bucket:** a unique name (e.g. `jhonathann-budget-backups`), **Private**, default encryption
  on, **Object Lock off** (the no-delete key and 30 days of kept versions protect almost as well, and Object
  Lock would complicate pruning; it can't be changed later). Note its **Endpoint**
  (e.g. `s3.us-east-005.backblazeb2.com`).
- **Lifecycle Settings → keep prior versions for 30 days.** **Caps & Alerts:** daily caps of $0.

**The server's key, without delete rights** (`listBuckets,listFiles,readFiles,writeFiles`): a compromised
server can't destroy the backups; what it "deletes" (hides) stays recoverable for 30 days (D27). The website
can't create a key that limited, so it takes Backblaze's tool, signed in with the master key once. On your
PC, in your own PowerShell window (the keys are typed at prompts, never pasted anywhere else):

```powershell
python -m venv "$HOME\b2-cli"; & "$HOME\b2-cli\Scripts\python.exe" -m pip install b2   # once
$b2 = "$HOME\b2-cli\Scripts\b2.exe"
& $b2 account authorize        # the master keyID and applicationKey (Application Keys → Generate New Master Application Key)
& $b2 key create --bucket <bucket> budget-server listBuckets,listFiles,readFiles,writeFiles   # prints the new key's ID and secret
& $b2 account clear            # the master key leaves this PC
```

Close the page that showed the master key; generate a new one if it's ever needed again.

**Where the repository is.** Put the server's key in `backup.env` with an editor (`sudoedit`, never typed
into the shell, where it would stay in the history):

```sh
sudo install -m 0600 /dev/null /etc/budget/backup.env
sudoedit /etc/budget/backup.env
```

```text
RESTIC_REPOSITORY=s3:https://<the bucket's endpoint>/<bucket>/budget
AWS_ACCESS_KEY_ID=<the key's ID>
AWS_SECRET_ACCESS_KEY=<the key's secret>
RESTIC_PASSWORD_FILE=/etc/budget/restic-password
```

**Create the repository** (only for a new one, not when restoring an existing one), and turn on the
timers installed in step 6a:

```sh
sudo sh -c 'set -a; . /etc/budget/backup.env; RESTIC_CACHE_DIR=/var/cache/restic restic init'
sudo systemctl enable --now budget-backup.timer budget-backup-check.timer
systemctl list-timers 'budget-*'
```

After the first deploy, take a backup by hand and check it reads back from B2:

```sh
sudo systemctl start budget-backup.service && journalctl -t backup-budget -n 12 --no-pager
R='set -a; . /etc/budget/backup.env; export RESTIC_CACHE_DIR=/var/cache/restic;'
sudo sh -c "$R restic snapshots"                  # the new snapshot
sudo sh -c "$R restic list locks"                 # nothing: restic hides its locks without delete rights
sudo sh -c "$R restic dump latest /budget.sql" | tail -3   # the dump's end, read back from B2
sudo sh -c "$R restic check"                      # no errors were found
```

## 10. Automatic deploys from GitHub

Once this is set up, every merge to `main` deploys itself: after CI passes, the **Deploy** workflow
(`.github/workflows/deploy.yml`) builds the Arm image from that commit, publishes it, and runs
`deploy-budget <digest>` on the server over SSH. It only deploys the latest commit on `main` (re-running an
old CI run won't put an older version back), one deploy at a time.

**When `deploy/` changed since the last deploy, it isn't deployed automatically:** the run publishes the image,
then fails (red, and GitHub emails you, if your account's notifications for Actions are on: your GitHub
Settings → Notifications → Actions) with what to do, because the server needs those files first. Every merge
after it fails the same way until you release it, and re-running a red run won't release it. Follow "New
`deploy/` files" in "Everyday operations" with the commit the newest red run names. Run workflow asks for the
commit whose files you copied, and deploys only if `deploy/` is the same there as in the tip of `main` it
deploys (otherwise it fails, naming the commit to copy). A Dependabot update to `deploy/compose.yaml` (Caddy,
PostgreSQL) does this too.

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

4. **Try it:** Actions → **Deploy** → **Run workflow** (on `main`), with `deploy-files-sha` the commit you copied
   the files from in step 6a (`cat /opt/budget/deploy-files.sha` on the server). The deploy job's log shows
   `deploy-budget`'s output; the server's journal has the rest (`journalctl -t deploy-budget`).

If the server is ever rebuilt, its host key changes: repeat 2 and 3 for `DEPLOY_KNOWN_HOSTS`, or deploys
are refused (as they should be).

## Android releases

The Android app (Teddy, D32) isn't deployed to the server: each version is a GitHub release with its signed APK
(D33), and the installed app offers it on its own.

### Releasing a version

From an up-to-date `main`, pick the next version (`vX.Y.Z`, minor and patch under 100) and push its tag on one of
`main`'s merges (only you can create release tags):

```sh
git checkout main && git pull
git tag v0.1.0
git push origin v0.1.0
```

The **Release** workflow checks the tag is one of `main`'s merges and builds the APK (without the key). Its `sign` job
then waits for your approval (Actions → the run → **Review deployments** → `android-release` → **Approve and deploy**:
check it is the commit you meant), signs the APK with the release key, checks the signature is that key's alone, and
publishes the release (`teddy-X.Y.Z.apk`, with its SHA-256 in the notes). Every installed app shows «Hay una versión
nueva» when it next starts. A published release can't be changed (immutable releases), and a tag can't be released
twice: for a fix, tag the next patch version.

Push one tag at a time, and wait for its release before the next: one release runs at a time, and a third tag pushed
while one waits cancels the waiting run. A run that is cancelled or fails leaves its tag without a release (the `sign`
job's log says why its check failed: apksigner's errors, or the certificates it found): re-run it from Actions right away, or,
when the fix had to reach `main` first (a re-run uses the tag's own workflow), delete the tag and release the next
version; then check that the newest release is one **github-actions** published.

A phone checks the pairing links (#122) with the site when it installs or updates Teddy, so the server must already have
the version being released: `curl -i https://budget.jhonathann.com/.well-known/assetlinks.json` answers 200 with
`application/json`. If a phone updated before that, `adb shell pm verify-app-links --re-verify com.jhonathann.budget`
makes it check again.

### The release key

The key that signs every APK lives in two places only:

- GitHub: the `android-release` environment's secrets (Settings → Environments), `ANDROID_SIGNING_KEYSTORE` (the
  PKCS12 file, base64) and `ANDROID_SIGNING_PASSWORD`. Keep the repository's settings that guard them (D33): the
  "Release tags" ruleset (only an admin creates, moves or deletes `v*` tags), the environment's required reviewer
  (you) and its `v*` tag rule, the "Code owner review on main" ruleset (`.github/CODEOWNERS`: you, for `.github/`;
  approvals reset when new commits are pushed; only the admin role may bypass it, to merge its own pull requests, and
  "Protect main" itself has no bypass), and immutable releases.
- Your own backup: the keystore file and, apart from it, its password (a password manager), never in the repo or on
  the server.

Lose both and the app can never be updated: Android installs an update only over the same key, so every phone would
uninstall the app and pair again. To put the secrets back (a new repository, say), with the keystore file at hand:

```sh
base64 -w0 teddy-release.p12 | gh secret set ANDROID_SIGNING_KEYSTORE --env android-release
gh secret set ANDROID_SIGNING_PASSWORD --env android-release   # asks for the password: paste it from your password manager
```

The key's certificate (public) is in `.github/workflows/release.yml`, which refuses an APK signed with any other, and in
the API's `/.well-known/assetlinks.json` (`AndroidAppLinks`), which lets Teddy open the pairing QR (#122).

### Installing it on a family phone (the first time)

1. Send its `teddy-X.Y.Z.apk` over WhatsApp yourself, or open it from a `vX.Y.Z` release that **github-actions**
   published (the repository's Releases): a first install has nothing installed to compare its key with, so take the
   APK only from there. (With `apksigner` at hand, `apksigner verify --print-certs` shows its certificate's SHA-256,
   which must be the one in `.github/workflows/release.yml`.)
2. On the phone, open the APK. Android asks to allow installing apps from that app (WhatsApp, the browser or Files):
   allow it, go back, and install. HyperOS may scan it first and warn that it's from an unknown source: install
   anyway.
3. In Familia, make that person a pairing code (on any paired device) and scan its QR with the new phone's camera: it
   opens Teddy with the code filled in (#122); tap «Vincular». If it opens the browser instead (Android checks the link
   with the site when it installs Teddy, so it needs a connection then), open Teddy and type the code.
4. The first update asks once to let Teddy install apps («Actualizar» opens the setting): allow it, go back, and tap
   «Actualizar» again. After that each update is «Actualizar» and the installer's own confirmation.

A phone with a build from the developer's machine (signed with its debug key) has to uninstall it first, then pair
again: Android refuses to install the release over it.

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

The devices go back to the snapshot too. One that signed in since (opening the app is enough) has to be paired
again (`sudo docker compose run --rm admin pair-device "<name>"`), and loses the movements it still had waiting to be
sent. So before a restore you choose to do, open the app on each device with a connection until nothing is waiting,
and write down what was logged since the snapshot. Afterwards, revoke again any device revoked since then.

If a future migration ever needs a superuser (for example `CREATE EXTENSION`), the restore, which runs as
the schema owner, has to be revisited.

## Pruning old backups (from your PC)

The server's key can't delete, so every few months (the database is small: even yearly is fine) you remove
old snapshots from your PC: keep 7 daily, 4 weekly and 12 monthly (D27).

1. In Backblaze, create an application key **with** delete rights for the bucket, just for this session
   (Application Keys → Add a New Application Key, that bucket, Read and Write).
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

## Importing the spreadsheet history (once)

The family's 2026 spreadsheet goes in once, January to November (D30); December on is entered in the app. The
file holds real names and amounts: keep it out of any git repository, and delete it from the server afterwards.

1. **On your PC**, read the workbook with the local reader. It writes the file and a report (what it noted, and a
   check of every month against the sheet's own summary). It refuses to write inside a git repository, so point
   `--out` at a folder outside it. Map each earner row to a member's name, exactly as the app shows it:

   ```sh
   dotnet run --project src/BudgetManager.Import -- "<workbook>.xlsx" --through 2026-11 \
     --out "<folder outside the repo>/2026.import.json" \
     --earner "<earner row>=<member>" --earner "<earner row>=<member>"
   ```

2. **Copy it to the server**, readable only by you, and go there:

   ```sh
   scp "<folder outside the repo>/2026.import.json" <you>@<server>:~/
   ssh <you>@<server>
   chmod 600 ~/2026.import.json
   cd /opt/budget
   ```

3. **Take a backup** first, as step 9 does by hand, and wait for its "done" line. The import changes items already
   there (their opening balance and order), so restoring this backup is the way back:

   ```sh
   sudo systemctl start budget-backup.service && journalctl -t backup-budget -n 12 --no-pager
   ```

4. **Dry run.** It checks everything against the live database, prints what it would import, and saves nothing.
   `-T` lets the file be piped in. `--by` names the member the imported income and movements are logged by:

   ```sh
   sudo docker compose run --rm -T admin import --by "<your name>" --dry-run < ~/2026.import.json
   ```

   It refuses if the app already has income, movements or saved shares dated on or before the last month
   imported, and says how many. Tree items already there (matched by name, upper and lower case alike) take the
   sheet's opening balance and order; the output lists each balance it changes.

5. **Import**, the same command without `--dry-run`. It saves everything in one transaction, or nothing. While it
   runs (about a second) saving in the app waits; if someone saves at that very moment it may say the app was busy:
   run it again (an edit made in the app right then may need repeating too). Each screen then lists a day's imported
   rows top-down, as the sheet had them.

   ```sh
   sudo docker compose run --rm -T admin import --by "<your name>" < ~/2026.import.json
   ```

6. **Delete the file**, whatever happened (if a run was refused, fix the workbook and start again from step 1):

   ```sh
   rm ~/2026.import.json
   ```

## Importing the wealth history (once)

The accounts and all their records (D35, #182) go in once, before any account is added in the app: it refuses if there
is one, archived ones included. The files hold real names and amounts: keep them out of any git repository, and
delete the import file from the server afterwards.

1. **Export both workbooks again**, so nothing noted since the last export is missing.
2. **On your PC**, write the accounts file: which account each tab of the investments workbook and each row of the
   net-worth tab is, its owners named exactly as the app shows them (`BudgetManager.Import wealth`, alone, shows the
   format). Then run the reader:

   ```sh
   dotnet run --project src/BudgetManager.Import -- wealth "<investments>.xlsx" "<budget>.xlsx" --year 2026 \
     --accounts "<folder outside the repo>/wealth.accounts.json" \
     --out "<folder outside the repo>/wealth.import.json"
   ```

   Read its report: what it left out, and each account's figures next to the sheet's.
3. **Copy it to the server and take a backup**, as steps 2 and 3 of the spreadsheet history's import (above), with this
   file's name. The backup is the only way to import again: once there are accounts it refuses, and they can only be
   archived, not deleted.
4. **Dry run.** It checks everything against the live database, prints each account with its figures, and saves
   nothing. A followed account's figures should be the reader's; the others' value, the last month filled in on the
   net-worth tab. Check each one's owner and institution too:

   ```sh
   sudo docker compose run --rm -T admin import-wealth --by "<your name>" --dry-run < ~/wealth.import.json
   ```

5. **Import**, the same command without `--dry-run`: everything in one transaction, or nothing. If it says the app was
   busy, run it again.

   ```sh
   sudo docker compose run --rm -T admin import-wealth --by "<your name>" < ~/wealth.import.json
   ```

6. **Delete the file**, whatever happened, and look at «Patrimonio» in the app before anyone notes anything there. A
   small mistake (a kind, an owner, a value) is edited in the app; to import again, restore step 3's backup, which
   loses whatever was saved in the app since and has the devices paired again ("Restore", above):

   ```sh
   rm ~/wealth.import.json
   ```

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
| New `deploy/` files | Step 6a with the SHA the newest red Deploy run names, then Actions → **Deploy** → **Run workflow** with that SHA as `deploy-files-sha` (or `gh workflow run Deploy --ref main -f deploy-files-sha=<sha>`): it deploys the tip of `main` if its `deploy/` matches, and releases the hold. Then `sudo docker compose exec -w /etc/caddy caddy caddy reload`. If the `db` image changed, then see *After a PostgreSQL image update* below. (`sudo deploy-budget $(sudo sed -n 's/^BUDGET_IMAGE_DIGEST=//p' .env)` only re-applies the new files to the version already running; it releases nothing.) |

`.env.rollback` always holds the version to go back to: the one before the last good deploy, or, if the
last deploy failed after replacing the running version, the one that was running. A rollback is an
ordinary deploy. If the newer version changed the database, it stops at the migrations (exit code 4, see
Troubleshooting) and the newer version keeps running: fix forward, or restore the backup the deploy took
before migrating (see Restore).

### After a PostgreSQL image update

The category tree's unique names use an ICU collation (`case_insensitive`, #20). A new image can bring a new ICU
version, which may compare some names differently; until the indexes are rebuilt they can miss a duplicate. After
a `db` image update, check it, as `budget_owner` (it owns the tables and the collation, so nothing runs as the
superuser inside `budget`):

```sh
sudo docker compose exec db psql -U budget_owner -d budget -c \
  "SELECT collname FROM pg_collation WHERE collname = 'case_insensitive' AND collversion <> pg_collation_actual_version(oid)"
```

If it returns `case_insensitive`, rebuild the three indexes and record the new version (all or nothing):

```sh
sudo docker compose exec db psql -U budget_owner -d budget -c \
  "REINDEX TABLE public.categories; REINDEX TABLE public.concepts; REINDEX TABLE public.rubros; ALTER COLLATION public.case_insensitive REFRESH VERSION"
```

If `REINDEX` says a key "is duplicated", the new rules see two active names as the same: rename one of them in
the app, then run the command again. Until then nothing changed.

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

- **The site doesn't load, or the deploy's health check fails with `tlsv1 alert internal error`.** Caddy has
  no certificate yet. Check the DNS record (`nslookup budget.jhonathann.com`), the Security List (step 2:
  80 and 443) and `sudo docker compose logs caddy`: "Timeout during connect (likely firewall problem)" means
  Let's Encrypt can't reach port 80/443. After a failure Caddy waits before retrying (5 minutes, then
  longer): once the ports are open, `sudo docker compose restart caddy` retries at once. Then run the
  deploy again so it records the version as good.
- **"Is the image public?"** An anonymous check must ask for both manifest formats, or GitHub answers 404 as
  if it were private: `docker pull ghcr.io/jhonathann/budgetmanager@<digest>` on a machine that isn't
  signed in is the simplest test.
- **`deploy-budget` stops at migrate.** Its output shows the one-line reason, and the running version
  keeps serving.
  - **Exit code 3:** a database problem. Is `db` healthy (`sudo docker compose ps`)? Do the passwords in
    `admin.env` and `db.env` match? On a new server, do the roles exist (next item)?
  - **Exit code 4:** the database is ahead of the image being deployed, typically after a rollback past a
    migration. Deploy that newer version (or a newer one) instead.
  - **To see which statement failed,** run the step again with EF Core's log on (the admin tool keeps it quiet):
    `sudo docker compose run --rm -e Logging__LogLevel__Microsoft.EntityFrameworkCore=Warning admin migrate`.
- **The roles are missing** (`sudo docker compose exec db psql -U postgres -d postgres -c '\du'` lists
  neither `budget_owner` nor `budget_app`): the database's first start failed during setup, for example a
  password missing from `db.env`, and a restart doesn't retry it. **Only on a new server with no data:** fix
  `db.env`, then `sudo docker compose down -v` (this deletes the database) and deploy again.
- **The health check fails after a deploy.** The new version is running but unhealthy; the output prints
  the rollback command. `sudo docker compose logs api` shows why. If `/health` works but the deploy still
  failed, the API can't reach the database: check `budget_app`'s password in `api.env` and `db.env`.
- **The API refuses to start** with a message about `ReverseProxy:Network`, a key or the connection string:
  `compose.yaml` or `/etc/budget/api.env` is incomplete. The message names the setting.
